@echo off
rem Optional OCR fallback (RapidOCR, about 85 MB). Logic in scripts\install.ps1 -Ocr.
rem Lucy reads screen text with the OCR built into Windows first. "InstallaOCR.cmd test" = non-interactive.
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
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" -Ocr %mode%
set "code=%errorlevel%"
if /i not "%~1"=="test" pause
exit /b %code%
