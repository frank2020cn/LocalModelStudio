param([Parameter(Mandatory=$true)][string]$InstallRoot, [Parameter(Mandatory=$true)][string]$BackupDirectory)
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
$root = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\'); $backup = [IO.Path]::GetFullPath($BackupDirectory).TrimEnd('\')
$backupRoot = [IO.Path]::GetFullPath((Join-Path $root 'backups')).TrimEnd('\') + '\'
if (-not $backup.StartsWith($backupRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Backup must be inside the installation backups directory.' }
if (-not (Test-Path -LiteralPath (Join-Path $backup 'backup.complete'))) { throw 'Backup is incomplete or invalid.' }
foreach ($name in @('LocalModelStudio.exe','artifacts\LocalModelStudio.exe','assets','catalogs','templates','tools\release')) {
    $source = Join-Path $backup $name; if (Test-Path -LiteralPath $source) { Copy-ReleaseItem $source (Join-Path $root $name) }
}
[pscustomobject]@{ RolledBack = $true; Root = $root; Backup = $backup } | ConvertTo-Json
