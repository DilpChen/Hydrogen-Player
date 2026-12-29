@echo off
setlocal
if not exist "%~dp0Portable\HydrogenPlayer.exe" goto incomplete
if not exist "%~dp0Portable\portable.flag" goto incomplete
start "" /d "%~dp0Portable" "%~dp0Portable\HydrogenPlayer.exe"
exit /b %errorlevel%

:incomplete
echo Portable files missing. Please extract the complete ZIP into a new folder.
pause
exit /b 1
