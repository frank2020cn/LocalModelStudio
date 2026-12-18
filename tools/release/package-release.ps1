param(
    [string]$Version = 'auto',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\release'),
    [switch]$Build,
    [switch]$SkipVersionCheck
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))

function Resolve-AppVersion([string]$ProjectRoot) {
    $appInfoPath = Join-Path $ProjectRoot 'src\App\AppInfo.cs'
    if (Test-Path -LiteralPath $appInfoPath) {
        $text = Get-Content -LiteralPath $appInfoPath -Raw -Encoding UTF8
        $m = [regex]::Match($text, 'public\s+const\s+string\s+Version\s*=\s*"([^"]+)"')
        if ($m.Success) { return $m.Groups[1].Value.Trim() }
    }
    $mainFormPath = Join-Path $ProjectRoot 'src\App\MainForm.cs'
    if (Test-Path -LiteralPath $mainFormPath) {
        $text = Get-Content -LiteralPath $mainFormPath -Raw -Encoding UTF8
        $m = [regex]::Match($text, 'private\s+const\s+string\s+AppVersion\s*=\s*"([^"]+)"')
        if ($m.Success) { return $m.Groups[1].Value.Trim() }
    }
    throw 'Cannot resolve application version from src\App\AppInfo.cs or src\App\MainForm.cs.'
}

$resolvedAppVersion = Resolve-AppVersion $root
if ([string]::IsNullOrWhiteSpace($Version) -or $Version.Equals('auto', [StringComparison]::OrdinalIgnoreCase)) {
    $Version = $resolvedAppVersion
}

if ($Build) {
    & (Join-Path $root 'build.cmd')
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
}

$exe = Join-Path $root 'artifacts\LocalModelStudio.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Build output not found: $exe" }

if (-not $SkipVersionCheck) {
    $verInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    $exeVer = ($verInfo.ProductVersion -replace '\+.*$', '').Trim()
    if (-not [string]::IsNullOrWhiteSpace($exeVer) -and -not $exeVer.Equals($resolvedAppVersion, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Compiled LocalModelStudio.exe version ($exeVer) does not match source version ($resolvedAppVersion). Run build.cmd or pass -Build."
    }
}

$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$stage = Join-Path $output ('stage-' + [Guid]::NewGuid().ToString('N'))
$zip = Join-Path $output ("LocalModelStudio-$Version-win-x64.zip")
try {
    New-Item -ItemType Directory -Path (Join-Path $stage 'artifacts') -Force | Out-Null
    Copy-Item -LiteralPath $exe -Destination (Join-Path $stage 'artifacts\LocalModelStudio.exe')
    foreach ($name in @('assets', 'catalogs', 'templates')) {
        Copy-Item -LiteralPath (Join-Path $root $name) -Destination (Join-Path $stage $name) -Recurse
    }
    New-Item -ItemType Directory -Path (Join-Path $stage 'tools\release') -Force | Out-Null
    foreach ($name in @('install.ps1', 'apply-update.ps1', 'rollback.ps1')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $stage 'tools\release')
    }
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
    $file = Get-Item -LiteralPath $zip
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{
        schema = 1
        product = 'LocalModelStudio'
        version = $Version
        architecture = 'x64'
        package = $file.Name
        size = $file.Length
        sha256 = $hash
        createdAt = (Get-Date).ToUniversalTime().ToString('o')
    }
    $manifestJson = $manifest | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $output 'release-manifest.json'), $manifestJson, (New-Object Text.UTF8Encoding $false))
    $manifestJson
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
