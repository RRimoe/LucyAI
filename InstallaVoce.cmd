@echo off
setlocal
cd /d "%~dp0"
echo LucyAI - English and Italian offline speech, about 1 GB to download.
echo LucyAI - Voce locale italiana e inglese, circa 1 GB di download.
echo Close Lucy before updating existing models.
echo Chiudi Lucy prima di aggiornare i modelli.
set "launcher="
python -I voice\setup_env.py --probe >nul 2>nul && set "launcher=python"
if not defined launcher (
  py -3 -I voice\setup_env.py --probe >nul 2>nul && set "launcher=py -3"
)
if not defined launcher (
  python3 -I voice\setup_env.py --probe >nul 2>nul && set "launcher=python3"
)
if not defined launcher goto :missing
%launcher% -I voice\setup_env.py || goto :failed
echo Ready. Launch Avvia.cmd and press Ctrl+Alt+V.
echo Voce pronta. Apri Avvia.cmd e premi Ctrl+Alt+V.
if /i not "%~1"=="test" pause
exit /b 0
:missing
echo Install 64-bit Python 3.12 or later. Enable python or py in PATH.
echo Serve Python 3.12 o successivo a 64 bit, con python o py nel PATH.
:failed
echo Installation failed. See the error above.
echo Installazione incompleta. Controlla il messaggio qui sopra.
if /i not "%~1"=="test" pause
exit /b 1
