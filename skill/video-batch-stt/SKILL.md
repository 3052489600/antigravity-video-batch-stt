---
name: video-batch-stt
description: >-
  Batch transcribe local video or audio files (single file or entire folder) into
  high-accuracy verbatim Simplified Chinese transcripts (`<视频名>_完整逐字稿.md`)
  using local silence-aware audio slicing and parallel Antigravity multimodal
  audio transcription. Use this skill whenever the user asks to batch transcribe
  videos/audios, transcribe a folder of courses/lectures, or convert long local
  media files into verbatim text transcripts.
---

# Video Batch Speech-to-Text (`video-batch-stt`)

Converts one or many local video/audio files into `<视频名>_完整逐字稿.md`
using:
1. Local streaming silence-aware audio slicing (16kHz 16-bit mono WAV):
   - **Windows**: Native Windows Media Foundation via [slice_wav.cs](./scripts/slice_wav.cs)
     (zero `ffmpeg` dependency; auto-compiled locally to `slice_wav.exe` with
     built-in `.NET Framework csc.exe` on first run if not already compiled).
   - **macOS / Linux** (or Windows fallback): `ffmpeg` streaming decode with
     identical silence-cutpoint and silence-block skipping logic.
2. Parallel Antigravity multimodal `research` agents (`flash` by default)
   orchestrated by [batch_transcribe.py](./scripts/batch_transcribe.py) via
   `run_workflow`.
3. Per-slice resume checkpoints (`<temp>/agy_batch_stt/`) and immediate temp WAV
   deletion as each slice completes.

## Procedure

1. Resolve the path to `scripts/batch_transcribe.py` relative to this `SKILL.md`
   file (typically `~/.gemini/config/skills/video-batch-stt/scripts/batch_transcribe.py`).

2. Identify the target file or folder path from the user's request (`input_path`),
   plus any optional parameters mentioned by the user:
   - `input_path` (string, **required**): Absolute path to a single media file
     or a directory containing media files.
   - `recursive` (boolean, default `false`): Scan subdirectories recursively.
   - `output_dir` (string, default `""`): Output folder for `*_完整逐字稿.md`.
     Leave empty to write beside each source media file.
   - `topic` (string, default `""`): Domain context / technical glossary hints.
     If omitted, the workflow checks for `glossary.txt` in the media folder, or
     automatically warms up a glossary from the first active slice.
   - `slice_sec` (number, default `300`): Target slice duration in seconds
     (recommended `300`, i.e., 5 minutes / ~9.2 MB per WAV).
   - `concurrency` (integer, default `4`): Concurrent transcription agents per
     file (`1`–`6`). Automatically throttles down if rate limits occur.
   - `model` (string, default `"flash"`): Subagent model tier (`"flash"`,
     `"flash_lite"`, `"inherit"`, `"pro"`).
   - `force` (boolean, default `false`): Re-transcribe even if
     `<视频名>_完整逐字稿.md` already exists. Default `false` skips completed
     files automatically.
   - `dry_run` (boolean, default `false`): Scan and preview pending vs. skipped
     files without decoding or invoking agents.

3. Invoke `run_workflow` with:
   - `ScriptPath`: Absolute path to `scripts/batch_transcribe.py` in this skill directory.
   - `Cwd`: Absolute path to `scripts/` in this skill directory.
   - `Description`: Concise summary of the batch job (e.g., `"Batch transcribe videos in <dir>"`).
   - `Args`: JSON object containing `input_path` and any optional overrides.

4. Wait for the background workflow notification (do not poll). If the user is
   queuing many multi-hour videos in one run, recommend `/goal` for unattended
   long runs.

5. When the workflow completes, report:
   - Total files done, skipped, and any partial/failed files.
   - Clickable `file:///` links to the generated `<视频名>_完整逐字稿.md` files.
   - If any file ended as `partial`, let the user know re-running with the same
     `input_path` automatically resumes only the missing slices.
