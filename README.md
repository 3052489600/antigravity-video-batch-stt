# Antigravity Video Batch STT (`video-batch-stt`)

一个专为 **Google Antigravity** 打造的全局批量长视频/音频高精度逐字转写 Skill。  
无需额外付费 API Key，直接调用本地静音切片 + Antigravity 原生 Gemini 多模态音频并发听写，将单个或整个文件夹的课程/录屏自动转为干净的 `<视频名>_完整逐字稿.md`。

## 核心特性

- **满血多模态精度**：直接将 16kHz 16-bit 单声道 WAV 切片喂给 Gemini 多模态上下文，专业技术术语、中英混说、代码与缩写还原度极高，告别实时语音通道的乱译与外语幻觉。
- **Windows 零依赖流式切片**：内置仅 ~400 行纯 C# 源码（`slice_wav.cs`），安装或首次运行时自动用系统自带 `.NET Framework` 现场编译为 ~20 KB 的原生 Windows Media Foundation 切片器，**无需安装 `ffmpeg`**，且纯源码分发无杀软误报；macOS / Linux 自动回退到 `ffmpeg`。
- **自然静音切分 + 纯静音段自动跳过**：按 20ms 能量在目标时长（默认 5 分钟）±20 秒内吸附静音谷底切分不断句；同时按平均能量与每秒活跃时长自动识别课间关麦/长时间静音并跳过（不切 WAV、不耗额度），并自带极小声录音兜底保护。
- **自动术语预热**：支持手动传 `topic` 或在目录放置 `glossary.txt`；若未提供，自动用首个活跃分片提炼课程高频术语表注入后续并发分片。
- **极低内存/磁盘占用 + 断点续传**：视频间串行、片内默认 4 路并发（遇限流自动降档退避）；临时 WAV 存放在系统 `%TEMP%/agy_batch_stt/`，**每转完一片立即删除对应 WAV**；支持幂等跳过已完成文件，中断后重跑自动从失败片段续转。
- **纯净输出**：每个视频仅在同目录（或指定输出目录）原子写入 `<视频名>_完整逐字稿.md`，不生成多余文件。

## 环境要求

- **Google Antigravity**（已登录可用）
- **Python 3.8+**（在 `PATH` 中，供 Antigravity `run_workflow` 执行编排脚本）
- **Windows**：无额外依赖（使用系统自带 Windows Media Foundation 与 `.NET Framework`）
- **macOS / Linux**：需安装 `ffmpeg`（`brew install ffmpeg` 或 `sudo apt install ffmpeg`）

## 快速安装

### Windows
1. 下载或克隆本仓库到本地；
2. 双击运行 **`install.bat`**（自动复制到 `%USERPROFILE%\.gemini\config\skills\video-batch-stt\` 并在本机编译 `slice_wav.exe`）。

### macOS / Linux
```bash
chmod +x install.sh && ./install.sh
```

> 安装完成后无需重启，Antigravity 会自动发现全局 Skill `video-batch-stt`。

## 使用方法

直接在任意 Antigravity 对话中发送自然语言即可：

- **批量转写整个文件夹**：
  > 批量转写 `D:\课程\C++逆向\` 里的所有视频
- **递归扫描子目录 + 指定课程背景**：
  > 递归批量转写 `D:\课程\`，主题是 Windows 内核驱动与 C++ 逆向
- **仅预览队列（不切片、不耗额度）**：
  > 先 dry_run 扫描一下 `D:\课程\` 有哪些视频还没转写
- **强制重转已有文件**：
  > 强制重新转写 `D:\课程\第03讲.mp4`

### 可选参数一览

| 参数 | 默认值 | 说明 |
| :--- | :--- | :--- |
| `input_path` | *(必填)* | 单个音视频文件或目录绝对路径 |
| `recursive` | `false` | 是否递归扫描子目录 |
| `output_dir` | `""` | 统一输出目录（留空则输出到源视频同目录） |
| `topic` | `""` | 领域主题与术语提示（留空会自动读目录内 `glossary.txt` 或首片预热） |
| `slice_sec` | `300` | 单片目标时长（秒），推荐 `300`（5 分钟 ≈ 9.2 MB WAV） |
| `concurrency` | `4` | 单视频片内并发数（`1`–`6`，遇限流自动降档） |
| `model` | `"flash"` | 子代理模型档位（`"flash"` / `"flash_lite"` / `"inherit"` / `"pro"`） |
| `force` | `false` | 是否覆盖已存在的 `<视频名>_完整逐字稿.md` |
| `dry_run` | `false` | 仅预览待转写/已跳过队列，不执行转写 |

### 进阶技巧

- **整套课专用术语表**：在视频目录放一个 UTF-8 编码的 `glossary.txt`（写上课程专有名词、英文缩写），该目录下所有视频会自动读取注入。
- **几十小时超长批量队列**：在 Antigravity 中配合 `/goal` 命令挂机持续跑完。
- **固定文件夹定时巡检**：可配合 Antigravity 原生 `/automation` 定期扫描指定待转写文件夹，实现无人值守自动出稿。

## 目录结构

```text
.
├── install.bat                                # Windows 一键安装 + 现场编译脚本
├── install.sh                                 # macOS / Linux 一键安装脚本
├── LICENSE                                    # MIT License
├── README.md
└── skill/
    └── video-batch-stt/
        ├── SKILL.md                           # Antigravity 全局技能说明书
        └── scripts/
            ├── slice_wav.cs                   # Windows Media Foundation 流式静音切片器源码
            └── batch_transcribe.py            # 通用批量转写工作流编排脚本
```

## License

[MIT](./LICENSE)
