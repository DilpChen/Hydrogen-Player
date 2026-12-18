@echo off
if not exist "%~dp0Portable\HydrogenPlayer.exe" (
    echo Portable build missing. Extract the complete ZIP again.
    pause
    exit /b 1
)
if not exist "%~dp0Portable\portable.flag" (
    echo WARNING: Portable\portable.flag is missing.
    echo Portable data may be written to the wrong location: %%LOCALAPPDATA%%\HydrogenPlayer.
    echo Extract the complete ZIP to a new folder to restore portable.flag.
    pause
    exit /b 2
)
start "" /d "%~dp0Portable" "%~dp0Portable\HydrogenPlayer.exe"
