@echo off
rem Builds bin\LucyAI.exe and bin\LucyMcp.exe ("build.cmd test" also builds and runs bin\Tests.exe).
rem Needs the .NET SDK 8 or later: the one in PATH, the private copy in tools\dotnet that
rem Installa.cmd downloads for source copies, or LUCYAI_DOTNET. The app itself runs on the
rem .NET Framework 4.8 included in Windows 10 and 11, so users of the release ZIP need nothing.
setlocal
cd /d "%~dp0"
set "dotnet=%LUCYAI_DOTNET%"
if not defined dotnet if exist "%~dp0tools\dotnet\dotnet.exe" set "dotnet=%~dp0tools\dotnet\dotnet.exe"
if not defined dotnet set "dotnet=dotnet"
"%dotnet%" --list-sdks 2>nul | findstr /r "^[0-9]" >nul
if errorlevel 1 (
  echo The .NET SDK is needed to compile Lucy: run Installa.cmd, or install it from https://dot.net
  echo Per compilare Lucy serve .NET SDK: esegui Installa.cmd oppure installalo da https://dot.net
  exit /b 1
)
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
"%dotnet%" build LucyAI.csproj -c Release --nologo -v quiet
if errorlevel 1 exit /b 1
"%dotnet%" build mcp\LucyMcp.csproj -c Release --nologo -v quiet
if errorlevel 1 exit /b 1
if /i not "%~1"=="test" exit /b 0
"%dotnet%" build tests\Tests.csproj -c Release --nologo -v quiet
if errorlevel 1 exit /b 1
bin\Tests.exe
exit /b %errorlevel%
