@echo off
rem Builds and tests NotchFlow; output goes to .claude-sync\build.log (used by Claude to read results).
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
"%DOTNET%" test tests\NotchFlow.Core.Tests -c Debug >> .claude-sync\test.log 2>&1
"%DOTNET%" test tests\NotchFlow.Motion.Tests -c Debug >> .claude-sync\test.log 2>&1
"%DOTNET%" test tests\NotchFlow.Windows.Tests -c Debug -p:Platform=x64 >> .claude-sync\test.log 2>&1
echo DONE >> .claude-sync\build.log
