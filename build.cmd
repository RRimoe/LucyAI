@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
dotnet build LucyAI.csproj -c Release --nologo -v quiet || exit /b 1
dotnet build mcp\LucyMcp.csproj -c Release --nologo -v quiet || exit /b 1
cargo build --manifest-path native\Cargo.toml --release --locked || exit /b 1
copy /y "native\target\release\lucy_decision.dll" "bin\lucy_decision.dll" >nul || exit /b 1
echo Preparing and checking MiniLM...
start "" /wait "bin\LucyAI.exe" --prepare
if errorlevel 1 (
  echo Could not prepare MiniLM. Check network, folder permissions and x64 runtime.
  exit /b 1
)
if /i not "%~1"=="test" exit /b 0
cargo test --manifest-path native\Cargo.toml --locked || exit /b 1
dotnet build tests\Tests.csproj -c Release --nologo -v quiet || exit /b 1
bin\Tests.exe || exit /b 1
bin\Tests.exe --decision . || exit /b 1
