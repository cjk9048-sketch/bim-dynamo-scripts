@echo off
rem DH.Grading add-in uninstaller. Commands are ASCII; Korean is only in echo lines. Saved as CP949 + CRLF on purpose.
setlocal
echo ==== DH 설계(정지 · 관로) 플러그인 제거 ====
echo.
"%SystemRoot%\System32\tasklist.exe" /FI "IMAGENAME eq acad.exe" 2>nul | "%SystemRoot%\System32\find.exe" /I "acad.exe" >nul
if not errorlevel 1 goto running
set "PF86=%ProgramFiles(x86)%"
set FOUND=0
call :scan "%APPDATA%\Autodesk\ApplicationPlugins"
call :scan "%ProgramData%\Autodesk\ApplicationPlugins"
call :scan "%ProgramFiles%\Autodesk\ApplicationPlugins"
if defined PF86 call :scan "%PF86%\Autodesk\ApplicationPlugins"
echo.
if "%FOUND%"=="0" echo 지울 것이 없습니다.
echo 끝났습니다. 좌표계 정의와 도면은 그대로 둡니다.
pause
exit /b 0

:running
echo Civil 3D 가 켜져 있습니다. 완전히 닫고 다시 실행하세요.
echo 아무것도 지우지 않았습니다.
pause
exit /b 1

:scan
if not exist "%~1" exit /b 0
for /d %%D in ("%~1\DH.Grading*") do call :del "%%~fD"
if exist "%~1\DH.Pipe.bundle\Contents\DH.Pipe.Civil.dll" call :del "%~1\DH.Pipe.bundle"
exit /b 0

:del
set FOUND=1
rmdir /s /q "%~1" 2>nul
if exist "%~1" goto delfail
echo 지움: %~1
exit /b 0

:delfail
echo 못 지움: %~1
echo    관리자 권한이 필요하거나 파일이 사용 중입니다. 이 폴더를 직접 지워 주세요.
exit /b 0
