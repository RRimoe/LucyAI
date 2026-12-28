"""Network-free installer tests. Run in Windows PowerShell on the desktop CI runner."""
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
PS = shutil.which("powershell") or shutil.which("pwsh")


class PrivatePip(unittest.TestCase):
    def test_explicit_option(self):
        wrapper = (ROOT / "Installa.cmd").read_text(encoding="ascii")
        self.assertIn('if /i "%%~a"=="pip" set "packages=-PrivatePip"', wrapper)
        self.assertIn("%part% %packages% %mode%", wrapper)

    @unittest.skipUnless(PS, "requires PowerShell")
    def test_resume_paths(self):
        # Load real functions in a scratch directory. Intercept native invocations, including
        # Python, so the normal test suite never installs dependencies or downloads models.
        source = (ROOT / "scripts/install.ps1").read_text(encoding="ascii")
        harness = source[:source.index("if ($PrivatePip -and ($SystemPython -or $SkipVoice))")] + r"""
function Test-System {}
function Initialize-Network {}
function Install-Uv { throw 'uv should never be invoked in pip mode' }
function Remove-Venv { throw 'existing venv must survive' }
function Get-ToolOutput { return $null }
function Assert-Tool([string]$FilePath, [string[]]$Arguments) {
    if ($FilePath -ne $VenvPython) { throw 'unexpected interpreter' }
    $script:steps += ,($Arguments -join ' ')
}
New-Item -ItemType Directory -Path $PrivatePython, (Split-Path $VenvPython), (Join-Path $Root 'models') | Out-Null
$script:steps = @()
try {
    Initialize-PrivatePip
    throw 'missing interpreter accepted'
}
catch { if ($_.Exception.Message -notmatch 'Private Python missing') { throw } }
New-Item -ItemType File -Path $VenvPython | Out-Null
if (@(Invoke-Install)[-1] -ne 0) { throw 'resume failed' }
if ($steps.Count -ne 7 -or $steps[0] -notmatch 'sys.base_prefix' -or
    $steps[1] -ne '-I -m ensurepip' -or $steps[2] -notmatch '--require-hashes .*requirements-windows.lock' -or
    $steps[3] -notmatch 'install.py' -or $steps[4] -notmatch 'worker.py --check' -or
    $steps[5] -notmatch '--require-hashes .*requirements-decision-windows.lock --no-deps --upgrade --target' -or
    $steps[6] -notmatch 'decision.py --install') { throw ($steps -join '|') }
New-Item -ItemType File -Path (Join-Path $Root 'models\ready') | Out-Null
$script:steps = @()
function Get-ToolOutput { return 'pip' }
if (@(Invoke-Install)[-1] -ne 0 -or $steps.Count -ne 3) { throw 'ready models should be reused' }
$script:steps = @()
$PrivatePip = $false
$SystemPython = $true
if (@(Invoke-Install)[-1] -ne 0 -or $steps.Count -ne 2) { throw 'SystemPython must use pip' }
"""
        with tempfile.TemporaryDirectory(prefix="lucy pip ") as folder:
            script = Path(folder) / "scripts/install.ps1"
            script.parent.mkdir()
            script.write_text(harness, encoding="ascii")
            result = subprocess.run([PS, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                                     "-File", str(script), "-PrivatePip", "-Decision", "-Test"],
                                    cwd=folder, capture_output=True, timeout=30)
            self.assertEqual(result.returncode, 0, (result.stdout, result.stderr))
