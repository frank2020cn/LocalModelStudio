param([string]$Version = 'auto')
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($Version) -or $Version.Equals('auto', [StringComparison]::OrdinalIgnoreCase)) {
    $appInfo = Get-Content (Join-Path $root 'src\App\AppInfo.cs') -Raw -Encoding UTF8
    $m = [regex]::Match($appInfo, 'public\s+const\s+string\s+Version\s*=\s*"([^"]+)"')
    if (-not $m.Success) { throw 'Cannot resolve AppInfo.Version.' }
    $Version = $m.Groups[1].Value.Trim()
}
$release = Join-Path $root 'artifacts\release'
& (Join-Path $root 'tools\release\package-release.ps1') -Version $Version -OutputDirectory $release | Out-Null
$manifest = Get-Content (Join-Path $release 'release-manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$package = Join-Path $release $manifest.package
$testRoot = Join-Path (Join-Path $root 'artifacts') ('release-test-' + (Get-Date -Format 'yyyyMMddHHmmss'))
& (Join-Path $root 'tools\release\install.ps1') -PackageZip $package -ExpectedSha256 $manifest.sha256 -InstallRoot $testRoot | Out-Null
$before = (Get-FileHash (Join-Path $testRoot 'artifacts\LocalModelStudio.exe') -Algorithm SHA256).Hash
$updateJson = & (Join-Path $root 'tools\release\apply-update.ps1') -PackageZip $package -ExpectedSha256 $manifest.sha256 -InstallRoot $testRoot
$update = $updateJson | ConvertFrom-Json
& (Join-Path $root 'tools\release\rollback.ps1') -InstallRoot $testRoot -BackupDirectory $update.Backup | Out-Null
$after = (Get-FileHash (Join-Path $testRoot 'artifacts\LocalModelStudio.exe') -Algorithm SHA256).Hash
if ($before -ne $after) { throw 'Rollback hash mismatch.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $forbidden = $zip.Entries | Where-Object { $_.FullName -match '(^|/)(managed|models|runtimes|downloads)/|\.(gguf|dll)$' }
    if ($forbidden) { throw 'Release contains model or runtime content.' }
} finally { $zip.Dispose() }
[pscustomobject]@{ Result = 'PASS'; Version = $Version; Package = $package; Sha256 = $manifest.sha256; TestRoot = $testRoot }
