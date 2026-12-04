@echo off
rem EPANET 2.2 화면 프로그램(Lazarus 판) 빌드 - 결과: bin\Epanet2w_DH.exe
rem 필요: Lazarus 4.8 (32비트, %USERPROFILE%\Lazarus48)
"%USERPROFILE%\Lazarus48\lazbuild.exe" "%~dp0src\epanet2w\Epanet2w.lpi" %*
if errorlevel 1 exit /b 1

rem 실행에 필요한 원본 엔진 DLL 과 도움말을 bin 에 둔다(없을 때만).
rem 원본은 AI 폴더 아래 어딘가의 epanet2.2 폴더(참고자료\epanet2.2)에서 찾는다.
set ORIG=
for /d %%D in ("%~dp0..\..\*") do if exist "%%~D\epanet2.2\epanet2.dll" set "ORIG=%%~D\epanet2.2"
if defined ORIG for %%F in (epanet2.dll EPANET2.chm Tutorial.chm) do (
  if not exist "%~dp0bin\%%F" copy /y "%ORIG%\%%F" "%~dp0bin\" >nul
)
echo bin\Epanet2w_DH.exe
