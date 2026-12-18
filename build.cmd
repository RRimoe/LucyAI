@echo off
setlocal
cd /d "%~dp0"
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%fx%\csc.exe" (
  echo Windows 10 or 11 with .NET Framework 4.8 is required.
  echo Serve .NET Framework 4.8 su Windows 10 o 11.
  exit /b 1
)
if not exist bin mkdir bin
set "compiler=%fx%\csc.exe"
set "refs=/r:Microsoft.CSharp.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Drawing.dll,System.Windows.Forms.dll,UIAutomationClient.dll,UIAutomationTypes.dll"
set "flags=/nologo /codepage:65001 /optimize+ /platform:anycpu /win32manifest:src\app.manifest /resource:src\Lucy.xaml,Lucy.xaml"
"%compiler%" /lib:"%fx%\WPF" %refs% %flags% /target:winexe /out:bin\LucyAI.exe src\*.cs
if errorlevel 1 exit /b 1
if /i not "%~1"=="test" exit /b 0
"%compiler%" /lib:"%fx%\WPF" %refs% %flags% /target:exe /main:LucyAI.Tests /out:bin\Tests.exe src\*.cs tests\*.cs
if errorlevel 1 exit /b 1
bin\Tests.exe
exit /b %errorlevel%
