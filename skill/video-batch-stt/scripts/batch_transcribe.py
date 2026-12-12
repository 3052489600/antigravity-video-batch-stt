import array
import asyncio
import csv
import hashlib
import os
import platform
import re
import shutil
import struct
import sys
import tempfile
import time

SAMPLE_RATE = 16000
BYTES_PER_SEC = SAMPLE_RATE * 2
FRAME_SAMPLES = 320  # 20ms @ 16kHz
FRAME_BYTES = FRAME_SAMPLES * 2  # 640 bytes
FRAMES_PER_SEC = 50
ACTIVE_SEC_THRESHOLD = 60.0

SCRIPT_DIR = (
    os.path.dirname(os.path.abspath(__file__))
    if "__file__" in globals()
    else os.path.join(os.path.expanduser("~"), ".gemini", "config", "skills", "video-batch-stt", "scripts")
)
SLICER_CS = os.path.join(SCRIPT_DIR, "slice_wav.cs")
SLICER_EXE = os.path.join(SCRIPT_DIR, "slice_wav.exe")
IS_WINDOWS = platform.system().lower() == "windows"

DEFAULT_EXTS = {
    ".mp4", ".mkv", ".mov", ".avi", ".flv", ".wmv", ".m4v", ".webm", ".ts",
    ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".wma",
}

cfg = args if isinstance(args, dict) else {}
input_path = (cfg.get("input_path") or "").strip().strip('"')
if not input_path:
    raise ValueError("Missing required arg: input_path (file or directory path)")
input_path = os.path.expanduser(input_path)
if not os.path.exists(input_path):
    raise FileNotFoundError(f"input_path does not exist: {input_path}")

recursive = bool(cfg.get("recursive", False))
output_dir = (cfg.get("output_dir") or "").strip().strip('"')
if output_dir:
    output_dir = os.path.expanduser(output_dir)
user_topic = (cfg.get("topic") or "").strip()
slice_sec = max(60.0, min(420.0, float(cfg.get("slice_sec", 300))))
base_concurrency = max(1, min(6, int(cfg.get("concurrency", 4))))
model_tier = (cfg.get("model") or "flash").strip()
if model_tier not in ("flash", "flash_lite", "inherit", "pro"):
    model_tier = "flash"
force = bool(cfg.get("force", False))
dry_run = bool(cfg.get("dry_run", False))
silence_avg_energy = float(cfg.get("silence_avg_energy", 15.0))
silence_active_sec = int(cfg.get("silence_active_sec", 10))

raw_exts = cfg.get("extensions")
if isinstance(raw_exts, list) and raw_exts:
    allowed_exts = {
        (e if e.startswith(".") else "." + e).lower()
        for e in raw_exts
        if isinstance(e, str) and e.strip()
    }
else:
    allowed_exts = DEFAULT_EXTS


def natural_key(text: str):
    parts = re.split(r"(\d+)", text.lower())
    return [int(p) if p.isdigit() else p for p in parts]


def fmt_mmss(sec: float) -> str:
    total = int(round(sec))
    h, rem = divmod(total, 3600)
    m, s = divmod(rem, 60)
    if h > 0:
        return f"{h * 60 + m:02d}:{s:02d}"
    return f"{m:02d}:{s:02d}"


def collect_media_files(root_path: str) -> list:
    if os.path.isfile(root_path):
        return [os.path.abspath(root_path)]

    found = []
    if recursive:
        for dirpath, dirnames, filenames in os.walk(root_path):
            dirnames.sort(key=natural_key)
            for fn in sorted(filenames, key=natural_key):
                if fn.startswith(("._", "~$")):
                    continue
                ext = os.path.splitext(fn)[1].lower()
                if ext in allowed_exts:
                    full = os.path.abspath(os.path.join(dirpath, fn))
                    if os.path.getsize(full) > 0:
                        found.append(full)
    else:
        for fn in sorted(os.listdir(root_path), key=natural_key):
            if fn.startswith(("._", "~$")):
                continue
            full = os.path.abspath(os.path.join(root_path, fn))
            if not os.path.isfile(full):
                continue
            ext = os.path.splitext(fn)[1].lower()
            if ext in allowed_exts and os.path.getsize(full) > 0:
                found.append(full)
    return found


def resolve_output_md(media_path: str) -> str:
    stem = os.path.splitext(os.path.basename(media_path))[0]
    out_name = f"{stem}_完整逐字稿.md"
    if not output_dir:
        return os.path.join(os.path.dirname(media_path), out_name)
    if os.path.isdir(input_path) and recursive:
        rel_dir = os.path.relpath(os.path.dirname(media_path), os.path.abspath(input_path))
        if rel_dir and rel_dir != ".":
            return os.path.join(os.path.abspath(output_dir), rel_dir, out_name)
    return os.path.join(os.path.abspath(output_dir), out_name)


def load_directory_glossary(media_path: str) -> str:
    candidates = [os.path.join(os.path.dirname(media_path), "glossary.txt")]
    if os.path.isdir(input_path):
        root_glossary = os.path.join(os.path.abspath(input_path), "glossary.txt")
        if root_glossary not in candidates:
            candidates.append(root_glossary)
    for gpath in candidates:
        if os.path.isfile(gpath):
            try:
                with open(gpath, "r", encoding="utf-8") as f:
                    content = f.read().strip()
                if content:
                    return content[:1500]
            except Exception:
                pass
    return ""


async def ensure_windows_slicer() -> str:
    if not IS_WINDOWS:
        return ""
    if os.path.isfile(SLICER_EXE):
        return SLICER_EXE
    if not os.path.isfile(SLICER_CS):
        return ""

    windir = os.environ.get("WINDIR", r"C:\Windows")
    csc_candidates = [
        os.path.join(windir, "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe"),
        os.path.join(windir, "Microsoft.NET", "Framework", "v4.0.30319", "csc.exe"),
    ]
    csc = next((p for p in csc_candidates if os.path.isfile(p)), "")
    if not csc:
        return ""

    log("First run on Windows: compiling slice_wav.exe locally from slice_wav.cs...")
    proc = await asyncio.create_subprocess_exec(
        csc,
        "/nologo",
        "/warn:4",
        "/target:exe",
        "/platform:x64",
        "/optimize+",
        "/utf8output",
        f"/out:{SLICER_EXE}",
        SLICER_CS,
        stdout=asyncio.subprocess.PIPE,
        stderr=asyncio.subprocess.PIPE,
    )
    out_b, err_b = await proc.communicate()
    if proc.returncode == 0 and os.path.isfile(SLICER_EXE):
        log(f"Compiled {SLICER_EXE} successfully.")
        return SLICER_EXE
    log(f"Local compile skipped ({err_b.decode('utf-8', 'replace') or out_b.decode('utf-8', 'replace')})")
    return ""


def find_ffmpeg() -> str:
    env_bin = os.environ.get("FFMPEG_BIN", "").strip()
    if env_bin and os.path.isfile(env_bin):
        return env_bin
    return shutil.which("ffmpeg") or ""


def compute_frame_energy(frame_bytes: bytes) -> float:
    samples = array.array("h")
    samples.frombytes(frame_bytes)
    if sys.byteorder != "little":
        samples.byteswap()
    total = 0
    for i in range(0, len(samples), 2):
        v = samples[i]
        total += -v if v < 0 else v
    return total / (len(samples) / 2)


def make_wav_header(pcm_bytes: int) -> bytes:
    return struct.pack(
        "<4sI4s4sIHHIIHH4sI",
        b"RIFF",
        36 + pcm_bytes,
        b"WAVE",
        b"fmt ",
        16,
        1,
        1,
        SAMPLE_RATE,
        BYTES_PER_SEC,
        2,
        16,
        b"data",
        pcm_bytes,
    )


async def ffmpeg_plan(ffmpeg_bin: str, media_path: str, target_sec: float, plan_csv: str) -> str:
    proc = await asyncio.create_subprocess_exec(
        ffmpeg_bin, "-v", "error", "-i", media_path,
        "-ac", "1", "-ar", str(SAMPLE_RATE), "-f", "s16le", "-",
        stdout=asyncio.subprocess.PIPE,
        stderr=asyncio.subprocess.PIPE,
    )
    frame_energies = []
    rem = bytearray()
    total_bytes = 0
    assert proc.stdout is not None and proc.stderr is not None
    err_task = asyncio.create_task(proc.stderr.read())

    while True:
        chunk = await proc.stdout.read(65536)
        if not chunk:
            break
        total_bytes += len(chunk)
        rem.extend(chunk)
        n_frames = len(rem) // FRAME_BYTES
        if n_frames > 0:
            mv = memoryview(rem)
            for i in range(n_frames):
                frame_energies.append(compute_frame_energy(mv[i * FRAME_BYTES:(i + 1) * FRAME_BYTES].tobytes()))
            del rem[:n_frames * FRAME_BYTES]

    err_b = await err_task
    rc = await proc.wait()
    if rc != 0:
        raise RuntimeError(f"ffmpeg decode failed ({rc}): {err_b.decode('utf-8', 'replace').strip()}")

    total_frames = len(frame_energies)
    if total_frames == 0:
        raise RuntimeError("No audio frames decoded from media file.")

    smooth = [0.0] * total_frames
    run = 0.0
    win = 10
    for i, e in enumerate(frame_energies):
        run += e
        if i >= win:
            run -= frame_energies[i - win]
        smooth[i] = run / min(i + 1, win)

    clamped = max(30.0, min(600.0, target_sec))
    target_frames = int(round(clamped / 0.02))
    search_radius = min(int(round(20.0 / 0.02)), target_frames // 4)
    min_tail = min(int(round(45.0 / 0.02)), target_frames // 3)

    rows = []
    cur = 0
    idx = 0
    while cur < total_frames:
        if total_frames - cur <= target_frames + min_tail:
            nxt = total_frames
        else:
            ideal = cur + target_frames
            lo = max(cur + target_frames - search_radius, cur + 500)
            hi = min(cur + target_frames + search_radius, total_frames - min_tail)
            best_f = ideal
            best_score = float("inf")
            for f in range(lo, hi + 1):
                score = smooth[f] + abs(f - ideal) * 0.05
                if score < best_score:
                    best_score = score
                    best_f = f
            nxt = best_f

        sum_e = 0.0
        active_sec = 0
        max_sec_e = 0.0
        for f in range(cur, nxt, FRAMES_PER_SEC):
            sec_end = min(f + FRAMES_PER_SEC, nxt)
            sec_sum = sum(frame_energies[f:sec_end])
            sum_e += sec_sum
            sec_avg = sec_sum / (sec_end - f)
            if sec_avg >= ACTIVE_SEC_THRESHOLD:
                active_sec += 1
            if sec_avg > max_sec_e:
                max_sec_e = sec_avg
        avg_e = sum_e / max(1, nxt - cur)

        sb = cur * FRAME_BYTES
        eb = (total_bytes & ~1) if nxt == total_frames else nxt * FRAME_BYTES
        rows.append((idx, sb, eb, round(sb / BYTES_PER_SEC, 2), round(eb / BYTES_PER_SEC, 2), round(avg_e, 1), active_sec, round(max_sec_e, 1)))
        idx += 1
        cur = nxt

    os.makedirs(os.path.dirname(plan_csv), exist_ok=True)
    with open(plan_csv, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f)
        w.writerow(["Index", "StartByte", "EndByte", "StartSec", "EndSec", "AvgEnergy", "ActiveSec", "MaxSecEnergy"])
        w.writerows(rows)
    return f"TOTAL_SEC={total_bytes / BYTES_PER_SEC:.2f} SLICES={len(rows)}"


async def ffmpeg_dump(ffmpeg_bin: str, media_path: str, plan_csv: str, out_dir: str, want_indices: list) -> None:
    want = set(want_indices)
    selected = []
    with open(plan_csv, "r", encoding="utf-8") as f:
        for r in csv.DictReader(f):
            idx = int(r["Index"])
            if idx in want:
                selected.append((idx, int(r["StartByte"]), int(r["EndByte"])))
    if not selected:
        return

    os.makedirs(out_dir, exist_ok=True)
    max_end = max(eb for _, _, eb in selected)
    files = {}
    written = {}
    try:
        for idx, sb, eb in selected:
            fp = open(os.path.join(out_dir, f"slice_{idx:03d}.wav"), "wb")
            fp.write(make_wav_header(eb - sb))
            files[idx] = fp
            written[idx] = 0

        proc = await asyncio.create_subprocess_exec(
            ffmpeg_bin, "-v", "error", "-i", media_path,
            "-ac", "1", "-ar", str(SAMPLE_RATE), "-f", "s16le", "-",
            stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.PIPE,
        )
        assert proc.stdout is not None and proc.stderr is not None
        err_task = asyncio.create_task(proc.stderr.read())
        pos = 0
        stopped_early = False
        while True:
            chunk = await proc.stdout.read(65536)
            if not chunk:
                break
            b_start = pos
            b_end = pos + len(chunk)
            pos = b_end
            for idx, sb, eb in selected:
                if b_end <= sb or b_start >= eb:
                    continue
                ov_s = max(b_start, sb)
                ov_e = min(b_end, eb)
                if ov_e > ov_s:
                    files[idx].write(chunk[ov_s - b_start:ov_e - b_start])
                    written[idx] += (ov_e - ov_s)
            if pos >= max_end:
                stopped_early = True
                try:
                    proc.kill()
                except Exception:
                    pass
                break

        err_b = await err_task
        rc = await proc.wait()
        if not stopped_early and rc != 0:
            raise RuntimeError(f"ffmpeg dump failed ({rc}): {err_b.decode('utf-8', 'replace').strip()}")

        for idx, sb, eb in selected:
            fp = files[idx]
            if written[idx] != (eb - sb):
                fp.seek(0)
                fp.write(make_wav_header(written[idx]))
            fp.flush()
    finally:
        for fp in files.values():
            try:
                fp.close()
            except Exception:
                pass


async def run_slicer_plan(slicer_exe: str, ffmpeg_bin: str, media_path: str, target_sec: float, plan_csv: str) -> str:
    if slicer_exe:
        proc = await asyncio.create_subprocess_exec(
            slicer_exe, "plan", media_path, str(int(target_sec)), plan_csv,
            stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.PIPE,
        )
        out_b, err_b = await proc.communicate()
        out_s = out_b.decode("utf-8", "replace").strip()
        err_s = err_b.decode("utf-8", "replace").strip()
        if proc.returncode != 0:
            raise RuntimeError(f"slice_wav.exe plan failed ({proc.returncode}): {err_s or out_s}")
        return out_s
    if ffmpeg_bin:
        return await ffmpeg_plan(ffmpeg_bin, media_path, target_sec, plan_csv)
    raise RuntimeError("No audio decoder available: need Windows slice_wav.exe or ffmpeg on PATH.")


async def run_slicer_dump(slicer_exe: str, ffmpeg_bin: str, media_path: str, plan_csv: str, out_dir: str, indices: list) -> None:
    if slicer_exe:
        proc = await asyncio.create_subprocess_exec(
            slicer_exe, "dump", media_path, plan_csv, out_dir, *[str(i) for i in indices],
            stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.PIPE,
        )
        out_b, err_b = await proc.communicate()
        if proc.returncode != 0:
            err_s = err_b.decode("utf-8", "replace").strip() or out_b.decode("utf-8", "replace").strip()
            raise RuntimeError(f"slice_wav.exe dump failed ({proc.returncode}): {err_s}")
        return
    if ffmpeg_bin:
        await ffmpeg_dump(ffmpeg_bin, media_path, plan_csv, out_dir, indices)
        return
    raise RuntimeError("No audio decoder available: need Windows slice_wav.exe or ffmpeg on PATH.")


def load_plan_csv(plan_csv: str) -> list:
    rows = []
    with open(plan_csv, "r", encoding="utf-8") as f:
        for r in csv.DictReader(f):
            rows.append({
                "index": int(r["Index"]),
                "start_sec": float(r["StartSec"]),
                "end_sec": float(r["EndSec"]),
                "avg_energy": float(r["AvgEnergy"]),
                "active_sec": int(r.get("ActiveSec", 999)),
                "max_sec_energy": float(r.get("MaxSecEnergy", 999.0)),
            })
    return rows


def build_transcribe_prompt(media_name: str, sl: dict, wav_path: str, topic_hint: str) -> str:
    t_range = f"{fmt_mmss(sl['start_sec'])}–{fmt_mmss(sl['end_sec'])}"
    topic_block = f"课程/领域主题与常见术语参考：{topic_hint}\n\n" if topic_hint else ""
    return (
        f"你是一名专业的中文音视频逐字转写员。请立即调用 `read_file` 读取音频文件：\n"
        f"`{wav_path}`\n\n"
        f"该音频取自《{media_name}》的 {t_range} 片段（第 {sl['index']:02d} 段）。\n"
        f"{topic_block}"
        f"请严格遵守以下规则：\n"
        f"1. **完整逐字转写**：从头到尾听完整段音频，如实逐字转写全部说话与问答内容，**严禁概括总结、严禁省略或跳过任何句子**。\n"
        f"2. **术语与标点准确**：输出规范简体中文，加自然标点并合理分段；准确保留英文缩写、专业术语、代码/指令/寄存器/API 及数字拼写。\n"
        f"3. **忠实音频、禁止幻觉**：对静音、翻页、敲键盘、咳嗽等环境音不要编造文字（长静音可标 `[静音]` 或略过）；绝不编造外语；极个别听不清处标 `[听不清]`。\n"
        f"4. **纯净输出**：调用 `finish` 工具直接提交纯转写正文字符串，不要加开场白、时间戳标题或结尾总结。"
    )


async def extract_warmup_glossary(media_name: str, first_text: str) -> str:
    sample = first_text[:3000]
    prompt = (
        f"根据以下《{media_name}》开头一段逐字转写稿，用 1 行简洁中文概括课程/视频主题，"
        f"并列出其中出现及高度相关的 10～20 个专业术语、英文缩写或专有名词（用顿号分隔），"
        f"用于辅助后续音频分片的语音转写。直接通过 `finish` 返回该参考文本（不超过 250 字）。\n\n"
        f"---\n{sample}\n---"
    )
    try:
        hint = await agent(
            prompt=prompt,
            schema={"type": "string"},
            role=f"Glossary warmup ({media_name})",
            type_name="research",
            model="flash_lite",
        )
        return (hint or "").strip()[:400]
    except Exception as exc:
        log(f"Glossary warmup skipped ({exc})")
        return ""


def is_rate_limit_error(msg: str) -> bool:
    low = (msg or "").lower()
    return any(k in low for k in ("resource_exhausted", "429", "quota", "rate limit", "too many"))


def write_merged_markdown(
    media_path: str,
    out_path: str,
    slices: list,
    silent_set: set,
    txt_dir: str,
    is_partial: bool,
) -> int:
    title = os.path.splitext(os.path.basename(media_path))[0]
    total_sec = slices[-1]["end_sec"] if slices else 0.0
    lines = [
        f"# {title} — 完整逐字转写稿" + ("（部分完成，可重跑续转）" if is_partial else ""),
        "",
        f"- 源文件：`{media_path}`",
        f"- 总时长：`{fmt_mmss(total_sec)}`（共 {len(slices)} 段，跳过静音 {len(silent_set)} 段）",
        "- 转写引擎：Antigravity Gemini 多模态音频直读（16kHz PCM WAV 静音分段）",
        "",
        "---",
        "",
    ]

    total_chars = 0
    i = 0
    n = len(slices)
    while i < n:
        sl = slices[i]
        if sl["index"] in silent_set:
            j = i
            min_e = sl["avg_energy"]
            max_e = sl["avg_energy"]
            while j + 1 < n and slices[j + 1]["index"] in silent_set:
                j += 1
                min_e = min(min_e, slices[j]["avg_energy"])
                max_e = max(max_e, slices[j]["avg_energy"])
            t_range = f"{fmt_mmss(slices[i]['start_sec'])} – {fmt_mmss(slices[j]['end_sec'])}"
            lines.append(f"## [{t_range}] 静音 / 课间休息")
            lines.append("")
            lines.append(
                f"*（该区间平均音频能量 {min_e:.1f}–{max_e:.1f}，活跃语音极少，已自动跳过。）*"
            )
            lines.append("")
            i = j + 1
            continue

        idx = sl["index"]
        t_range = f"{fmt_mmss(sl['start_sec'])} – {fmt_mmss(sl['end_sec'])}"
        txt_path = os.path.join(txt_dir, f"slice_{idx:03d}.txt")
        lines.append(f"## [{t_range}] 第 {idx:02d} 段")
        lines.append("")
        if os.path.exists(txt_path):
            with open(txt_path, "r", encoding="utf-8") as f:
                body = f.read().strip()
            total_chars += len(body)
            lines.append(body)
        else:
            lines.append("*[该段转写失败，待重跑补录]*")
        lines.append("")
        i += 1

    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    tmp_path = out_path + ".tmp"
    with open(tmp_path, "w", encoding="utf-8") as f:
        f.write("\n".join(lines))
    os.replace(tmp_path, out_path)
    return total_chars


phase("Scan input media files")
media_files = collect_media_files(input_path)
log(f"Found {len(media_files)} media file(s) under: {input_path}")

plan_queue = []
for mp in media_files:
    out_md = resolve_output_md(mp)
    already_done = (not force) and os.path.isfile(out_md) and os.path.getsize(out_md) > 0
    plan_queue.append({
        "media": mp,
        "output": out_md,
        "status": "SKIPPED" if already_done else "PENDING",
    })

pending_count = sum(1 for item in plan_queue if item["status"] == "PENDING")
skipped_count = len(plan_queue) - pending_count
log(f"Queue summary: {pending_count} pending, {skipped_count} skipped (already transcribed).")

if dry_run:
    for item in plan_queue:
        log(f"  [{item['status']}] {os.path.basename(item['media'])} -> {item['output']}")
    print({
        "dry_run": True,
        "total_files": len(plan_queue),
        "pending": pending_count,
        "skipped": skipped_count,
        "items": plan_queue,
    })
else:
    slicer_exe = await ensure_windows_slicer()
    ffmpeg_bin = "" if slicer_exe else find_ffmpeg()
    if not slicer_exe and not ffmpeg_bin:
        raise RuntimeError(
            "Audio decoder not found. On Windows, ensure slice_wav.cs is present (auto-compiles with .NET Framework); "
            "on macOS/Linux, install ffmpeg."
        )
    log(f"Audio backend: {'slice_wav.exe (Windows Media Foundation)' if slicer_exe else ffmpeg_bin}")

    results = []
    work_base = os.path.join(tempfile.gettempdir(), "agy_batch_stt")
    os.makedirs(work_base, exist_ok=True)

    for file_idx, item in enumerate(plan_queue, 1):
        mp = item["media"]
        out_md = item["output"]
        media_name = os.path.basename(mp)

        if item["status"] == "SKIPPED":
            log(f"[{file_idx}/{len(plan_queue)}] SKIP (exists): {media_name}")
            results.append({"file": media_name, "status": "skipped", "output": out_md})
            continue

        t0 = time.time()
        phase(f"[{file_idx}/{len(plan_queue)}] {media_name}")
        st = os.stat(mp)
        key_src = f"{mp}|{st.st_size}|{int(st.st_mtime)}|{int(slice_sec)}"
        media_key = hashlib.sha1(key_src.encode("utf-8")).hexdigest()[:14]
        v_work = os.path.join(work_base, media_key)
        plan_csv = os.path.join(v_work, "plan.csv")
        wav_dir = os.path.join(v_work, "wavs")
        txt_dir = os.path.join(v_work, "transcripts")
        os.makedirs(wav_dir, exist_ok=True)
        os.makedirs(txt_dir, exist_ok=True)

        try:
            if not os.path.isfile(plan_csv) or os.path.getsize(plan_csv) == 0:
                log(f"Scanning silence cutpoints ({int(slice_sec)}s target): {media_name}")
                plan_out = await run_slicer_plan(slicer_exe, ffmpeg_bin, mp, slice_sec, plan_csv)
                log(plan_out)
            else:
                log(f"Resuming existing cutpoint plan for: {media_name}")

            slices = load_plan_csv(plan_csv)
            if not slices:
                raise RuntimeError("No slices produced by slicer.")

            silent_set = {
                s["index"]
                for s in slices
                if s["avg_energy"] < silence_avg_energy and s["active_sec"] < silence_active_sec
            }
            active_slices = [s for s in slices if s["index"] not in silent_set]
            if not active_slices:
                peak_max = max(s["max_sec_energy"] for s in slices)
                if peak_max >= 10.0:
                    log(f"Low-volume audio detected (maxSecEnergy={peak_max:.1f}); disabling silence skip for this file.")
                    silent_set = set()
                    active_slices = list(slices)

            by_idx = {s["index"]: s for s in slices}
            pending_indices = [
                s["index"]
                for s in active_slices
                if not (
                    os.path.isfile(os.path.join(txt_dir, f"slice_{s['index']:03d}.txt"))
                    and os.path.getsize(os.path.join(txt_dir, f"slice_{s['index']:03d}.txt")) > 0
                )
            ]

            log(
                f"Slices: total={len(slices)}, silent_skipped={len(silent_set)}, "
                f"active={len(active_slices)}, pending={len(pending_indices)}"
            )

            if pending_indices:
                log(f"Extracting {len(pending_indices)} pending WAV slice(s)...")
                await run_slicer_dump(slicer_exe, ffmpeg_bin, mp, plan_csv, wav_dir, pending_indices)

            topic_hint = user_topic or load_directory_glossary(mp)

            async def transcribe_one(idx: int, current_topic: str) -> dict:
                sl = by_idx[idx]
                t_range = f"{fmt_mmss(sl['start_sec'])}–{fmt_mmss(sl['end_sec'])}"
                txt_path = os.path.join(txt_dir, f"slice_{idx:03d}.txt")
                wav_path = os.path.join(wav_dir, f"slice_{idx:03d}.wav")

                if os.path.isfile(txt_path) and os.path.getsize(txt_path) > 0:
                    if os.path.exists(wav_path):
                        os.remove(wav_path)
                    return {"index": idx, "ok": True, "rate_limited": False}

                last_err = None
                hit_rl = False
                for attempt in range(1, 4):
                    try:
                        text = await agent(
                            prompt=build_transcribe_prompt(media_name, sl, wav_path, current_topic),
                            schema={"type": "string"},
                            role=f"{media_name} #{idx:02d} ({t_range})" + (f" retry {attempt}" if attempt > 1 else ""),
                            type_name="research",
                            model=model_tier,
                        )
                        cleaned = (text or "").strip()
                        if not cleaned:
                            raise ValueError("Empty transcript returned")
                        with open(txt_path, "w", encoding="utf-8") as f:
                            f.write(cleaned + "\n")
                        if os.path.exists(wav_path):
                            os.remove(wav_path)
                        log(f"  Slice #{idx:02d} [{t_range}] DONE ({len(cleaned)} chars)")
                        return {"index": idx, "ok": True, "rate_limited": hit_rl, "text": cleaned}
                    except Exception as exc:
                        last_err = str(exc)
                        if is_rate_limit_error(last_err):
                            hit_rl = True
                        log(f"  Slice #{idx:02d} [{t_range}] attempt {attempt}/3 failed: {last_err}")
                        if attempt < 3:
                            await asyncio.sleep(5 * (3 ** (attempt - 1)))

                return {"index": idx, "ok": False, "error": last_err, "rate_limited": hit_rl}

            failed_slices = []
            remaining = list(pending_indices)

            if not topic_hint and len(remaining) >= 2:
                first_idx = remaining.pop(0)
                first_res = await transcribe_one(first_idx, "")
                if first_res.get("ok"):
                    first_txt = first_res.get("text") or ""
                    if len(first_txt) >= 120:
                        topic_hint = await extract_warmup_glossary(media_name, first_txt)
                        if topic_hint:
                            log(f"Auto-extracted glossary: {topic_hint}")
                else:
                    failed_slices.append(first_res)

            eff_conc = base_concurrency
            while remaining:
                batch = remaining[:eff_conc]
                remaining = remaining[eff_conc:]
                batch_res = await parallel(batch, lambda idx: transcribe_one(idx, topic_hint))
                rl_hits = sum(1 for r in batch_res if r.get("rate_limited"))
                for r in batch_res:
                    if not r.get("ok"):
                        failed_slices.append(r)
                if rl_hits > 0 and remaining:
                    eff_conc = max(1, min(eff_conc - 1, 2))
                    log(f"Rate limit noticed; throttling concurrency to {eff_conc} and cooling down 20s...")
                    await asyncio.sleep(20)

            elapsed = round(time.time() - t0, 1)
            partial_path = out_md[:-3] + ".partial.md" if out_md.endswith(".md") else (out_md + ".partial.md")

            if not failed_slices:
                chars = write_merged_markdown(mp, out_md, slices, silent_set, txt_dir, is_partial=False)
                if os.path.exists(partial_path):
                    os.remove(partial_path)
                shutil.rmtree(v_work, ignore_errors=True)
                log(f"COMPLETED {media_name}: {chars} chars in {elapsed}s -> {out_md}")
                results.append({
                    "file": media_name,
                    "status": "done",
                    "chars": chars,
                    "elapsed_sec": elapsed,
                    "output": out_md,
                })
            else:
                chars = write_merged_markdown(mp, partial_path, slices, silent_set, txt_dir, is_partial=True)
                shutil.rmtree(wav_dir, ignore_errors=True)
                log(
                    f"PARTIAL {media_name}: {len(failed_slices)} slice(s) failed; "
                    f"saved partial draft to {partial_path} (rerun to resume)."
                )
                results.append({
                    "file": media_name,
                    "status": "partial",
                    "chars": chars,
                    "failed_slices": failed_slices,
                    "partial_output": partial_path,
                })
        except Exception as exc:
            log(f"ERROR processing {media_name}: {exc}")
            shutil.rmtree(wav_dir, ignore_errors=True)
            results.append({"file": media_name, "status": "error", "error": str(exc)})

    done_n = sum(1 for r in results if r["status"] == "done")
    skip_n = sum(1 for r in results if r["status"] == "skipped")
    fail_n = len(results) - done_n - skip_n
    summary = {
        "dry_run": False,
        "total_files": len(results),
        "done": done_n,
        "skipped": skip_n,
        "incomplete_or_error": fail_n,
        "results": results,
    }
    log(f"BATCH FINISHED: total={len(results)}, done={done_n}, skipped={skip_n}, incomplete={fail_n}")
    print(summary)
