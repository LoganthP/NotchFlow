@echo off
rem Quick loop: builds NotchFlow (no tests) and launches it; output goes to .claude-sync\build.log (used by Claude to read results).
cd /d "%~dp0"
if not exist .claude-sync mkdir .claude-sync
set DOTNET=dotnet
where dotnet >nul 2>&1 || set DOTNET=%USERPROFILE%\.dotnet\dotnet.exe
echo === %DATE% %TIME% === > .claude-sync\build.log
echo. > .claude-sync\test.log
"%DOTNET%" --list-sdks >> .claude-sync\build.log 2>&1
if exist "src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe" (
  start "" /wait /b "src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe" --exit
)
timeout /t 3 /nobreak >nul
taskkill /im NotchFlow.exe /f >nul 2>&1
"%DOTNET%" build src\NotchFlow.App\NotchFlow.App.csproj -c Debug -r win-x64 -p:Platform=x64 -clp:ErrorsOnly;Summary >> .claude-sync\build.log 2>&1
echo BUILD_EXIT=%ERRORLEVEL% >> .claude-sync\build.log
set NOTCHFLOW_UI_TRACE=1
findstr /c:"BUILD_EXIT=0" .claude-sync\build.log >nul && start "" "src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe"
echo DONE >> .claude-sync\build.log
