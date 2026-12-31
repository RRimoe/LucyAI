# Drives the real installer on Windows the way a person does, through its window.
# Changes a machine policy for a few seconds: meant for disposable build machines only.
param([switch] $AllowPolicyChange, [string] $Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$root = Split-Path $PSScriptRoot -Parent
$source = (Get-Item (Join-Path $root 'artifacts/LucyAI-*-Windows-x64.exe')).FullName
$temp = Join-Path ([IO.Path]::GetTempPath()) "Lucy setup & co $([guid]::NewGuid().ToString('N').Substring(0, 6))"
New-Item -ItemType Directory $temp | Out-Null
$setup = Join-Path $temp 'LucyAI-Windows-x64.exe'
Copy-Item $source $setup
$folder = Join-Path $env:LOCALAPPDATA 'Programs\LucyAI'
$exe = Join-Path $folder 'bin\LucyAI.exe'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'LucyAI.lnk'
$desk = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'LucyAI.lnk'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LucyAI'
$ui = [Windows.Automation.AutomationElement]

function Assert([bool] $ok, [string] $what) { if (-not $ok) { throw "FAILED: $what" }; Write-Host "ok   $what" }
function Wait-For([scriptblock] $test, [int] $seconds, [string] $what) {
    for ($i = 0; $i -lt $seconds * 4; $i++) { $r = & $test; if ($r) { return $r }; Start-Sleep -Milliseconds 250 }
    throw "FAILED: timeout, $what"
}
function Find([int] $id, [string] $name) {
    $window = $ui::RootElement.FindFirst('Children', [Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty, $id))
    if ($window) { $window.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new($ui::NameProperty, $name)) }
}
function Press([int] $id, [string] $name) {
    $button = Wait-For { Find $id $name } 40 "button $name"
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Shot([string] $name) {
    if (-not $Shots) { return }
    Start-Sleep -Milliseconds 700
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [Drawing.Bitmap]::new($b.Width, $b.Height)
    $g = [Drawing.Graphics]::FromImage($image); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $g.Dispose()
    $image.Save((Join-Path $Shots "$name.png")); $image.Dispose()
}
# Started directly: with Start-Process, Windows first asks "Do you want to run this file?" for a downloaded
# exe, and nobody is there to answer.
function Open-Setup([string] $option = '') {
    [Diagnostics.Process]::Start([Diagnostics.ProcessStartInfo]@{ FileName = $setup; Arguments = $option; UseShellExecute = $false })
}
function Get-Lucy { Get-Process LucyAI -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }

try {
    # As downloaded by a browser.
    Set-Content -LiteralPath $setup -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3"
    $p = Open-Setup
    $null = Wait-For { Find $p.Id 'Install' } 40 'install page'
    Shot 'install'
    Press $p.Id 'Install'
    Assert ($p.WaitForExit(120000) -and $p.ExitCode -eq 0) 'The installer finishes and closes by itself'
    Assert (@(Get-Lucy).Count -eq 1) 'Lucy is open from her new folder'
    Assert ((Test-Path $menu) -and (Test-Path $desk)) 'Start menu and desktop icons'
    Assert ((New-Object -ComObject WScript.Shell).CreateShortcut($menu).TargetPath -eq $exe) 'The icon opens the installed Lucy'
    $entry = Get-ItemProperty $key
    Assert ($entry.DisplayName -eq 'LucyAI' -and $entry.UninstallString -eq "`"$exe`" --uninstall") 'Listed among the installed apps'
    Assert (-not (Get-Item $exe -Stream Zone.Identifier -ErrorAction SilentlyContinue)) 'Installed files are ordinary local files'
    foreach ($option in '--check', '--check-decision') {
        Assert ((Start-Process $exe $option -Wait -PassThru).ExitCode -eq 0) "Installed copy passes $option"
    }

    # First start: Lucy downloads the speech model by herself, then asks about the microphone.
    $question = {
        $id = (Get-Lucy).Id
        foreach ($window in $ui::RootElement.FindAll('Children', [Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty, $id))) {
            $no = $window.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new($ui::NameProperty, 'No'))
            if ($no) { return $no }
        }
    }
    $null = Wait-For $question 180 'microphone question'
    Assert (Test-Path (Join-Path $folder 'models\speech-ultra\encoder.int8.onnx')) 'The speech model is ready after the first start'
    Shot 'microphone'

    # Update over a running, older Lucy, with that question still open: she closes, the downloaded models stay.
    Set-ItemProperty $key DisplayVersion '1.0.0'
    Set-Content (Join-Path $folder 'models\llm.json') '{"kept":true}'
    Set-Content (Join-Path $folder 'LEGGIMI.txt') 'old'
    $before = (Get-Lucy).Id
    $p = Open-Setup
    $null = Wait-For { Find $p.Id 'Update' } 40 'update page'
    Shot 'update'
    Press $p.Id 'Update'
    Assert ($p.WaitForExit(120000) -and $p.ExitCode -eq 0) 'The update finishes'
    Assert (@(Get-Lucy).Count -eq 1 -and (Get-Lucy).Id -ne $before) 'The old Lucy closed and the new one opened'
    Assert ((Get-Content (Join-Path $folder 'models\llm.json') -Raw) -match 'kept') 'Downloaded models and settings stay'
    Assert (Test-Path (Join-Path $folder 'models\speech-ultra\encoder.int8.onnx')) 'The speech model stays'
    Assert ((Get-Content (Join-Path $folder 'LEGGIMI.txt') -Raw) -notmatch '^old') 'Program files are replaced'
    Assert (-not (Get-ChildItem $folder -Recurse -Include *.new, *.old)) 'No leftovers'

    # A damaged download changes nothing.
    $broken = Join-Path $temp 'broken.exe'
    $bytes = [IO.File]::ReadAllBytes($setup)
    for ($i = 0; $i -lt 64; $i++) { $at = [int]($bytes.Length / 2) + $i; $bytes[$at] = $bytes[$at] -bxor 255 }
    [IO.File]::WriteAllBytes($broken, $bytes)
    $hash = (Get-FileHash $exe).Hash
    Assert ((Start-Process $broken '--quiet' -Wait -PassThru).ExitCode -eq 1) 'A damaged installer is refused'
    Assert ((Get-FileHash $exe).Hash -eq $hash -and @(Get-Lucy).Count -eq 1) 'and the installed Lucy is untouched'

    if ($AllowPolicyChange) {
        # A company rule that stops the installed Lucy: the window says so instead of failing silently.
        $safer = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers'
        $rule = "$safer\0\Paths\{7f1b4f5e-4c5e-4b57-9d0c-1c9a7f0f6b11}"
        New-Item -Force $rule | Out-Null
        Set-ItemProperty $safer DefaultLevel 0x40000 -Type DWord
        Set-ItemProperty $safer TransparentEnabled 1 -Type DWord
        Set-ItemProperty $safer PolicyScope 0 -Type DWord
        Set-ItemProperty $rule ItemData $exe
        Set-ItemProperty $rule SaferFlags 0 -Type DWord
        try {
            $p = Open-Setup
            Press $p.Id 'Open Lucy'
            $null = Wait-For { Find $p.Id 'Copy details' } 40 'reason for the block'
            Shot 'blocked'
            $log = Get-Content (Join-Path $env:LOCALAPPDATA 'LucyAI\install.log') -Raw
            Write-Host $log
            Assert ($log -match 'Code: 1260' -and -not $log.Contains($env:USERPROFILE)) 'A blocked Lucy is explained with the Windows code'
        }
        finally { Remove-Item -Recurse -Force $safer }
        # Windows keeps this kind of rule in memory for each program: open the installer again.
        $p.Kill(); $p.WaitForExit()
        $p = Open-Setup
        Press $p.Id 'Open Lucy'
        Assert ($p.WaitForExit(60000) -and @(Get-Lucy).Count -eq 1) 'Lucy opens once she is allowed'
    }

    # From Windows settings: the entry's own command.
    $p = Start-Process $exe '--uninstall' -PassThru
    $null = Wait-For { Find $p.Id 'Remove' } 40 'remove page'
    Shot 'remove'
    Press $p.Id 'Remove'
    Press $p.Id 'Close'
    $null = Wait-For { -not (Test-Path $folder) } 60 'folder deleted'
    Assert (-not (Get-Lucy) -and -not (Test-Path $menu) -and -not (Test-Path $desk) -and -not (Test-Path $key)) 'Removed without a trace'
    Assert (Test-Path (Join-Path $env:LOCALAPPDATA 'LucyAI')) 'Personal settings stay unless asked'

    Assert (($p = Open-Setup '--quiet').WaitForExit(60000) -and $p.ExitCode -eq 0 -and (Test-Path $exe)) 'Quiet installation'
    Assert ((Start-Process $exe '--uninstall --quiet' -Wait -PassThru).ExitCode -eq 0) 'Quiet removal'
    $null = Wait-For { -not (Test-Path $folder) } 60 'folder deleted'
}
finally {
    Get-Process LucyAI, LucyAI-Windows-x64 -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item -Recurse -Force -LiteralPath $temp -ErrorAction SilentlyContinue
}
