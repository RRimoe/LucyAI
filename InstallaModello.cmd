@echo off
rem Optional local language model (llama.cpp + Qwen GGUF). Logic in scripts\install.ps1 -Llm.
rem "InstallaModello.cmd test" = non-interactive (no questions).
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
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" -Llm %mode%
set "code=%errorlevel%"
if /i not "%~1"=="test" pause
exit /b %code%
