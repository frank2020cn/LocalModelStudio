param(
    [Parameter(Mandatory=$true)][Alias('PackageZip')][string]$PackagePath,
    [Parameter(Mandatory=$true)][string]$ExpectedSha256,
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\LocalModelStudio')
)
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'apply-update.ps1'
& $script -PackagePath $PackagePath -ExpectedSha256 $ExpectedSha256 -InstallRoot $InstallRoot -InitialInstall
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
