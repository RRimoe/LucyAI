<#
.SYNOPSIS
    LucyAI installer / Installazione di LucyAI.

.DESCRIPTION
    Everything stays inside the Lucy folder:
      bin\LucyAI.exe   desktop app (prebuilt in the release ZIP, or compiled with build.cmd)
      tools\dotnet\    only for source copies: private .NET SDK used to compile
      tools\uv.exe     uv, pinned and verified with SHA-256
      .python\         private Python 3.12 managed by uv
      .voice\          virtual environment used by Lucy (.voice\Scripts\python.exe)
      .uv-cache\       package cache
      models\          speech models
      tools\llama\     optional: llama.cpp server (-Llm, "Installa.cmd modello")
      models\llm\      optional: local language model (GGUF) and models\llm.json
      models\ocr-ready optional: OCR fallback installed (-Ocr, "Installa.cmd ocr")
    PATH, the registry and any system Python are never modified.
    Uninstall: close Lucy, delete the folder and the two LucyAI shortcuts.

    Windows PowerShell 5.1 compatible. Keep this file ASCII-only.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -Test
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -Llm [-LlmProfile standard]
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -Ocr
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\install.ps1 -Vision
#>
[CmdletBinding()]
param(
    # Desktop only: no speech models.
    [switch]$SkipVoice,
    # Speech only ("Installa.cmd voce", tray menu).
    [switch]$VoiceOnly,
    [switch]$Decision,
    # Non-interactive check: no shortcuts, no launch, stop at the first error.
    [switch]$Test,
    [switch]$NoShortcuts,
    [switch]$NoLaunch,
    # Advanced: skip uv and use an existing .voice or a Python 3.12/3.11/3.13 from the py launcher.
    [switch]$SystemPython,
    # Resume in the existing private 3.12 environment without running uv or replacing .voice.
    [switch]$PrivatePip,
    # Optional local language model only ("Installa.cmd modello"): llama.cpp + one Qwen GGUF, 1.3 to 6 GB.
    [switch]$Llm,
    # With -Llm: force a profile instead of choosing from the PC's memory.
    [ValidateSet('lite', 'standard', 'performance')]
    [string]$LlmProfile,
    # Optional OCR fallback only ("Installa.cmd ocr"): RapidOCR with its bundled models, about 85 MB.
    # Lucy reads screen text with the OCR built into Windows first; this is for PCs without it.
    [switch]$Ocr,
    # Optional vision ("Installa.cmd visione"): like -Llm, plus the model's vision projector (mmproj).
    [switch]$Vision
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
# The Invoke-WebRequest progress bar makes downloads very slow in Windows PowerShell 5.1.
$ProgressPreference = 'SilentlyContinue'

# uv release and the SHA-256 of its Windows x64 ZIP, from the published .sha256 file.
$UvVersion = '0.11.32'
$UvAsset = 'uv-x86_64-pc-windows-msvc.zip'
$UvSha256 = 'acfde570451cfdb8689fa159a138ee805ba4e241c466432750302c86254b0984'
$PythonVersion = '3.12'
# Fallback interpreters (py launcher) when uv cannot be downloaded, in order of preference.
$FallbackVersions = @('3.12', '3.11', '3.13')
$NeededBytes = 3GB

$Root = Split-Path -Parent $PSScriptRoot
$VoiceDir = Join-Path $Root '.voice'
$VenvPython = Join-Path $VoiceDir 'Scripts\python.exe'
$PrivatePython = Join-Path $Root '.python'
$Exe = Join-Path $Root 'bin\LucyAI.exe'
$LlamaDir = Join-Path $Root 'tools\llama'
$OcrReady = Join-Path $Root 'models\ocr-ready'
# Only to compile from sources: release ZIPs ship a prebuilt bin\LucyAI.exe.
$DotnetDir = Join-Path $Root 'tools\dotnet'
$DotnetChannel = '10.0'
$BuildFiles = @('build.cmd', 'LucyAI.csproj', 'Directory.Build.props', 'mcp\LucyMcp.csproj', 'mcp\Bridge.cs', 'mcp\Tools.cs', 'mcp\AssemblyInfo.cs')
if ($Vision) { $Llm = [switch]$true }

$script:StepIndex = 0
$script:StepCount = 5
if ($VoiceOnly -or $Llm -or $Ocr -or $Decision) { $script:StepCount = 2 }

function Write-Step([string]$En, [string]$It) {
    $script:StepIndex++
    Write-Host ''
    Write-Host ('[{0}/{1}] {2}' -f $script:StepIndex, $script:StepCount, $En) -ForegroundColor Cyan
    Write-Host ('      {0}' -f $It) -ForegroundColor Cyan
}

function Write-Info([string]$En, [string]$It) {
    Write-Host ('  ' + $En)
    if ($It) { Write-Host ('  ' + $It) -ForegroundColor DarkGray }
}

function Write-Warn([string]$En, [string]$It) {
    Write-Host ('  ' + $En) -ForegroundColor Yellow
    if ($It) { Write-Host ('  ' + $It) -ForegroundColor Yellow }
}

function New-Failure([string]$En, [string]$It) {
    return New-Object System.Exception ($En + [Environment]::NewLine + $It)
}

# Runs a native program, shows its output and returns the exit code.
# stderr is not redirected: in Windows PowerShell 5.1 that would turn progress lines into errors.
function Invoke-Tool([string]$FilePath, [string[]]$Arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $FilePath @Arguments | Out-Host
        return $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

# Runs a native program quietly and returns its trimmed stdout, or $null on failure.
function Get-ToolOutput([string]$FilePath, [string[]]$Arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        # Empty stdin: a program that asks a question (for example to install a Python) gets "no".
        $text = $null | & $FilePath @Arguments 2>$null | Out-String
        if ($LASTEXITCODE -ne 0) { return $null }
        return $text.Trim()
    }
    catch {
        return $null
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

function Assert-Tool([string]$FilePath, [string[]]$Arguments, [string]$En, [string]$It) {
    $code = Invoke-Tool $FilePath $Arguments
    if ($code -ne 0) { throw (New-Failure "$En (exit code $code)" "$It (codice $code)") }
}

function Initialize-Network {
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    }
    catch { }
    # Use the Windows proxy settings, with the signed-in user's credentials.
    # uv and Python read HTTPS_PROXY, so pass the system proxy on unless one is already set.
    try {
        $proxy = [Net.WebRequest]::GetSystemWebProxy()
        $proxy.Credentials = [Net.CredentialCache]::DefaultCredentials
        [Net.WebRequest]::DefaultWebProxy = $proxy
        $target = New-Object Uri 'https://github.com/'
        if (-not $proxy.IsBypassed($target)) {
            $address = $proxy.GetProxy($target)
            if ($address -and $address.AbsoluteUri -ne $target.AbsoluteUri) {
                $value = $address.AbsoluteUri.TrimEnd('/')
                if (-not $env:HTTPS_PROXY) { $env:HTTPS_PROXY = $value }
                if (-not $env:HTTP_PROXY) { $env:HTTP_PROXY = $value }
                Write-Info "Using the system proxy $value" "Uso il proxy di sistema $value"
            }
        }
    }
    catch { }
}

function Save-Url([string]$Url, [string]$Path) {
    for ($attempt = 1; ; $attempt++) {
        try {
            Invoke-WebRequest -Uri $Url -OutFile $Path -UseBasicParsing -UserAgent 'LucyAI-installer' -TimeoutSec 300
            return
        }
        catch {
            if ($attempt -ge 3) { throw }
            Write-Warn "Download failed, retrying: $($_.Exception.Message)" 'Download non riuscito, riprovo.'
            Start-Sleep -Seconds (3 * $attempt)
        }
    }
}

function Test-UnderFolder([string]$Path, [string]$Folder) {
    if (-not $Path -or -not $Folder) { return $false }
    $prefix = $Folder.TrimEnd('\') + '\'
    return $Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
}

# Closes this copy of Lucy (and its speech worker) so files can be replaced.
function Stop-Lucy([switch]$WorkerOnly) {
    $found = $false
    foreach ($process in @(Get-Process -ErrorAction SilentlyContinue)) {
        $path = $null
        try { $path = $process.Path } catch { }
        if (-not $path) { continue }
        $app = (-not $WorkerOnly) -and (Test-UnderFolder $path (Join-Path $Root 'bin'))
        if ($app -or (Test-UnderFolder $path $VoiceDir) -or (Test-UnderFolder $path $LlamaDir)) {
            if (-not $found) { Write-Info 'Closing Lucy from this folder...' 'Chiudo Lucy di questa cartella...' }
            $found = $true
            try { Stop-Process -Id $process.Id -Force -ErrorAction Stop } catch { }
        }
    }
    if ($found) { Start-Sleep -Seconds 1 }
}

function Test-System {
    if ($env:OS -ne 'Windows_NT') {
        throw (New-Failure 'LucyAI runs on Windows 10 or 11.' 'LucyAI funziona su Windows 10 o 11.')
    }
    if ([Environment]::OSVersion.Version.Major -lt 10) {
        throw (New-Failure 'Windows 10 or 11 is required.' 'Serve Windows 10 o 11.')
    }
    if (-not [Environment]::Is64BitOperatingSystem) {
        throw (New-Failure '64-bit Windows is required.' 'Serve Windows a 64 bit.')
    }
    $release = 0
    $key = 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'
    try { $release = [int](Get-ItemProperty -Path $key -Name Release -ErrorAction Stop).Release } catch { }
    if ($release -lt 528040) {
        throw (New-Failure '.NET Framework 4.8 is required: https://dotnet.microsoft.com/download/dotnet-framework/net48' `
                'Serve .NET Framework 4.8: https://dotnet.microsoft.com/download/dotnet-framework/net48')
    }
    $temp = [IO.Path]::GetTempPath()
    if (Test-UnderFolder $Root $temp) {
        throw (New-Failure 'Lucy is running from a temporary folder. Right-click the ZIP, choose "Extract All", then open Installa.cmd from the extracted folder.' `
                'Lucy si trova in una cartella temporanea. Fai clic destro sullo ZIP, scegli "Estrai tutto" e apri Installa.cmd dalla cartella estratta.')
    }
    $probe = Join-Path $Root ('.write-test-' + [Guid]::NewGuid().ToString('N'))
    try {
        [IO.File]::WriteAllText($probe, 'ok')
        Remove-Item -LiteralPath $probe -Force
    }
    catch {
        throw (New-Failure "This folder is not writable: $Root. Move Lucy to Documents or Desktop." `
                "Questa cartella non e' scrivibile: $Root. Sposta Lucy in Documenti o sul Desktop.")
    }
    Write-Info "Windows $([Environment]::OSVersion.Version), .NET Framework 4.8: OK" ''
    Write-Info "Folder / Cartella: $Root" ''
    if ($SkipVoice -or (Test-Path -LiteralPath (Join-Path $Root 'models\ready'))) { return }
    try {
        $free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($Root))).AvailableFreeSpace
        $gb = [Math]::Round($free / 1GB, 1)
        if ($free -lt $NeededBytes) {
            throw (New-Failure "Not enough disk space: $gb GB free, about 3 GB needed." `
                    "Spazio su disco insufficiente: $gb GB liberi, ne servono circa 3.")
        }
        Write-Info "Free disk space / Spazio libero: $gb GB" ''
    }
    catch [System.ArgumentException] { }
}

# Fingerprint of the desktop sources and build files. bin\LucyAI.stamp records the
# fingerprint of the sources bin\LucyAI.exe was built from (release ZIPs include it),
# so the app is compiled only when it is missing or the sources changed.
function Get-SourceStamp {
    $files = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -File | Sort-Object Name)
    foreach ($name in $BuildFiles) { $files += Get-Item -LiteralPath (Join-Path $Root $name) }
    $lines = foreach ($file in $files) {
        $file.Name + ' ' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($lines -join "`n")))
        return ([BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

# True when this dotnet can build: an SDK of version 8 or later is installed.
function Test-DotnetSdk([string]$FilePath) {
    $sdks = Get-ToolOutput $FilePath @('--list-sdks')
    if (-not $sdks) { return $false }
    foreach ($line in ($sdks -split "`r?`n")) {
        if ($line -match '^(\d+)\.' -and [int]$Matches[1] -ge 8) { return $true }
    }
    return $false
}

# Only for source copies without a prebuilt bin\LucyAI.exe (Git clone or source ZIP).
# Uses an installed .NET SDK, else downloads a private one into tools\dotnet with Microsoft's
# signed dotnet-install.ps1. Like the private Python, it changes nothing outside the folder.
function Get-Dotnet {
    $private = Join-Path $DotnetDir 'dotnet.exe'
    if ((Test-Path -LiteralPath $private) -and (Test-DotnetSdk $private)) { return $private }
    $system = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($system -and (Test-DotnetSdk $system.Source)) { return $system.Source }

    Write-Info "This copy has no prebuilt LucyAI.exe, so Lucy downloads the .NET SDK $DotnetChannel (about 250 MB, into tools\dotnet) to compile it. The release ZIP does not need this." `
        "Questa copia non contiene LucyAI.exe gia' compilato: Lucy scarica .NET SDK $DotnetChannel (circa 250 MB, in tools\dotnet) per compilarlo. Con lo ZIP della Release non serve."
    New-Item -ItemType Directory -Path $DotnetDir -Force | Out-Null
    $installer = Join-Path $DotnetDir 'dotnet-install.ps1'
    Save-Url 'https://dot.net/v1/dotnet-install.ps1' $installer
    $signature = Get-AuthenticodeSignature -LiteralPath $installer
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        Remove-Item -LiteralPath $installer -Force -ErrorAction SilentlyContinue
        throw (New-Failure 'dotnet-install.ps1 is not signed by Microsoft. Download the release ZIP instead.' `
                'dotnet-install.ps1 non e'' firmato da Microsoft. Scarica invece lo ZIP della Release.')
    }
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    Assert-Tool $powershell @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $installer, '-Channel', $DotnetChannel,
        '-InstallDir', $DotnetDir, '-NoPath') 'Could not download the .NET SDK.' 'Impossibile scaricare .NET SDK.'
    if (-not (Test-DotnetSdk $private)) {
        throw (New-Failure 'The .NET SDK was not installed.' '.NET SDK non e'' stato installato.')
    }
    return $private
}

function Install-Desktop {
    $stampFile = Join-Path $Root 'bin\LucyAI.stamp'
    $stamp = Get-SourceStamp
    if ((Test-Path -LiteralPath $Exe) -and (Test-Path -LiteralPath (Join-Path $Root 'bin\LucyMcp.exe')) -and (Test-Path -LiteralPath $stampFile)) {
        if ((Get-Content -LiteralPath $stampFile -Raw).Trim() -eq $stamp) {
            Write-Info 'bin\LucyAI.exe is up to date.' "bin\LucyAI.exe e' aggiornato."
            return
        }
    }
    $dotnet = Get-Dotnet
    # Process-only: keep the SDK's caches and NuGet packages inside the Lucy folder.
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_HOME = Join-Path $DotnetDir 'home'
    $env:NUGET_PACKAGES = Join-Path $DotnetDir 'packages'
    $env:LUCYAI_DOTNET = $dotnet
    Write-Info 'Compiling Lucy (build.cmd)...' 'Compilo Lucy (build.cmd)...'
    Assert-Tool (Join-Path $Root 'build.cmd') @() 'Compilation failed. See the messages above.' 'Compilazione non riuscita. Leggi i messaggi qui sopra.'
    if (-not (Test-Path -LiteralPath $Exe)) {
        throw (New-Failure 'bin\LucyAI.exe was not created.' 'bin\LucyAI.exe non e'' stato creato.')
    }
    [IO.File]::WriteAllText($stampFile, $stamp)
}

function Set-UvEnvironment {
    # Process-only settings: nothing is written to the user or system environment.
    $env:UV_PYTHON_INSTALL_DIR = $PrivatePython
    $env:UV_PYTHON_BIN_DIR = Join-Path $PrivatePython 'bin'
    $env:UV_CACHE_DIR = Join-Path $Root '.uv-cache'
    $env:UV_TOOL_DIR = Join-Path $Root '.uv-cache\tools'
    $env:UV_PYTHON_PREFERENCE = 'only-managed'
    $env:UV_PYTHON_INSTALL_BIN = '0'
    $env:UV_PYTHON_INSTALL_REGISTRY = '0'
    $env:UV_NO_CONFIG = '1'
    $env:UV_SYSTEM_CERTS = '1'
    $env:UV_HTTP_TIMEOUT = '300'
    # Python builds from GitHub, like every other download, unless a mirror is configured.
    if (-not $env:UV_PYTHON_INSTALL_MIRROR) {
        $env:UV_PYTHON_INSTALL_MIRROR = 'https://github.com/astral-sh/python-build-standalone/releases/download'
    }
    $env:VIRTUAL_ENV = $null
}

function Install-Uv {
    $tools = Join-Path $Root 'tools'
    $uv = Join-Path $tools 'uv.exe'
    if (Test-Path -LiteralPath $uv) {
        $current = Get-ToolOutput $uv @('--version')
        if ($current -and $current -match ('^uv ' + [regex]::Escape($UvVersion) + '(\s|$)')) {
            Write-Info "$current already present." "$current gia' presente."
            return $uv
        }
    }
    Write-Info "Downloading uv $UvVersion from GitHub..." "Scarico uv $UvVersion da GitHub..."
    New-Item -ItemType Directory -Path $tools -Force | Out-Null
    $work = Join-Path $tools ('download-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work -Force | Out-Null
    try {
        $url = "https://github.com/astral-sh/uv/releases/download/$UvVersion/$UvAsset"
        $zip = Join-Path $work $UvAsset
        Save-Url $url $zip
        Save-Url ($url + '.sha256') ($zip + '.sha256')
        $published = ((Get-Content -LiteralPath ($zip + '.sha256') -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
        $actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne $published -or $actual -ne $UvSha256) {
            throw (New-Failure "uv checksum mismatch ($actual)." "Checksum di uv errato ($actual).")
        }
        $unpacked = Join-Path $work 'x'
        Expand-Archive -LiteralPath $zip -DestinationPath $unpacked -Force
        $found = Get-ChildItem -LiteralPath $unpacked -Recurse -Filter 'uv.exe' | Select-Object -First 1
        if (-not $found) { throw (New-Failure 'uv.exe missing from the archive.' 'uv.exe assente dall''archivio.') }
        Copy-Item -LiteralPath $found.FullName -Destination $uv -Force
    }
    finally {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Info "uv $UvVersion verified (SHA-256)." "uv $UvVersion verificato (SHA-256)."
    return $uv
}

# Returns @{ Version = [version]; Is64 = bool; Base = string } for an interpreter, or $null.
function Get-PythonInfo([string]$FilePath, [string[]]$Prefix) {
    $code = 'import sys; print(sys.version_info[0], sys.version_info[1], int(sys.maxsize > 2**32), sys.base_prefix)'
    $text = Get-ToolOutput $FilePath ($Prefix + @('-I', '-c', $code))
    if (-not $text) { return $null }
    $parts = $text.Split([char[]]' ', 4)
    if ($parts.Count -lt 4) { return $null }
    return @{ Version = [version]('{0}.{1}' -f $parts[0], $parts[1]); Is64 = ($parts[2] -eq '1'); Base = $parts[3] }
}

function Test-Supported($Info) {
    return $Info -and $Info.Is64 -and $Info.Version -ge [version]'3.10' -and $Info.Version -lt [version]'3.14'
}

function Remove-Venv {
    if (-not (Test-Path -LiteralPath $VoiceDir)) { return }
    $item = Get-Item -LiteralPath $VoiceDir -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw (New-Failure '.voice is a link. Remove it by hand, then run the installer again.' `
                '.voice e'' un collegamento. Rimuovilo a mano e riavvia l''installazione.')
    }
    Stop-Lucy -WorkerOnly
    Write-Info 'Replacing the old .voice environment...' "Sostituisco il vecchio ambiente .voice..."
    Remove-Item -LiteralPath $VoiceDir -Recurse -Force
}

# Returns $false when uv or its Python cannot be obtained (then the caller falls back);
# later errors are thrown, since a fallback would not fix them.
function Install-VoiceWithUv {
    try {
        $uv = @(Install-Uv)[-1]
        Set-UvEnvironment
        Write-Info "Private Python $PythonVersion (in .python, system Python untouched)..." `
            "Python $PythonVersion privato (in .python, il Python di sistema non viene toccato)..."
        Assert-Tool $uv @('python', 'install', $PythonVersion, '--no-bin', '--no-registry') `
            "uv could not install Python $PythonVersion." "uv non e' riuscito a installare Python $PythonVersion."
    }
    catch {
        Write-Warn $_.Exception.Message ''
        return $false
    }
    $info = Get-PythonInfo $VenvPython @()
    if (-not $info -and (Test-Path -LiteralPath $VenvPython)) {
        throw (New-Failure 'Cannot run the existing .voice interpreter. The environment was preserved.' `
            'Non riesco ad avviare Python in .voice. Ho conservato l''ambiente esistente.')
    }
    if (-not ((Test-Supported $info) -and (Test-UnderFolder $info.Base $PrivatePython))) {
        Remove-Venv
        Assert-Tool $uv @('venv', $VoiceDir, '--python', $PythonVersion, '--python-preference', 'only-managed') `
            'Could not create .voice.' 'Impossibile creare .voice.'
    }
    else {
        Write-Info "Reusing .voice (Python $($info.Version))." "Riuso .voice (Python $($info.Version))."
    }
    Write-Info 'Installing the speech libraries (verified hashes)...' 'Installo le librerie vocali (hash verificati)...'
    Assert-Tool $uv @('pip', 'sync', '--python', $VenvPython, '--require-hashes', (Get-VoiceLock)) `
        'Could not install the speech libraries.' 'Impossibile installare le librerie vocali.'
    return $true
}

# The OCR lock is the speech lock plus RapidOCR, so a later normal install (pip sync) keeps the OCR.
function Test-OcrWanted {
    return [bool]($Ocr -or (Test-Path -LiteralPath $OcrReady))
}

function Get-VoiceLock {
    if (Test-OcrWanted) { return (Join-Path $Root 'voice\requirements-ocr-windows.lock') }
    return (Join-Path $Root 'voice\requirements-windows.lock')
}

function Find-FallbackPython {
    if (-not (Get-Command py -CommandType Application -ErrorAction SilentlyContinue)) { return $null }
    foreach ($version in $FallbackVersions) {
        $info = Get-PythonInfo 'py' @("-$version")
        if (Test-Supported $info) { return $version }
    }
    return $null
}

# Only an explicitly selected recovery may bootstrap pip in an existing private venv.
# Check the running interpreter itself, including its prefix, before writing packages.
function Initialize-PrivatePip {
    if (-not (Test-Path -LiteralPath $VenvPython -PathType Leaf)) {
        throw (New-Failure 'Private Python missing. Run the normal installer first.' `
            'Python privato assente. Esegui prima l''installazione normale.')
    }
    $code = @'
import pathlib, sys
voice, base = (pathlib.Path(p).resolve() for p in sys.argv[1:])
ok = (sys.version_info[:2] == (3, 12) and sys.maxsize > 2**32
      and pathlib.Path(sys.prefix).resolve() == voice
      and pathlib.Path(sys.base_prefix).resolve().is_relative_to(base)
      and sys.prefix != sys.base_prefix)
sys.exit(0 if ok else 1)
'@
    foreach ($folder in @($VoiceDir, $PrivatePython)) {
        if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw (New-Failure 'Cannot resume in linked folders.' 'Non posso riprendere in cartelle collegate.')
        }
    }
    Assert-Tool $VenvPython @('-I', '-c', $code, $VoiceDir, $PrivatePython) `
        'Expected this folder''s private Python 3.12 x64 venv. No packages changed.' `
        'Serve Python privato 3.12 x64 in .voice di questa cartella. Nessun pacchetto modificato.'
    if (-not (Get-ToolOutput $VenvPython @('-I', '-m', 'pip', '--version'))) {
        Assert-Tool $VenvPython @('-I', '-m', 'ensurepip') `
            'Could not initialize pip in .voice.' 'Impossibile inizializzare pip in .voice.'
    }
}

function Install-LockedPackages([string]$Lock, [string]$Target = '') {
    $arguments = @('-I', '-m', 'pip', 'install', '--disable-pip-version-check',
        '--only-binary=:all:', '--require-hashes', '-r', $Lock)
    if ($Target) { $arguments += @('--no-deps', '--upgrade', '--target', $Target) }
    Assert-Tool $VenvPython $arguments 'Verified package installation failed.' 'Installazione pacchetti verificati non riuscita.'
}

function Install-VoiceWithSystemPython {
    $info = Get-PythonInfo $VenvPython @()
    if ((Test-Supported $info) -and -not (Test-UnderFolder $info.Base $PrivatePython)) {
        Write-Info "Reusing .voice (Python $($info.Version) from $($info.Base))." "Riuso .voice (Python $($info.Version) da $($info.Base))."
        $version = '{0}.{1}' -f $info.Version.Major, $info.Version.Minor
    }
    else {
        $version = Find-FallbackPython
        if (-not $version) {
            throw (New-Failure 'No compatible Python found either. Check the internet connection (GitHub must be reachable) and run the installer again.' `
                    'Nessun Python compatibile trovato. Controlla la connessione (GitHub deve essere raggiungibile) e riavvia l''installazione.')
        }
        Write-Warn "Using the Python $version already installed on this PC (py -$version). It is not modified: packages go into .voice." `
            "Uso il Python $version gia' installato su questo PC (py -$version). Non viene modificato: i pacchetti vanno in .voice."
        Remove-Venv
        Assert-Tool 'py' @("-$version", '-m', 'venv', $VoiceDir) 'Could not create .voice.' 'Impossibile creare .voice.'
    }
    $pip = @('-I', '-m', 'pip', 'install', '--disable-pip-version-check', '--only-binary=:all:')
    if ($version -eq $PythonVersion) {
        $pip += @('--require-hashes', '-r', (Get-VoiceLock))
    }
    elseif (Test-OcrWanted) {
        $pip += @('-r', (Join-Path $Root 'voice\requirements-ocr.txt'))
    }
    else {
        $pip += @('-r', (Join-Path $Root 'voice\requirements.txt'))
    }
    Assert-Tool $VenvPython $pip 'Could not install the speech libraries.' 'Impossibile installare le librerie vocali.'
}

function Install-Voice {
    Write-Info 'English and Italian offline speech: about 1 GB to download, about 3 GB on disk.' `
        'Voce offline italiana e inglese: circa 1 GB da scaricare, circa 3 GB su disco.'
    if ($PrivatePip) {
        Install-LockedPackages (Get-VoiceLock)
    }
    elseif ($SystemPython) {
        Install-VoiceWithSystemPython
    }
    elseif (-not @(Install-VoiceWithUv)[-1]) {
        Write-Warn 'Could not download uv or its private Python. Trying a Python 3.12, 3.11 or 3.13 already installed on this PC...' `
            "Impossibile scaricare uv o il suo Python privato. Provo un Python 3.12, 3.11 o 3.13 gia' installato su questo PC..."
        Install-VoiceWithSystemPython
    }
    Write-Info 'Downloading the speech models (resumes if interrupted)...' 'Scarico i modelli vocali (riprende se interrotto)...'
    Assert-Tool $VenvPython @('-I', (Join-Path $Root 'voice\install.py')) `
        'Model download failed. Run the installer again to resume.' 'Download dei modelli non riuscito. Riavvia l''installazione per riprendere.'
    Write-Info 'Self-test of the two voices...' 'Test delle due voci...'
    Assert-Tool $VenvPython @('-I', (Join-Path $Root 'voice\worker.py'), '--check') `
        'Speech self-test failed.' 'Test della voce non riuscito.'
    Write-Info 'Offline speech ready.' 'Voce offline pronta.'
}

# Total memory and the largest dedicated graphics memory, in GB. Win32_VideoController.AdapterRAM
# stops at 4 GB, so the driver's 64-bit qwMemorySize in the registry is preferred when present.
function Get-Hardware {
    $ram = 0
    try { $ram = [double](Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop).TotalPhysicalMemory / 1GB } catch { }
    $vram = 0
    $gpu = $false
    try {
        foreach ($card in @(Get-CimInstance -ClassName Win32_VideoController -ErrorAction Stop)) {
            $name = [string]$card.Name
            if ($name -match 'Basic Display|Remote|Hyper-V|Virtual|Parsec|Citrix') { continue }
            $gpu = $true
            if ($card.AdapterRAM) { $vram = [Math]::Max($vram, [double]$card.AdapterRAM / 1GB) }
        }
    }
    catch { }
    $class = 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}'
    foreach ($key in @(Get-ChildItem -LiteralPath $class -ErrorAction SilentlyContinue)) {
        try {
            $size = (Get-ItemProperty -LiteralPath $key.PSPath -Name 'HardwareInformation.qwMemorySize' -ErrorAction Stop).'HardwareInformation.qwMemorySize'
            if ($size) { $vram = [Math]::Max($vram, [double]$size / 1GB) }
        }
        catch { }
    }
    if (-not $gpu) { $vram = 0 }
    return @{ RamGb = [Math]::Round($ram, 1); VramGb = [Math]::Round($vram, 1); Gpu = $gpu }
}

function Install-LocalModel {
    if (-not (Test-Path -LiteralPath (Join-Path $Root 'models\ready'))) {
        Write-Info 'The local model works together with the offline speech: installing the speech first.' `
            'Il modello locale lavora insieme alla voce offline: installo prima la voce.'
        Install-Voice
    }
    $hw = Get-Hardware
    $arguments = @('-I', (Join-Path $Root 'voice\llm_setup.py'),
        '--ram-gb', $hw.RamGb.ToString([Globalization.CultureInfo]::InvariantCulture),
        '--vram-gb', $hw.VramGb.ToString([Globalization.CultureInfo]::InvariantCulture))
    if ($hw.Gpu) { $arguments += '--gpu' }
    if ($LlmProfile) { $arguments += @('--profile', $LlmProfile) }
    if ($Test) { $arguments += '--yes' }
    if ($Vision) { $arguments += '--vision' }
    Stop-Lucy -WorkerOnly
    $code = Invoke-Tool $VenvPython $arguments
    if ($code -eq 3 -or $code -eq 4) { return $code }
    if ($code -ne 0) {
        throw (New-Failure "Local model setup failed (exit code $code). Run "Install.cmd model" again to resume." `
                "Installazione del modello locale non riuscita (codice $code). Riavvia "Installa.cmd modello" per riprendere.")
    }
    Write-Info 'Local model ready. Lucy starts it only when a request needs it.' `
        "Modello locale pronto. Lucy lo avvia solo quando una richiesta ne ha bisogno."
    return 0
}

# Optional OCR fallback: the speech environment plus RapidOCR (hash-locked, models inside the wheel,
# nothing downloaded when Lucy runs), then a self-test that writes models\ocr-ready.
function Install-Ocr {
    Write-Info 'OCR fallback: about 85 MB to download. Lucy uses the OCR built into Windows first.' `
        "OCR di riserva: circa 85 MB da scaricare. Lucy usa prima l'OCR integrato in Windows."
    Stop-Lucy -WorkerOnly
    if (-not (Test-Path -LiteralPath (Join-Path $Root 'models\ready'))) {
        Write-Info 'OCR works together with the offline speech: installing the speech first.' `
            "L'OCR lavora insieme alla voce offline: installo prima la voce."
        Install-Voice
    }
    elseif ($PrivatePip) {
        Install-LockedPackages (Get-VoiceLock)
    }
    elseif ($SystemPython) {
        Install-VoiceWithSystemPython
    }
    elseif (-not @(Install-VoiceWithUv)[-1]) {
        Install-VoiceWithSystemPython
    }
    Write-Info 'OCR self-test...' 'Test dell''OCR...'
    Assert-Tool $VenvPython @('-I', (Join-Path $Root 'voice\ocr.py'), '--check') `
        'OCR self-test failed.' 'Test dell''OCR non riuscito.'
    Write-Info 'OCR ready.' 'OCR pronto.'
}

function New-Shortcuts {
    $shell = New-Object -ComObject WScript.Shell
    foreach ($folder in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {
        if (-not $folder -or -not (Test-Path -LiteralPath $folder)) { continue }
        $path = Join-Path $folder 'LucyAI.lnk'
        $link = $shell.CreateShortcut($path)
        $link.TargetPath = $Exe
        $link.WorkingDirectory = $Root
        $link.IconLocation = $Exe + ',0'
        $link.Description = 'LucyAI'
        $link.Save()
        Write-Info "Shortcut / Collegamento: $path" ''
    }
}

function Invoke-Install {
    Set-Location -LiteralPath $Root
    Write-Host 'LucyAI setup / Installazione di LucyAI' -ForegroundColor Green
    Write-Host 'Nothing outside this folder is changed except the Desktop and Start menu shortcuts.' -ForegroundColor DarkGray
    Write-Host 'Fuori da questa cartella vengono creati solo i collegamenti su Desktop e menu Start.' -ForegroundColor DarkGray

    Write-Step 'Checking Windows' 'Controllo Windows'
    Test-System
    Initialize-Network
    if ($PrivatePip) {
        Write-Info 'Resume with pip inside .voice.' 'Riprendo con pip dentro .voice.'
        Initialize-PrivatePip
    }

    if ($Decision) {
        Write-Step 'Local decision encoder' 'Motore decisionale locale'
        if (-not (Test-Path -LiteralPath $VenvPython) -or -not (Test-Path -LiteralPath (Join-Path $Root 'models\ready'))) {
            Install-Voice
        }
        # Keep the optional local tokenizer separate: voice/ocr sync must not remove it.
        $lock = Join-Path $Root 'voice\requirements-decision-windows.lock'
        $target = Join-Path $Root 'tools\decision'
        if ($PrivatePip -or $SystemPython) {
            Install-LockedPackages $lock $target
        }
        else {
            $uv = @(Install-Uv)[-1]
            Set-UvEnvironment
            Assert-Tool $uv @('pip', 'install', '--python', $VenvPython, '--target', $target,
                '--no-deps', '--require-hashes', '--only-binary', ':all:', '-r', $lock) `
                'Tokenizer installation failed.' 'Installazione del tokenizer non riuscita.'
        }
        Assert-Tool $VenvPython @('-I', (Join-Path $Root 'voice\decision.py'), '--install') `
            'Decision encoder setup failed.' 'Installazione del motore decisionale non riuscita.'
        Write-Info 'Ready. Choose Brain > Decision Engine > Rules + ONNX.' 'Pronto. Scegli Cervello > Decision Engine > Regole + ONNX.'
        return 0
    }

    if ($Llm) {
        Write-Step 'Optional local model' 'Modello locale facoltativo'
        Write-Info 'Lucy picks a model that fits this PC: about 1.3 to 6 GB to download. Nothing is sent online when it runs.' `
            "Lucy sceglie un modello adatto a questo PC: circa 1,3-6 GB da scaricare. Durante l'uso nulla va in rete."
        $code = @(Install-LocalModel)[-1]
        if ($code -eq 0) {
            Write-Host ''
            Write-Host 'Done. / Fatto.' -ForegroundColor Green
            return 0
        }
        return 0  # 3: PC too small, 4: cancelled by the user. Both already explained.
    }

    if ($Ocr) {
        Write-Step 'Optional OCR' 'OCR facoltativo'
        Install-Ocr
        Write-Host ''
        Write-Host 'Done. / Fatto.' -ForegroundColor Green
        return 0
    }

    if ($VoiceOnly) {
        Write-Step 'Offline speech' 'Voce offline'
        Write-Info 'Close Lucy before updating existing models.' 'Chiudi Lucy prima di aggiornare i modelli.'
        Install-Voice
        Write-Host ''
        Write-Host 'Ready. Start Lucy and press Ctrl+Alt+V.' -ForegroundColor Green
        Write-Host 'Voce pronta. Avvia Lucy e premi Ctrl+Alt+V.' -ForegroundColor Green
        return 0
    }

    Stop-Lucy
    Write-Step 'Desktop app' 'Applicazione desktop'
    Install-Desktop

    $result = 0
    Write-Step 'Offline speech' 'Voce offline'
    if ($SkipVoice) {
        Write-Info 'Skipped (-SkipVoice).' 'Saltata (-SkipVoice).'
    }
    else {
        try {
            Install-Voice
        }
        catch {
            if ($Test) { throw }
            $result = 2
            Write-Host ''
            Write-Host $_.Exception.Message -ForegroundColor Red
            Write-Warn 'Lucy still works without offline speech. Run Installa.cmd again later to resume.' `
                'Lucy funziona anche senza voce offline. Riavvia Installa.cmd piu'' tardi per riprendere.'
        }
    }

    Write-Step 'Shortcuts' 'Collegamenti'
    if ($Test -or $NoShortcuts) {
        Write-Info 'Skipped.' 'Saltati.'
    }
    else {
        try { New-Shortcuts }
        catch { Write-Warn "Could not create shortcuts: $($_.Exception.Message)" 'Impossibile creare i collegamenti.' }
    }

    Write-Step 'Starting Lucy' 'Avvio di Lucy'
    if ($Test -or $NoLaunch) {
        Write-Info 'Skipped.' 'Saltato.'
    }
    else {
        Start-Process -FilePath $Exe -WorkingDirectory $Root
        Write-Info 'Lucy is next to the clock. Point at a button and press Ctrl+Alt+L.' `
            "Lucy e' vicino all'orologio. Punta un pulsante e premi Ctrl+Alt+L."
    }
    Write-Host ''
    if ($result -eq 0) {
        Write-Host 'Done. / Fatto.' -ForegroundColor Green
    }
    return $result
}

if ($PrivatePip -and ($SystemPython -or $SkipVoice)) {
    Write-Host '-PrivatePip requires the existing private .voice environment.' -ForegroundColor Red
    exit 1
}
if ($VoiceOnly -and $SkipVoice) {
    Write-Host '-VoiceOnly and -SkipVoice cannot be used together.' -ForegroundColor Red
    exit 1
}
if ($Ocr -and ($VoiceOnly -or $SkipVoice -or $Llm)) {
    Write-Host '-Ocr cannot be combined with -VoiceOnly, -SkipVoice, -Llm or -Vision.' -ForegroundColor Red
    exit 1
}
if ($Llm -and ($VoiceOnly -or $SkipVoice)) {
    Write-Host '-Llm cannot be combined with -VoiceOnly or -SkipVoice.' -ForegroundColor Red
    exit 1
}
try {
    $code = @(Invoke-Install)[-1]
    exit $code
}
catch {
    Write-Host ''
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host 'Installation incomplete. Run it again to resume; see docs\INSTALL.md for help.' -ForegroundColor Red
    Write-Host 'Installazione incompleta. Riavviala per riprendere; aiuto in docs\INSTALL.md.' -ForegroundColor Red
    exit 1
}
