@echo off
setlocal
cd /d "%~dp0"
echo LucyAI - English and Italian offline speech, about 1 GB to download.
echo LucyAI - Voce locale italiana e inglese, circa 1 GB di download.
echo Close Lucy before updating existing models.
echo Chiudi Lucy prima di aggiornare i modelli.
if not exist ".voice\Scripts\python.exe" (
  py -3.12 -m venv .voice || py -3.11 -m venv .voice || python -m venv .voice || goto :missing
)
set "python=.voice\Scripts\python.exe"
"%python%" -c "import sys; sys.exit(not ((3,11) <= sys.version_info[:2] <= (3,12) and sys.maxsize > 2**32))" || goto :missing
"%python%" -m pip install --disable-pip-version-check -r voice\requirements.txt || goto :failed
"%python%" voice\install.py || goto :failed
"%python%" -I voice\worker.py --check || goto :failed
echo Ready. Launch Avvia.cmd and press Ctrl+Alt+V.
echo Voce pronta. Apri Avvia.cmd e premi Ctrl+Alt+V.
if /i not "%~1"=="test" pause
exit /b 0
:missing
echo Install 64-bit Python 3.12 or 3.11 from python.org with the py launcher.
echo Serve Python 3.12 o 3.11 a 64 bit da python.org, con il launcher py.
:failed
echo Installation failed. See the error above.
echo Installazione incompleta. Controlla il messaggio qui sopra.
if /i not "%~1"=="test" pause
exit /b 1
