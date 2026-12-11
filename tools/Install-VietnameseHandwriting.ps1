[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$directory = Join-Path $env:LOCALAPPDATA 'FluentInk/Models/vi'
$revision = 'f1973b930f907c378f6e3152ce9d8658724b228a'
$base = "https://huggingface.co/vudang449/vietocr-vietnamese-handwriting/resolve/$revision"
$files = @{
    'encoder_fp16.onnx' = '76D0F32DB0B8E2E9FE511FC8F2FABC4714279056446F71E019889252A33CC585'
    'decoder_fp16.onnx' = '9074104E8BF7F78DA53F5FC003CAE1EF4C54B4C811069FA893C41980D13531C1'
    'vocab.txt' = '17F72CC46A4C2AC47BDE547964DF342D5B110EB325B3018940DF173F43438DA1'
}
New-Item -ItemType Directory -Force -Path $directory | Out-Null
foreach ($name in $files.Keys) {
    $destination = Join-Path $directory $name
    if ((Test-Path -LiteralPath $destination) -and
        (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -eq $files[$name]) {
        continue
    }
    $temporary = "$destination.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        Invoke-WebRequest -Uri "$base/$name" -OutFile $temporary
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $files[$name]) {
            throw "Unexpected SHA-256 for $name."
        }
        Move-Item -LiteralPath $temporary -Destination $destination -Force
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
    }
}
Write-Output "Verified Vietnamese handwriting model at $directory."
