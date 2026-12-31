# Build.cmd prepares the files. Package only public runtime assets, never user configuration.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts'
$stage = Join-Path $out ([guid]::NewGuid().ToString('N'))
$name = 'LucyAI-1.13.0-Windows-x64'
$dir = Join-Path $stage $name
$zip = Join-Path $out "$name.zip"
$include = @(
    'Installa.cmd', 'LICENSE', 'LEGGIMI.txt', 'ThirdParty.zip',
    'bin/LucyAI.exe', 'bin/LucyMcp.exe', 'bin/lucy_decision.dll',
    'bin/onnxruntime.dll', 'bin/onnxruntime_providers_shared.dll',
    'bin/sherpa-onnx-c-api.dll', 'models/ears/encoder.onnx', 'models/ears/decoder.onnx', 'models/ears/joiner.onnx',
    'models/ears/tokens.txt', 'models/ears/vad.onnx', 'resources/lucy-steps-lora.gguf',
    'models/decision/tokenizer.json', 'models/decision/model_quantized.onnx',
    'models/ocr/PP-OCRv6_small_det.onnx', 'models/ocr/PP-OCRv6_small_rec.onnx'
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

    # The installer: the same files inside one exe.
    $files = $include | Where-Object { $_ -ne 'Installa.cmd' }
    $payload = Join-Path $stage 'payload'
    foreach ($file in $files) {
        $target = Join-Path $payload $file
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
    }
    Set-Content -Path (Join-Path $payload 'SHA256SUMS.txt') -Value ($manifest | Where-Object { $_ -notlike '*Installa.cmd' }) -Encoding ascii
    # Entry names with "/", whatever PowerShell version builds them.
    Add-Type -AssemblyName System.IO.Compression
    $inner = Join-Path $stage 'payload.zip'
    $archive = [IO.Compression.ZipFile]::Open($inner, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in @($files) + 'SHA256SUMS.txt') {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $payload $file), $file, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally { $archive.Dispose() }
    $built = Join-Path $stage 'setup'
    dotnet build (Join-Path $root 'setup/Setup.csproj') -c Release --nologo -v quiet "-p:Package=$inner" "-p:OutDir=$built/"
    if ($LASTEXITCODE -ne 0) { throw 'The installer did not build' }
    $setup = Join-Path $out "$name.exe"
    Copy-Item -LiteralPath (Join-Path $built 'LucyAI-Setup.exe') -Destination $setup -Force
    $digest = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -Path "$setup.sha256" -Value "$digest *$name.exe" -Encoding ascii
    Write-Host "$digest *$name.exe"
}
finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
