# Build.cmd prepares the files. Package only public runtime assets, never user configuration.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts'
$stage = Join-Path $out ([guid]::NewGuid().ToString('N'))
$name = 'LucyAI-1.8.0-Windows-x64'
$dir = Join-Path $stage $name
$zip = Join-Path $out "$name.zip"
$include = @(
    'Installa.cmd', 'LICENSE', 'LEGGIMI.txt', 'ThirdParty.zip',
    'bin/LucyAI.exe', 'bin/LucyMcp.exe', 'bin/lucy_decision.dll',
    'bin/onnxruntime.dll', 'bin/onnxruntime_providers_shared.dll',
    'models/decision/tokenizer.json', 'models/decision/model_quantized.onnx'
)
try {
    $manifest = foreach ($file in $include) {
        $target = Join-Path $dir $file
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
        (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() + " *$file"
    }
    Set-Content -Path (Join-Path $dir 'SHA256SUMS.txt') -Value $manifest -Encoding ascii
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $temp = Join-Path $stage 'package.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($dir, $temp, [IO.Compression.CompressionLevel]::Optimal, $true)
    Move-Item -LiteralPath $temp -Destination $zip -Force
    $digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -Path "$zip.sha256" -Value "$digest *$name.zip" -Encoding ascii
    Write-Host "$digest *$name.zip"
}
finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
