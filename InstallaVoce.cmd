@echo off
setlocal
cd /d "%~dp0"
echo LucyAI - Installazione locale voce italiana, circa 1 GB di download.
echo Chiudi Lucy prima di aggiornare i modelli.
if not exist ".voice\Scripts\python.exe" (
  py -3.12 -m venv .voice || py -3.11 -m venv .voice || python -m venv .voice || goto :missing
)
set "python=.voice\Scripts\python.exe"
"%python%" -c "import sys; sys.exit(not ((3,11) <= sys.version_info[:2] <= (3,12) and sys.maxsize > 2**32))" || goto :missing
"%python%" -m pip install --disable-pip-version-check -r voice\requirements.txt || goto :failed
"%python%" voice\install.py || goto :failed
"%python%" -I voice\worker.py --check || goto :failed
echo Voce pronta. Apri Avvia.cmd e premi Ctrl+Alt+V.
if /i not "%~1"=="test" pause
exit /b 0
:missing
echo Serve Python 3.12 o 3.11 a 64 bit da python.org, con il launcher py.
:failed
echo Installazione incompleta. Controlla il messaggio qui sopra.
if /i not "%~1"=="test" pause
exit /b 1
