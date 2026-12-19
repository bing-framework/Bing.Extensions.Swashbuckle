@echo off
setlocal
pwsh -NoProfile -File "%~dp0eng\pack-candidate.ps1" %*
exit /b %errorlevel%
