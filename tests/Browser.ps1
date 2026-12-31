# Lucy and a real browser: bookmarks, slow pages, a mail written in the page. Everything is local: the pages are
# made here and only carry the names. Closes Chrome and LucyAI: meant for disposable build machines.
param([Parameter(Mandatory)] [string] $Lucy)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$ui = [Windows.Automation.AutomationElement]
$chrome = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $chrome) { throw 'Chrome is not on this machine' }
$temp = Join-Path ([IO.Path]::GetTempPath()) "lucy-browser-$([guid]::NewGuid().ToString('N').Substring(0, 6))"
$data = New-Item -ItemType Directory (Join-Path $temp 'profile\Default')
$settings = Join-Path $env:APPDATA 'LucyAI\native-settings.json'

function Assert([bool] $ok, [string] $what) { if (-not $ok) { throw "FAILED: $what" }; Write-Host "ok   $what" }
function Wait-For([scriptblock] $test, [int] $seconds, [string] $what) {
    for ($i = 0; $i -lt $seconds * 4; $i++) { $r = & $test; if ($r) { Write-Host "ok   $what ($([Math]::Round($i / 4, 1)) s)"; return $r }; Start-Sleep -Milliseconds 250 }
    throw "FAILED: timeout, $what"
}
function Named([string] $name) { [Windows.Automation.PropertyCondition]::new($ui::NameProperty, $name) }
function Typed([Windows.Automation.ControlType] $type) { [Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty, $type) }
function Windows-Of([string] $process) {
    $ids = @(Get-Process $process -ErrorAction SilentlyContinue).Id
    $ui::RootElement.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $ids -contains $_.Current.ProcessId }
}
function Titles { (Windows-Of 'chrome' | ForEach-Object { $_.Current.Name }) -join ' | ' }
function Field([string] $name) {
    foreach ($w in Windows-Of 'chrome') { $f = $w.FindFirst('Descendants', (Named $name)); if ($f) { return $f.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value } }
}
function Said {
    foreach ($w in Windows-Of 'LucyAI') { $w.FindAll('Descendants', (Typed ([Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name } }
}
function Ask([string] $words) {
    Write-Host "`n>    $words"
    $box = Wait-For {
        foreach ($w in Windows-Of 'LucyAI') { $f = $w.FindFirst('Descendants', (Named 'Scrivi a Lucy')); if ($f -and -not $f.Current.IsOffscreen) { return $f } }
        [Windows.Forms.SendKeys]::SendWait('^%c'); Start-Sleep -Milliseconds 800
    } 20 'the chat is open'
    $box.SetFocus()
    $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($words)
    Start-Sleep -Milliseconds 200
    foreach ($w in Windows-Of 'LucyAI') { $b = $w.FindFirst('Descendants', (Named 'Manda')); if ($b) { $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); return } }
    throw 'FAILED: no send button'
}
function Page([string] $file, [string] $title, [string] $body) {
    $path = Join-Path $temp $file
    [IO.File]::WriteAllText($path, "<!DOCTYPE html><meta charset=utf-8><title>$title</title><body>$body")
    ([Uri] $path).AbsoluteUri
}

try {
    # A mailbox that takes its time, like the real ones: nothing for two seconds, then the button, then the fields.
    $mail = Page 'mail.html' 'Gmail' @'
<div id=a>...</div><script>
setTimeout(function () {
  document.title = 'Posta in arrivo (2) - prova@example.com - Gmail';
  document.getElementById('a').innerHTML = '<div role=button tabindex=0 id=n>Scrivi</div><a href="#1">Posta in arrivo 2</a> <a href="#2">Bozze 3</a><div id=b></div>';
  document.getElementById('n').onclick = function () { setTimeout(function () {
    document.getElementById('b').innerHTML = '<input aria-label="Oggetto" placeholder="Oggetto"><div role=textbox aria-multiline=true contenteditable aria-label="Corpo del messaggio" style="height:200px;border:1px solid"></div><div role=button tabindex=0 onclick="document.title=\'SENT\'">Invia</div>';
  }, 1500); };
}, 2000);
</script>
'@
    $argos = Page 'argos.html' 'Argos - Claude' '<h1>Argos</h1>'
    $many = (1..900 | ForEach-Object { "<a href='#c$_'>Conversazione numero $_</a><br>" }) -join ''
    $projects = Page 'projects.html' 'Projects - Claude' "$many<a href='$argos'>Argos</a> <button>Altre opzioni per Argos</button>"
    $claude = Page 'claude.html' 'Claude' "<nav><a href='#x'>Chats</a> <a href='$projects'>Projects</a></nav>"
    $start = Page 'start.html' 'migliori modelli ai - Cerca con Google' "<a href='#ad'>Gmail: email gratuita e privata</a> <a href='#ad2'>Claude: il sito ufficiale</a>"
    $marks = @(@{ name = 'Gmail'; url = $mail }, @{ name = 'Claude'; url = $claude }) | ForEach-Object { $_.type = 'url'; $_ }
    $empty = @{ children = @(); name = 'x'; type = 'folder' }
    [IO.File]::WriteAllText("$data\Bookmarks", (@{ version = 1; roots = @{ bookmark_bar = @{ children = $marks; name = 'bar'; type = 'folder' }; other = $empty; synced = $empty } } | ConvertTo-Json -Depth 8))
    [IO.File]::WriteAllText("$data\Preferences", (@{ bookmark_bar = @{ show_on_all_tabs = $true }; browser = @{ has_seen_welcome_page = $true } } | ConvertTo-Json -Depth 8))
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    [IO.File]::WriteAllText($settings, '{"language":"it","mode":"act","mute":true,"firstRunDone":true,"speechOffered":true,"wakeAsked":true}')

    function Open-Chrome([string] $url, [string] $who = 'profile') { Start-Process $chrome "--user-data-dir=`"$temp\$who`" --no-first-run --no-default-browser-check --disable-sync --lang=it --start-maximized `"$url`"" }
    Open-Chrome $start
    $null = Wait-For { (Titles) -match 'migliori modelli' } 40 'Chrome shows the search page'
    Start-Process $Lucy
    Start-Sleep 4
    Open-Chrome $start # In front, the way he had it.
    Start-Sleep 3

    Ask 'da chrome apri claude e vai nel progetto argos'
    $null = Wait-For { (Titles) -match 'Argos - Claude' } 60 'bookmark, section of the projects, project'

    Ask 'ora da chrome vai su gmail e scrivi una mail scrivendo che sarò in ferie fino al 4 gennaio'
    $null = Wait-For { (Said) -match 'modello per i testi' } 60 'bookmark, slow page, new message; the writing model is missing and she says so'
    Assert ((Titles) -match 'Gmail') 'the mailbox is open'
    Ask 'no'
    $null = Wait-For { (Field 'Corpo del messaggio') -match 'sarò in ferie fino al 4 gennaio|Sarò in ferie fino al 4 gennaio' } 40 'the message is in the page'
    Assert ((Field 'Oggetto').Length -gt 3) "the subject is in the page: $(Field 'Oggetto')"
    $null = Wait-For { (Said) -match 'La mail è scritta' } 20 'she says it is written and leaves the sending to the user'
    Assert ((Titles) -notmatch 'SENT') 'nothing was sent'

    Ask 'vai su claude con chrome'
    $null = Wait-For { (Titles) -match '^Claude - ' } 40 'another bookmark from the mailbox'

    # Bookmarks hidden on ordinary pages: a new tab shows them. The advertised results on the page are left alone.
    Get-Process chrome | Stop-Process -Force; Start-Sleep 2
    $hidden = New-Item -ItemType Directory (Join-Path $temp 'hidden\Default')
    Copy-Item "$data\Bookmarks" $hidden
    [IO.File]::WriteAllText("$hidden\Preferences", '{"bookmark_bar":{"show_on_all_tabs":false},"browser":{"has_seen_welcome_page":true}}')
    Open-Chrome $start 'hidden'
    $null = Wait-For { (Titles) -match 'migliori modelli' } 40 'Chrome with the bookmarks hidden'
    Start-Sleep 3
    Ask 'puoi andare su gmail con chrome?'
    $null = Wait-For { (Titles) -match 'Gmail - Google Chrome' } 40 'the bookmark in a new tab'
    Ask 'da chrome vai su zanzibarnet'
    $null = Wait-For { (Said) -match 'ho aperto la ricerca' } 60 'an unknown name becomes a search, not a guess'
    # 1.13: without naming Chrome the web is Lucy's own browser.
    Ask 'apri linkedin'
    $null = Wait-For { (Said) -match 'Siamo su' } 60 'a site opens in the browser of Lucy'
    Assert ((Titles) -notmatch 'linkedin') 'and not in Chrome'
    Write-Host "`nBrowser checks passed"
}
finally {
    Write-Host "`n--- windows: $(Titles)"
    Write-Host '--- chat'
    try { Said | Select-Object -Last 40 | ForEach-Object { Write-Host "  $_" } } catch { Write-Host $_ }
    Write-Host '--- actions'
    Get-Content (Join-Path $env:LOCALAPPDATA 'LucyAI\actions.log') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Last 40 | ForEach-Object { Write-Host "  $_" }
    try {
        Add-Type -AssemblyName System.Drawing
        foreach ($w in Windows-Of 'chrome') {
            Write-Host "--- controls of $($w.Current.Name)"
            $w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Select-Object -First 90 | ForEach-Object { if ($_.Current.Name) { Write-Host "  $($_.Current.ControlType.ProgrammaticName) $($_.Current.Name)" } }
        }
    } catch { Write-Host $_ }
    Get-Process LucyAI, chrome -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep 1
    Remove-Item -Recurse -Force -LiteralPath $temp -ErrorAction SilentlyContinue
    Remove-Item $settings -ErrorAction SilentlyContinue
}
