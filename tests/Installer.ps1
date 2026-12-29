# Runs the real Installa.cmd on Windows: a healthy start, a missing file and a start blocked by a company-style rule.
# Changes a machine policy for a few seconds: meant for disposable build machines only.
param([switch] $AllowPolicyChange)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$folder = Join-Path ([IO.Path]::GetTempPath()) "Lucy (prova) & co $([guid]::NewGuid().ToString('N').Substring(0, 6))"
New-Item -ItemType Directory -Force (Join-Path $folder 'bin') | Out-Null
Copy-Item (Join-Path $root 'Installa.cmd') $folder
Copy-Item (Join-Path $root 'bin/LucyAI.exe') (Join-Path $folder 'bin')
$exe = Join-Path $folder 'bin/LucyAI.exe'
$report = Join-Path $folder 'Diagnosi.txt'

function Invoke-Installer {
    Remove-Item $report -ErrorAction SilentlyContinue
    $info = [Diagnostics.ProcessStartInfo]::new("$env:SystemRoot\System32\cmd.exe", "/d /s /c `"`"$folder\Installa.cmd`" < nul`"")
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $p = [Diagnostics.Process]::Start($info)
    $read = $p.StandardOutput.ReadToEndAsync()
    if (-not $p.WaitForExit(60000)) { $p.Kill($true); throw 'Installa.cmd did not finish' }
    $text = if ($read.Wait(5000)) { $read.Result } else { '' }
    Write-Host "--- exit $($p.ExitCode)`n$text"
    if (Test-Path $report) { Write-Host (Get-Content $report -Raw) }
    [pscustomobject]@{ Code = $p.ExitCode; Text = $text }
}
function Assert([bool] $ok, [string] $what) { if (-not $ok) { throw "FAILED: $what" }; Write-Host "ok   $what" }

try {
    # As downloaded: Windows marks files extracted from an Internet ZIP.
    Set-Content -LiteralPath $exe -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
    $r = Invoke-Installer
    $lucy = @(Get-Process LucyAI -ErrorAction SilentlyContinue)
    Write-Host "windows: $($lucy | ForEach-Object { $_.MainWindowTitle })"
    Assert ($r.Code -eq 0 -and $lucy.Count -eq 1) 'Lucy opens and stays open'
    $lucy | Stop-Process -Force
    Start-Sleep 2

    if ($AllowPolicyChange) {
        $key = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers'
        $rule = "$key\0\Paths\{7f1b4f5e-4c5e-4b57-9d0c-1c9a7f0f6b11}"
        New-Item -Force $rule | Out-Null
        Set-ItemProperty $key DefaultLevel 0x40000 -Type DWord
        Set-ItemProperty $key TransparentEnabled 1 -Type DWord
        Set-ItemProperty $key PolicyScope 0 -Type DWord
        Set-ItemProperty $rule ItemData $exe
        Set-ItemProperty $rule SaferFlags 0 -Type DWord
        try { $r = Invoke-Installer } finally { Remove-Item -Recurse -Force $key }
        Assert ($r.Code -eq 1 -and $r.Text -match '1260' -and (Test-Path $report)) 'A blocked start names the company rule and writes the report'
        Assert (-not (Get-Content $report -Raw).Contains($env:USERNAME + '\')) 'The report has no user folder'
    }

    Set-Content -LiteralPath $exe -Value 'not a program'
    $r = Invoke-Installer
    Assert ($r.Code -eq 1) 'A damaged file is reported'

    Remove-Item -LiteralPath $exe
    $r = Invoke-Installer
    Assert ($r.Code -eq 1 -and $r.Text -match 'quarantena') 'A missing file is explained'
}
finally {
    Get-Process LucyAI -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item -Recurse -Force -LiteralPath $folder -ErrorAction SilentlyContinue
}
