param(
    [Parameter(Mandatory=$true)][Alias('PackageZip')][string]$PackagePath,
    [Parameter(Mandatory=$true)][string]$ExpectedSha256,
    [Parameter(Mandatory=$true)][string]$InstallRoot,
    [switch]$InitialInstall
)
$ErrorActionPreference = 'Stop'
function Copy-ReleaseItem([string]$Source, [string]$Destination) {
    if (Test-Path -LiteralPath $Source -PathType Container) {
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        foreach ($item in Get-ChildItem -LiteralPath $Source -Force) { Copy-Item -LiteralPath $item.FullName -Destination $Destination -Recurse -Force }
    } else {
        New-Item -ItemType Directory -Path (Split-Path -Parent $Destination) -Force | Out-Null
        Copy-Item -LiteralPath $Source -Destination $Destination -Force
    }
}
$package = [IO.Path]::GetFullPath($PackagePath); $root = [IO.Path]::GetFullPath($InstallRoot)
if (-not (Test-Path -LiteralPath $package -PathType Leaf)) { throw "Package not found: $package" }
if ($ExpectedSha256 -notmatch '^[0-9a-fA-F]{64}$') { throw 'Expected SHA-256 is invalid.' }
$actual = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
if (-not $actual.Equals($ExpectedSha256, [StringComparison]::OrdinalIgnoreCase)) { throw "Package SHA-256 mismatch. Expected $ExpectedSha256, got $actual" }

$isExe = $package.EndsWith('.exe', [StringComparison]::OrdinalIgnoreCase)
$backup = $null

if ($isExe) {
    $header = [IO.File]::ReadAllBytes($package)
    if ($header.Length -lt 2 -or $header[0] -ne 0x4D -or $header[1] -ne 0x5A) { throw 'Package is not a valid Windows executable.' }

    $legacyTarget = Join-Path $root 'artifacts\LocalModelStudio.exe'
    $directTarget = Join-Path $root 'LocalModelStudio.exe'
    $targetExe = if (Test-Path -LiteralPath $legacyTarget -PathType Leaf) { $legacyTarget } else { $directTarget }

    if ($InitialInstall -and (Test-Path -LiteralPath $targetExe -PathType Leaf)) { throw 'Installation already exists. Use update mode to preserve a rollback backup.' }
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    try {
        if (-not $InitialInstall -and (Test-Path -LiteralPath $targetExe -PathType Leaf)) {
            $backup = Join-Path $root ('backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
            New-Item -ItemType Directory -Path $backup -Force | Out-Null
            $rel = if ($targetExe.Equals($legacyTarget, [StringComparison]::OrdinalIgnoreCase)) { 'artifacts\LocalModelStudio.exe' } else { 'LocalModelStudio.exe' }
            Copy-ReleaseItem $targetExe (Join-Path $backup $rel)
            Set-Content -LiteralPath (Join-Path $backup 'backup.complete') -Value 'ok' -Encoding ASCII
        }
        Copy-ReleaseItem $package $targetExe
        Set-Content -LiteralPath (Join-Path $root 'install.complete') -Value $actual.ToLowerInvariant() -Encoding ASCII
        [pscustomobject]@{ Installed = $true; Root = $root; Executable = $targetExe; Backup = $backup; Sha256 = $actual.ToLowerInvariant() } | ConvertTo-Json
    } catch {
        if ($backup -and (Test-Path -LiteralPath (Join-Path $backup 'backup.complete'))) { & (Join-Path $PSScriptRoot 'rollback.ps1') -InstallRoot $root -BackupDirectory $backup | Out-Null }
        throw
    }
    return
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName.Replace('/', '\')
        if ([IO.Path]::IsPathRooted($name) -or $name.Split('\') -contains '..') { throw "Unsafe archive entry: $name" }
    }
} finally { $archive.Dispose() }
$parent = Split-Path -Parent $root; New-Item -ItemType Directory -Path $parent -Force | Out-Null
$stage = Join-Path $parent ('.lms-stage-' + [Guid]::NewGuid().ToString('N'))
try {
    Expand-Archive -LiteralPath $package -DestinationPath $stage
    if (-not (Test-Path -LiteralPath (Join-Path $stage 'artifacts\LocalModelStudio.exe'))) { throw 'Package does not contain the manager executable.' }
    if ($InitialInstall -and (Test-Path -LiteralPath (Join-Path $root 'artifacts\LocalModelStudio.exe'))) { throw 'Installation already exists. Use update mode to preserve a rollback backup.' }
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    if (-not $InitialInstall -and (Test-Path -LiteralPath (Join-Path $root 'artifacts\LocalModelStudio.exe'))) {
        $backup = Join-Path $root ('backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)); New-Item -ItemType Directory -Path $backup -Force | Out-Null
        foreach ($name in @('artifacts\LocalModelStudio.exe','assets','catalogs','templates','tools\release')) { $source = Join-Path $root $name; if (Test-Path -LiteralPath $source) { Copy-ReleaseItem $source (Join-Path $backup $name) } }
        Set-Content -LiteralPath (Join-Path $backup 'backup.complete') -Value 'ok' -Encoding ASCII
    }
    foreach ($name in @('artifacts','assets','catalogs','templates','tools')) { $source = Join-Path $stage $name; if (Test-Path -LiteralPath $source) { Copy-ReleaseItem $source (Join-Path $root $name) } }
    Set-Content -LiteralPath (Join-Path $root 'install.complete') -Value $actual.ToLowerInvariant() -Encoding ASCII
    [pscustomobject]@{ Installed = $true; Root = $root; Backup = $backup; Sha256 = $actual.ToLowerInvariant() } | ConvertTo-Json
} catch {
    if ($backup -and (Test-Path -LiteralPath (Join-Path $backup 'backup.complete'))) { & (Join-Path $PSScriptRoot 'rollback.ps1') -InstallRoot $root -BackupDirectory $backup | Out-Null }
    throw
} finally { if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force } }
