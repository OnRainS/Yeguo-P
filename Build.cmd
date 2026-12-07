@echo off
cd /d "%~dp0"
if exist "..\Release\YeGuo-P-win-x64\YeGuo.P.exe" (
  if not exist "..\Build\Ready\YeGuo-P-win-x64.zip" (
    python build.py --prepare
    if errorlevel 1 goto fail
  )
  echo Close YeGuo P before replacing the installed release.
  choice /C YN /M "Install the prepared release and preserve UserData"
  if errorlevel 2 goto done
  python build.py --install-prepared
) else (
  python build.py
)
if errorlevel 1 goto fail
goto done
:fail
echo BUILD OR INSTALL FAILED
:done
pause
