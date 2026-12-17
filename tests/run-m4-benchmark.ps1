param([string]$InstanceDirectory = (Join-Path $PSScriptRoot '..\managed\m3-qwen-iq4nl-test'))
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$exe = Join-Path $root 'artifacts\LocalModelStudio.exe'
$output = Join-Path $root ('artifacts\benchmark-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
if (-not (Test-Path -LiteralPath $exe)) { throw "Manager not built: $exe" }
$process = Start-Process -FilePath $exe -ArgumentList @('--benchmark', $InstanceDirectory, $output) -PassThru
Wait-Process -Id $process.Id
$errorPath = Join-Path $output 'benchmark-error.txt'
if (Test-Path -LiteralPath $errorPath) { throw (Get-Content -LiteralPath $errorPath -Raw -Encoding UTF8) }
Get-Content -LiteralPath (Join-Path $output 'benchmark.md') -Raw -Encoding UTF8
