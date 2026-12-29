@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "HERE=%~dp0"
set "EXE=%~dp0bin\LucyAI.exe"
set "REPORT=%~dp0Diagnosi.txt"
set "CODE=0"
echo.
echo  LucyAI
echo.
if "%HERE:~0,2%"=="\\" goto network
if not exist "%EXE%" goto missing

start "" "%EXE%"
set "CODE=%ERRORLEVEL%"
if not "%CODE%"=="0" goto failed
echo  Avvio in corso... / Starting...
rem A healthy Lucy is still running after a few seconds.
ping -n 9 127.0.0.1 >nul 2>&1
"%SystemRoot%\System32\tasklist.exe" /fi "imagename eq LucyAI.exe" 2>nul | "%SystemRoot%\System32\find.exe" /i "LucyAI.exe" >nul
if errorlevel 1 goto closed
exit /b 0

:network
echo  Questa cartella e' in rete. Copia tutta la cartella di Lucy sul disco del PC e riprova.
echo  This is a network folder. Copy the whole Lucy folder to this PC and try again.
goto end

:missing
echo  Manca bin\LucyAI.exe.
echo   - Hai aperto lo ZIP senza estrarlo? Clic destro sullo ZIP, Estrai tutto, poi riprova.
echo   - Lo avevi estratto? Allora l'antivirus puo' averlo messo in quarantena:
echo     guarda la cronologia di Sicurezza di Windows o chiedi all'IT.
echo.
echo  bin\LucyAI.exe is missing. Extract the whole ZIP first. If you already did,
echo  the antivirus may have quarantined it: check its history or ask IT.
set "CODE=missing"
goto report

:closed
echo  Lucy si e' aperta e si e' chiusa subito.
echo  Lucy started and closed right away.
set "CODE=closed"
goto report

:failed
echo  Windows non ha avviato LucyAI.exe. Codice %CODE%.
echo  Windows did not start LucyAI.exe. Code %CODE%.
echo.
if "%CODE%"=="1260" goto policy
if "%CODE%"=="4551" goto control
if "%CODE%"=="577" goto control
if "%CODE%"=="225" goto virus
if "%CODE%"=="226" goto virus
if "%CODE%"=="1223" goto refused
if "%CODE%"=="5" goto denied
goto report

:policy
echo  Una regola dell'azienda consente solo i programmi approvati.
echo  Serve l'autorizzazione dell'IT: manda loro il file Diagnosi.txt.
echo  A company rule allows approved programs only. Send Diagnosi.txt to IT.
goto report

:control
echo  Il controllo delle app di Windows blocca i programmi senza firma digitale.
echo  Sul PC aziendale decide l'IT: manda loro il file Diagnosi.txt.
echo  Windows application control blocks unsigned programs.
echo  On a company PC this is IT's decision: send them Diagnosi.txt.
goto report

:virus
echo  L'antivirus ha fermato il file. Non disattivarlo: manda Diagnosi.txt a chi ti segue.
echo  The antivirus stopped the file. Leave it on and send Diagnosi.txt for support.
goto report

:refused
echo  L'avvio e' stato annullato nell'avviso di Windows.
echo  The start was cancelled in the Windows prompt.
goto report

:denied
echo  Accesso negato: puo' essere una regola dell'azienda, l'antivirus o un permesso della cartella.
echo  Access denied: a company rule, the antivirus or a folder permission.
goto report

rem Technical facts only: no user name, folder or personal file.
:report
break > "%REPORT%" 2>nul || set "REPORT=%TEMP%\LucyAI-Diagnosi.txt"
> "%REPORT%" 2>&1 call :facts
echo.
echo  Dettagli tecnici / Technical details:
echo  "%REPORT%"
:end
echo.
pause
exit /b 1

:facts
echo LucyAI - diagnosi di avvio / startup report
echo Data / Date: %DATE% %TIME%
echo Codice / Code: %CODE%
if not "%CODE%"=="missing" if not "%CODE%"=="closed" "%SystemRoot%\System32\net.exe" helpmsg %CODE%
ver
echo.
echo [File] bin\LucyAI.exe, senza firma digitale / not digitally signed
"%SystemRoot%\System32\certutil.exe" -hashfile "%EXE%" SHA256 | "%SystemRoot%\System32\findstr.exe" /v ":"
echo.
echo [Provenienza / Mark of the Web] ZoneId 3 = Internet
"%SystemRoot%\System32\findstr.exe" /b "ZoneId" < "%EXE%:Zone.Identifier"
echo.
echo [Controllo intelligente delle app / Smart App Control] 0 = off, 1 = on, 2 = evaluation
"%SystemRoot%\System32\reg.exe" query "HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy" /v VerifiedAndReputablePolicyState
echo.
echo [SmartScreen, regola aziendale / company policy]
"%SystemRoot%\System32\reg.exe" query "HKLM\SOFTWARE\Policies\Microsoft\Windows\System" /v EnableSmartScreen
"%SystemRoot%\System32\reg.exe" query "HKLM\SOFTWARE\Policies\Microsoft\Windows\System" /v ShellSmartScreenLevel
echo.
echo [AppLocker]
"%SystemRoot%\System32\sc.exe" query AppIDSvc
"%SystemRoot%\System32\reg.exe" query "HKLM\SOFTWARE\Policies\Microsoft\Windows\SrpV2\Exe" /v EnforcementMode
echo.
echo [.NET Framework] serve almeno / at least 0x80eb1 (528040, 4.8)
"%SystemRoot%\System32\reg.exe" query "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" /v Release
echo.
echo [Errore all'avvio / Startup error]
if exist "%LOCALAPPDATA%\LucyAI\startup.log" type "%LOCALAPPDATA%\LucyAI\startup.log"
exit /b 0
