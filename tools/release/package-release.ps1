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
$targetExe = Join-Path $output 'LocalModelStudio.exe'
Copy-Item -LiteralPath $exe -Destination $targetExe -Force

$file = Get-Item -LiteralPath $targetExe
$hash = (Get-FileHash -LiteralPath $targetExe -Algorithm SHA256).Hash.ToLowerInvariant()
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
