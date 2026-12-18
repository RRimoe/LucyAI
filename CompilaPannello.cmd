@echo off
setlocal
cd /d "%~dp0panel"
call npm install --no-audit --no-fund || exit /b 1
call npm run build || exit /b 1
cd src-tauri
cargo build --release || exit /b 1
if not exist ..\..\bin mkdir ..\..\bin
copy /y target\release\lucy-panel.exe ..\..\bin\
