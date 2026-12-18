@echo off
cd /d "%~dp0"
set TAG=workspace-open
timeout /t 12 /nobreak >nul
typeperf "\Process(NotchFlow)\%% Processor Time" "\Process(NotchFlow)\Working Set - Private" "\Process(NotchFlow)\Private Bytes" "\Process(NotchFlow)\Handle Count" "\Process(NotchFlow)\Thread Count" -si 1 -sc 30 -y -f CSV -o .claude-sync\perf-%TAG%.csv > .claude-sync\perf-%TAG%.log 2>&1
echo DONE> .claude-sync\perf-%TAG%.done
