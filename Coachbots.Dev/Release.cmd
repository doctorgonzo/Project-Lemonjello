@echo off
rem Makes a release of what is committed and pushed: tags it release-DATE-TIME (local time) and pushes the tag,
rem which starts Coachbots.Dev\release.ps1 in its own window (build, publish, restart the server).
cd /d "%~dp0.."
for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmm"') do set STAMP=%%i
echo This releases the commit that is checked out as release-%STAMP%:
git log --oneline -1
set /p OK=Build it, publish it to players and restart the server? (y/n) 
if /i not "%OK%"=="y" exit /b 0
git push origin HEAD || (echo The push failed. & pause & exit /b 1)
git tag release-%STAMP% || (pause & exit /b 1)
git push origin release-%STAMP%
pause
