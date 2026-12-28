@echo off
setlocal
where node.exe >nul 2>&1 || (echo Install Node.js 20 or later first. & pause & exit /b 1)
node -e "if(Number(process.versions.node.split('.')[0])<20)process.exit(1)" || (echo Node.js 20 or later required. & pause & exit /b 1)
where npm.cmd >nul 2>&1 || (echo npm is required. & pause & exit /b 1)
echo This installs KorDoc 4.25.86 locally. No document is uploaded.
call npm.cmd install --prefix "%LOCALAPPDATA%\ScreenWatchAI\KorDoc" --save-exact --no-audit --no-fund kordoc@4.25.86
if errorlevel 1 (echo Installation failed. & pause & exit /b 1)
echo Installation complete. Restart ScreenWatch AI or use KorDoc check.
pause
