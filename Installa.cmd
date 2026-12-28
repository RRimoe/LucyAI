@echo off
setlocal
cd /d "%~dp0"
if not exist "bin\LucyAI.exe" (
  echo Estrai tutto lo ZIP in una cartella nuova. Manca bin\LucyAI.exe.
  echo Extract the entire ZIP into a new folder. Missing bin\LucyAI.exe.
  pause
  exit /b 1
)
start "" "%~dp0bin\LucyAI.exe"
if errorlevel 1 (
  echo Windows non ha avviato LucyAI.exe. Contatta il supporto IT.
  echo Windows could not start LucyAI.exe. Please contact IT.
  pause
  exit /b 1
)
