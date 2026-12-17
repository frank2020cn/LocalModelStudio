param([string]$Version = '0.5.0', [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\release'))
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$exe = Join-Path $root 'artifacts\LocalModelStudio.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Build output not found: $exe" }
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$stage = Join-Path $output ('stage-' + [Guid]::NewGuid().ToString('N'))
$zip = Join-Path $output ("LocalModelStudio-$Version-win-x64.zip")
try {
    New-Item -ItemType Directory -Path (Join-Path $stage 'artifacts') -Force | Out-Null
    Copy-Item -LiteralPath $exe -Destination (Join-Path $stage 'artifacts\LocalModelStudio.exe')
    foreach ($name in @('assets','catalogs','docs','templates')) { Copy-Item -LiteralPath (Join-Path $root $name) -Destination (Join-Path $stage $name) -Recurse }
    Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $stage
    New-Item -ItemType Directory -Path (Join-Path $stage 'tools\release') -Force | Out-Null
    foreach ($name in @('install.ps1','apply-update.ps1','rollback.ps1')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $stage 'tools\release') }
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
    $file = Get-Item -LiteralPath $zip; $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{ schema = 1; product = 'LocalModelStudio'; version = $Version; architecture = 'x64'; package = $file.Name; size = $file.Length; sha256 = $hash; createdAt = (Get-Date).ToUniversalTime().ToString('o') }
    $manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'release-manifest.json') -Encoding UTF8
    $manifest | ConvertTo-Json
} finally { if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force } }
