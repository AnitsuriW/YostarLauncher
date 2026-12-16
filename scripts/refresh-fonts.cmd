@echo off
setlocal
cd /d "%~dp0.."
powershell -NoProfile -ExecutionPolicy Bypass -File ".\scripts\build.ps1" -Refresh
if errorlevel 1 (echo FAILED) else (echo DONE - launcher rebuilt.)
pause
