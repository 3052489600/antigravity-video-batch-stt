#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SRC_DIR="${SCRIPT_DIR}/skill/video-batch-stt"
DST_DIR="${HOME}/.gemini/config/skills/video-batch-stt"

echo "[1/2] Installing Antigravity skill to ${DST_DIR}..."
mkdir -p "${DST_DIR}/scripts"
cp -f "${SRC_DIR}/SKILL.md" "${DST_DIR}/SKILL.md"
cp -f "${SRC_DIR}/scripts/batch_transcribe.py" "${DST_DIR}/scripts/batch_transcribe.py"
cp -f "${SRC_DIR}/scripts/slice_wav.cs" "${DST_DIR}/scripts/slice_wav.cs"

echo "[2/2] Checking dependencies (python3, ffmpeg)..."
if ! command -v python3 >/dev/null 2>&1; then
  echo "[WARN] python3 not found on PATH (required by Antigravity run_workflow)."
fi
if ! command -v ffmpeg >/dev/null 2>&1; then
  echo "[WARN] ffmpeg not found on PATH. Install ffmpeg (e.g. brew install ffmpeg / apt install ffmpeg)."
fi

echo ""
echo "Installation complete!"
echo "Open Antigravity and say: 批量转写 /path/to/videos"
