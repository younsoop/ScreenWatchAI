@echo off
cd /d "%~dp0"
if not exist "release-output\ScreenWatchAI.exe" (
  echo Run build.bat first.
  pause
  exit /b 1
)
start "" "%~dp0release-output\ScreenWatchAI.exe"
