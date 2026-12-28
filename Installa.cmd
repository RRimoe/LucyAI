@echo off
rem LucyAI: one-click install. Logic in scripts\install.ps1.
rem   Installa.cmd           install or update everything (also resumes an interrupted install)
rem   Installa.cmd voce      offline speech only          (voice)
rem   Installa.cmd decision  optional local decision encoder (about 138 MB after voice)
rem   Installa.cmd ocr       optional OCR fallback        (about 85 MB)
rem   Installa.cmd modello   optional local language model (model, 1.3 to 6 GB)
rem   Installa.cmd visione   optional local vision        (vision, model plus 0.7 to 0.9 GB)
rem   Add "pip" to resume inside an existing private Python 3.12 .voice without uv.
rem   Add "test" (for example "Installa.cmd voce test") for a non-interactive run.
rem The same choices are in Lucy's tray menu under Componenti / Add-ons.
setlocal
cd /d "%~dp0"
if not exist "%~dp0scripts\install.ps1" (
  echo Extract the whole ZIP first: right-click, Extract All.
  echo Estrai prima tutto lo ZIP: clic destro, Estrai tutto.
  pause
  exit /b 1
)
set "part="
set "packages="
set "mode="
set "quiet="
for %%a in (%*) do (
  if /i "%%~a"=="pip" set "packages=-PrivatePip"
  if /i "%%~a"=="test" (set "mode=-Test" & set "quiet=1")
  if /i "%%~a"=="voce" set "part=-VoiceOnly"
  if /i "%%~a"=="voice" set "part=-VoiceOnly"
  if /i "%%~a"=="decision" set "part=-Decision"
  if /i "%%~a"=="ocr" set "part=-Ocr"
  if /i "%%~a"=="modello" set "part=-Llm"
  if /i "%%~a"=="model" set "part=-Llm"
  if /i "%%~a"=="visione" set "part=-Vision"
  if /i "%%~a"=="vision" set "part=-Vision"
)
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" %part% %packages% %mode%
set "code=%errorlevel%"
if not defined quiet pause
exit /b %code%
