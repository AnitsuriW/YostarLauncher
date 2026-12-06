@echo off
setlocal
cd /d "%~dp0"
pwsh -NoProfile -File ".\src\font-preview\build.ps1" -Refresh
if errorlevel 1 (echo FAILED) else (echo DONE - local preview rebuilt.)
pause
