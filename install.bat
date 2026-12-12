@echo off
setlocal
set "SRC_DIR=%~dp0skill\video-batch-stt"
set "DST_DIR=%USERPROFILE%\.gemini\config\skills\video-batch-stt"
echo [1/3] Installing Antigravity skill to "%DST_DIR%"...
if not exist "%DST_DIR%\scripts" mkdir "%DST_DIR%\scripts"
copy /Y "%SRC_DIR%\SKILL.md" "%DST_DIR%\SKILL.md" >nul
copy /Y "%SRC_DIR%\scripts\batch_transcribe.py" "%DST_DIR%\scripts\batch_transcribe.py" >nul
copy /Y "%SRC_DIR%\scripts\slice_wav.cs" "%DST_DIR%\scripts\slice_wav.cs" >nul
echo [2/3] Compiling local Windows Media Foundation slicer (slice_wav.exe)...
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if exist "%CSC%" (
    "%CSC%" /nologo /warn:4 /target:exe /platform:x64 /optimize+ /utf8output /out:"%DST_DIR%\scripts\slice_wav.exe" "%DST_DIR%\scripts\slice_wav.cs"
    if errorlevel 1 (
        echo [WARN] Failed to compile slice_wav.exe. Will fall back to ffmpeg if installed.
    ) else (
        echo [OK] Compiled slice_wav.exe successfully.
    )
) else (
    echo [WARN] .NET Framework csc.exe not found. Ensure ffmpeg is installed on PATH.
)
echo [3/3] Checking Python 3.8+ (required by Antigravity run_workflow)...
where python >nul 2>nul
if errorlevel 1 (
    where python3 >nul 2>nul
    if errorlevel 1 (
        echo [WARN] Python 3 not found on PATH. Please install Python 3.8+.
    ) else (
        echo [OK] python3 found.
    )
) else (
    echo [OK] python found.
)
echo.
echo Installation complete! Restart is not required.
echo Open Antigravity and ask to batch transcribe your video folder.
if "%~1"=="--no-pause" exit /b 0
pause
