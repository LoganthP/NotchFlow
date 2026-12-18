@echo off
cd /d "%~dp0"
set EXE=src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe
start "" /wait /b "%EXE%" --exit
timeout /t 3 /nobreak >nul
start "" "%EXE%" --background
timeout /t 25 /nobreak >nul
call nf-measure.cmd island-only
