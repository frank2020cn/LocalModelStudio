param(
    [string]$InstanceDirectory = (Join-Path $PSScriptRoot '..\managed\m3-qwen-iq4nl-test'),
    [int]$StartupTimeoutSeconds = 240
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$exe = Join-Path $root 'artifacts\LocalModelStudio.exe'
$resultDir = Join-Path $root 'artifacts\deployment-test'
$startResult = Join-Path $resultDir 'start.json'
$statusResult = Join-Path $resultDir 'status.json'
$stopResult = Join-Path $resultDir 'stop.json'

if (-not (Test-Path -LiteralPath $exe)) { throw "Manager not built: $exe" }
$profilePath = Join-Path $InstanceDirectory 'instance.json'
if (-not (Test-Path -LiteralPath $profilePath)) { throw "Instance not found: $profilePath" }

$profile = Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8 | ConvertFrom-Json
$baseUrl = "http://127.0.0.1:$($profile.Port)"
New-Item -ItemType Directory -Path $resultDir -Force | Out-Null

try {
    $launcher = Start-Process -FilePath $exe -ArgumentList @('--service', 'start', $InstanceDirectory, $startResult) -PassThru
    Wait-Process -Id $launcher.Id
    if ($launcher.ExitCode -ne 0) { throw "Start command failed with exit code $($launcher.ExitCode)." }

    $deadline = [DateTime]::UtcNow.AddSeconds($StartupTimeoutSeconds)
    $healthy = $false
    do {
        try {
            $health = Invoke-RestMethod -Uri "$baseUrl/health" -TimeoutSec 3
            $healthy = $true
            break
        } catch {
            Start-Sleep -Seconds 2
        }
    } while ([DateTime]::UtcNow -lt $deadline)
    if (-not $healthy) { throw "Server did not become healthy in $StartupTimeoutSeconds seconds." }

    $body = @{
        model = 'local-model'
        messages = @(@{ role = 'user'; content = '只回复：M3自动验收通过' })
        temperature = 0
        max_tokens = 128
        chat_template_kwargs = @{ enable_thinking = $false }
    } | ConvertTo-Json -Depth 5
    $reply = Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/chat/completions" -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body)) -TimeoutSec 180

    $replyText = [string]$reply.choices[0].message.content
    if ([string]::IsNullOrWhiteSpace($replyText)) {
        $replyText = [string]$reply.choices[0].message.reasoning_content
    }
    if ([string]::IsNullOrWhiteSpace($replyText)) { throw 'API returned no generated text.' }

    $statusLauncher = Start-Process -FilePath $exe -ArgumentList @('--service', 'status', $InstanceDirectory, $statusResult) -PassThru
    Wait-Process -Id $statusLauncher.Id
    $status = Get-Content -LiteralPath $statusResult -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $status.IsRunning -or -not $status.IsHealthy) { throw 'Service status verification failed.' }

    [pscustomobject]@{
        Passed = $true
        Reply = $replyText
        ProcessId = $status.ProcessId
        WorkingSetGiB = [Math]::Round($status.WorkingSetBytes / 1GB, 2)
        VramUsedMiB = $status.VramUsedMiB
        GpuPercent = $status.GpuPercent
        LogPath = $status.LogPath
    } | Format-List
} finally {
    $stopLauncher = Start-Process -FilePath $exe -ArgumentList @('--service', 'stop', $InstanceDirectory, $stopResult) -PassThru
    Wait-Process -Id $stopLauncher.Id
}
