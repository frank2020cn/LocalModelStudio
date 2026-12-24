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
$pkgOut = Join-Path (Join-Path $root 'artifacts') ('release-pkg-' + (Get-Date -Format 'yyyyMMddHHmmss'))
& (Join-Path $root 'tools\release\package-release.ps1') -Version $Version -OutputDirectory $pkgOut | Out-Null
try {
    $manifest = Get-Content (Join-Path $pkgOut 'release-manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $package = Join-Path $pkgOut $manifest.package
    if (-not $manifest.package.Equals('LocalModelStudio.exe', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Expected single executable package LocalModelStudio.exe, got $($manifest.package)"
    }
    $extraFiles = Get-ChildItem -LiteralPath $pkgOut -Recurse | Where-Object { $_.PSIsContainer -or ($_.Name -ne 'LocalModelStudio.exe' -and $_.Name -ne 'release-manifest.json') }
    if ($extraFiles) { throw 'Release output must contain only LocalModelStudio.exe and release-manifest.json without subdirectories.' }

    $testRoot = Join-Path (Join-Path $root 'artifacts') ('release-test-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    & (Join-Path $root 'tools\release\install.ps1') -PackagePath $package -ExpectedSha256 $manifest.sha256 -InstallRoot $testRoot | Out-Null
    $installedExe = Join-Path $testRoot 'LocalModelStudio.exe'
    $before = (Get-FileHash $installedExe -Algorithm SHA256).Hash
    $updateJson = & (Join-Path $root 'tools\release\apply-update.ps1') -PackagePath $package -ExpectedSha256 $manifest.sha256 -InstallRoot $testRoot
    $update = $updateJson | ConvertFrom-Json
    & (Join-Path $root 'tools\release\rollback.ps1') -InstallRoot $testRoot -BackupDirectory $update.Backup | Out-Null
    $after = (Get-FileHash $installedExe -Algorithm SHA256).Hash
    if ($before -ne $after) { throw 'Rollback hash mismatch.' }

    # Also update main release directory cleanly
    & (Join-Path $root 'tools\release\package-release.ps1') -Version $Version -OutputDirectory $release | Out-Null
    [pscustomobject]@{ Result = 'PASS'; Version = $Version; Package = (Join-Path $release 'LocalModelStudio.exe'); Sha256 = $manifest.sha256; TestRoot = $testRoot }
} finally {
    if (Test-Path -LiteralPath $pkgOut) { Remove-Item -LiteralPath $pkgOut -Recurse -Force -ErrorAction SilentlyContinue }
}
