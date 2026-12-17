$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $root 'artifacts\download-test'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$source = Join-Path $work 'source.bin'
$destination = Join-Path $work 'downloaded.bin'
$marker = Join-Path $work 'completed.txt'
$serverExe = Join-Path $work 'RangeTestServer.exe'
$serverLog = Join-Path $work 'server.log'
$serverError = Join-Path $work 'server.error.log'

$bytes = New-Object byte[] (8MB)
$random = New-Object Random 20261215
$random.NextBytes($bytes)
[IO.File]::WriteAllBytes($source, $bytes)
$sha = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:exe /out:$serverExe (Join-Path $PSScriptRoot 'RangeTestServer.cs')
if ($LASTEXITCODE -ne 0) { throw 'Range test server compilation failed.' }

foreach ($path in @($destination, $marker, "$destination.assembling")) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
Get-ChildItem -LiteralPath $work -Filter 'downloaded.bin.part.*' -ErrorAction SilentlyContinue | Remove-Item -Force

$partial = New-Object byte[] (256KB)
[Array]::Copy($bytes, 0, $partial, 0, $partial.Length)
[IO.File]::WriteAllBytes("$destination.part.000", $partial)

$server = Start-Process -FilePath $serverExe -ArgumentList @('http://127.0.0.1:18081/', ('"' + $source + '"')) `
    -WindowStyle Hidden -RedirectStandardOutput $serverLog -RedirectStandardError $serverError -PassThru
try {
    for ($i = 0; $i -lt 50; $i++) {
        Start-Sleep -Milliseconds 100
        if ((Test-Path $serverLog) -and (Get-Content $serverLog -Raw) -match 'READY') { break }
    }
    $app = Join-Path $root 'artifacts\LocalModelStudio.exe'
    $process = Start-Process -FilePath $app -ArgumentList @('--download', 'http://127.0.0.1:18081/model.gguf', ('"' + $destination + '"'), $sha, '4', ('"' + $marker + '"')) -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Downloader exited with $($process.ExitCode)." }
    if (-not (Test-Path $marker)) { throw 'Completion marker was not written.' }
    $actual = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $sha) { throw "Final hash mismatch: $actual" }
    $log = Get-Content $serverLog -Raw
    if ($log -notmatch 'bytes=262144-2097151') { throw 'Resume range was not observed for segment zero.' }
    [pscustomobject]@{ Result = 'PASS'; Bytes = (Get-Item $destination).Length; Sha256 = $actual; Segments = 4; ResumeOffset = 262144 }
}
finally {
    if ($server -and -not $server.HasExited) { Stop-Process -Id $server.Id -Force }
}
