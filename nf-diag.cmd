@echo off
cd /d "%~dp0"
wevtutil qe Application /c:6 /rd:true /f:text /q:"*[System[Provider[@Name='.NET Runtime' or @Name='Application Error']]]" > .claude-sync\events.txt 2>&1
echo DONE>> .claude-sync\events.txt
