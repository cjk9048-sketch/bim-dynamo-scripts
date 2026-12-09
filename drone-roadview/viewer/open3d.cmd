@echo off
rem DH AeroSite - open this 3D model. Double-click this file (index.html cannot be opened directly in a browser).
setlocal
set "D=%~dp0"
set "E=%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"
if not exist "%E%" set "E=%ProgramFiles%\Microsoft\Edge\Application\msedge.exe"
if not exist "%E%" set "E=%ProgramFiles%\Google\Chrome\Application\chrome.exe"
if not exist "%E%" set "E=%LocalAppData%\Google\Chrome\Application\chrome.exe"
if not exist "%E%" (
  echo Edge / Chrome not found.
  pause
  exit /b 1
)
if not exist "%D%index.html" (
  echo index.html not found next to this file.
  pause
  exit /b 1
)
start "" "%E%" --allow-file-access-from-files --user-data-dir="%LocalAppData%\DH.Roadview\viewer_browser" --no-first-run --no-default-browser-check --app="file:///%D:\=/%index.html"
