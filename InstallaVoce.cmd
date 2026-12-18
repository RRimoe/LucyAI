@echo off
rem Offline speech only (also opened by the tray menu). "InstallaVoce.cmd test" = non-interactive.
setlocal
cd /d "%~dp0"
if not exist "%~dp0scripts\install.ps1" (
  echo Extract the whole ZIP first: right-click, Extract All.
  echo Estrai prima tutto lo ZIP: clic destro, Estrai tutto.
  pause
  exit /b 1
)
set "mode="
if /i "%~1"=="test" set "mode=-Test"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" -VoiceOnly %mode%
set "code=%errorlevel%"
if /i not "%~1"=="test" pause
exit /b %code%
