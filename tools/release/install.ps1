param([Parameter(Mandatory=$true)][string]$PackageZip, [Parameter(Mandatory=$true)][string]$ExpectedSha256, [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\LocalModelStudio'))
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'apply-update.ps1'
& $script -PackageZip $PackageZip -ExpectedSha256 $ExpectedSha256 -InstallRoot $InstallRoot -InitialInstall
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
