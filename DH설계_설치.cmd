@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0dh-suite\install_home.ps1" %*
pause
