# LucyAI one-line install / Installazione di LucyAI con un comando:
#
#   powershell -c "irm https://raw.githubusercontent.com/RRimoe/LucyAI/main/scripts/bootstrap.ps1 | iex"
#
# Downloads the latest GitHub Release ZIP (or the main branch ZIP if there is no release yet)
# into %LOCALAPPDATA%\LucyAI and runs scripts\install.ps1 from there. Set LUCYAI_DIR to choose
# another folder. Existing models and the private Python are kept, so it also updates Lucy.
# Windows PowerShell 5.1 compatible. Keep this file ASCII-only and without a param block
# (it runs through Invoke-Expression).
& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    $repo = 'RRimoe/LucyAI'

    function Get-Remote([string]$Url, [string]$Path) {
        for ($attempt = 1; ; $attempt++) {
            try {
                Invoke-WebRequest -Uri $Url -OutFile $Path -UseBasicParsing -UserAgent 'LucyAI-installer' -TimeoutSec 300
                return
            }
            catch {
                if ($attempt -ge 3) { throw }
                Start-Sleep -Seconds (3 * $attempt)
            }
        }
    }

    try {
        if ($env:OS -ne 'Windows_NT') { throw 'LucyAI runs on Windows 10 or 11. / LucyAI funziona su Windows 10 o 11.' }
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        }
        catch { }
        try {
            $proxy = [Net.WebRequest]::GetSystemWebProxy()
            $proxy.Credentials = [Net.CredentialCache]::DefaultCredentials
            [Net.WebRequest]::DefaultWebProxy = $proxy
        }
        catch { }

        $target = $env:LUCYAI_DIR
        if (-not $target) { $target = Join-Path $env:LOCALAPPDATA 'LucyAI' }
        Write-Host "LucyAI -> $target" -ForegroundColor Green

        $url = $null
        $digest = $null
        try {
            $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -UseBasicParsing -UserAgent 'LucyAI-installer'
            foreach ($asset in @($release.assets)) {
                if ($asset.name -like 'LucyAI-*-windows.zip') {
                    $url = $asset.browser_download_url
                    if ($asset.PSObject.Properties['digest'] -and $asset.digest -like 'sha256:*') {
                        $digest = $asset.digest.Substring(7).ToLowerInvariant()
                    }
                    Write-Host "Release $($release.tag_name)"
                    break
                }
            }
        }
        catch { }
        if (-not $url) {
            $url = "https://github.com/$repo/archive/refs/heads/main.zip"
            Write-Host 'No release found: using the main branch (Lucy will be compiled on this PC).' -ForegroundColor Yellow
            Write-Host 'Nessuna release trovata: uso il ramo main (Lucy verra'' compilata su questo PC).' -ForegroundColor Yellow
        }

        $work = Join-Path ([IO.Path]::GetTempPath()) ('LucyAI-' + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $work -Force | Out-Null
        try {
            $zip = Join-Path $work 'LucyAI.zip'
            Write-Host 'Downloading / Scarico...'
            Get-Remote $url $zip
            if ($digest) {
                $actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
                if ($actual -ne $digest) { throw 'Checksum mismatch / Checksum errato. Try again / Riprova.' }
            }
            $unpacked = Join-Path $work 'x'
            Expand-Archive -LiteralPath $zip -DestinationPath $unpacked -Force
            # Release and branch ZIPs both contain a single top folder.
            $source = $unpacked
            $top = @(Get-ChildItem -LiteralPath $unpacked -Force)
            if ($top.Count -eq 1 -and $top[0].PSIsContainer) { $source = $top[0].FullName }
            if (-not (Test-Path -LiteralPath (Join-Path $source 'scripts\install.ps1'))) {
                throw 'The downloaded ZIP has no scripts\install.ps1. / Lo ZIP scaricato non contiene scripts\install.ps1.'
            }
            # Close this copy of Lucy so its files can be replaced.
            $prefix = $target.TrimEnd('\') + '\'
            foreach ($process in @(Get-Process -ErrorAction SilentlyContinue)) {
                $path = $null
                try { $path = $process.Path } catch { }
                if ($path -and $path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
                    try { Stop-Process -Id $process.Id -Force -ErrorAction Stop } catch { }
                }
            }
            New-Item -ItemType Directory -Path $target -Force | Out-Null
            # Overwrite the program files; models, .python, .voice and tools are not in the ZIP and stay.
            Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $target -Recurse -Force
        }
        finally {
            Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
        }

        $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        & $powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $target 'scripts\install.ps1')
        if ($LASTEXITCODE -ne 0) {
            Write-Host "Installer exit code / codice di uscita: $LASTEXITCODE. Folder / Cartella: $target" -ForegroundColor Yellow
        }
    }
    catch {
        Write-Host $_.Exception.Message -ForegroundColor Red
        Write-Host 'LucyAI was not installed. / LucyAI non e'' stata installata.' -ForegroundColor Red
    }
}
