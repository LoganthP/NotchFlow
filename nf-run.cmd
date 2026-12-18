@echo off
rem Launches the Debug build of NotchFlow.
cd /d "%~dp0"
start "" "src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe" %*
