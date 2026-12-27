@echo off
cd /d "%~dp0"
pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Local.ps1" -Mode Release
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo Local installer: %~dp0Build\Velopack\YeGuoP-Setup.exe
