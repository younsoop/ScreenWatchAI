@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>&1 || (echo .NET 8 SDK is required.& pause& exit /b 1)
dotnet restore ScreenWatchAI.csproj || (pause& exit /b 1)
dotnet build ScreenWatchAI.csproj -c Release --no-restore || (pause& exit /b 1)
dotnet run --project Tests\ScreenWatchAI.Tests.csproj -c Release || (pause& exit /b 1)
dotnet publish ScreenWatchAI.csproj -c Release -r win-x64 --self-contained true -o "%~dp0release-output" || (pause& exit /b 1)
echo Build and tests passed. Run release-output\ScreenWatchAI.exe
pause
