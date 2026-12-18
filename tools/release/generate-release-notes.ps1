param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [Parameter(Mandatory = $true)][string]$ManifestPath,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$TargetRef = 'HEAD'
)
$ErrorActionPreference = 'Stop'

function Invoke-NativeQuiet([scriptblock]$Action) {
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $Action 2>$null } finally { $ErrorActionPreference = $prevEap }
}

$manifestFull = [IO.Path]::GetFullPath($ManifestPath)
if (-not (Test-Path -LiteralPath $manifestFull -PathType Leaf)) {
    throw "Manifest not found: $manifestFull"
}
$manifest = Get-Content -LiteralPath $manifestFull -Raw -Encoding UTF8 | ConvertFrom-Json

$prevTag = Invoke-NativeQuiet { git describe --tags --abbrev=0 --match 'v*' "$TargetRef^" }
$prevTagText = "$prevTag".Trim()
if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($prevTagText)) {
    if ($prevTagText.Equals($Tag, [StringComparison]::OrdinalIgnoreCase)) {
        $olderTag = Invoke-NativeQuiet { git describe --tags --abbrev=0 --match 'v*' "$Tag^" }
        $olderText = "$olderTag".Trim()
        $logRange = if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($olderText)) { "$olderText..$TargetRef" } else { $TargetRef }
    } else {
        $logRange = "$prevTagText..$TargetRef"
    }
} else {
    $logRange = $TargetRef
}

$prevOut = [Console]::OutputEncoding
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
try {
    $commits = Invoke-NativeQuiet { git -c i18n.logOutputEncoding=utf-8 log $logRange --no-merges --pretty=format:'- %s (%h)' }
} finally {
    [Console]::OutputEncoding = $prevOut
}

$commitBlock = if ($commits) { ($commits -join "`r`n") } else { "- Release $Tag" }
$sizeFormatted = ([int64]$manifest.size).ToString('N0')

$notesContent = @"
## LocalModel Studio $Tag (Windows x64)

### 变更摘要
$commitBlock

---

### 发行包说明
- **安装包**：``$($manifest.package)``（``$sizeFormatted`` 字节）
- **清单文件**：``release-manifest.json``
- **SHA-256**：``$($manifest.sha256)``

> 注：本便携包仅包含管理程序、图标、内置中文 Web 界面、模型目录、模板及维护脚本，**不包含** GGUF 模型权重、``llama.cpp`` 运行时、托管实例、下载缓存或日志。

---

### 在线热更新与手动安装

**已安装用户（应用内热更新）：**
打开软件“4. 帮助与更新”页面，点击 **“检查软件更新” → “立即在线更新”**，即可自动下载、校验 SHA-256、备份旧版本并重启完成更新。

**首次安装（每用户安装，无需管理员权限）：**
``````powershell
.\tools\release\install.ps1 -PackageZip .\$($manifest.package) -ExpectedSha256 $($manifest.sha256)
``````

**命令行覆盖更新（自动备份，不触碰模型与运行时）：**
``````powershell
.\tools\release\apply-update.ps1 -PackageZip .\$($manifest.package) -ExpectedSha256 $($manifest.sha256) -InstallRoot "`$env:LOCALAPPDATA\Programs\LocalModelStudio"
``````
"@

$outFull = [IO.Path]::GetFullPath($OutputPath)
$outDir = Split-Path -Parent $outFull
if (-not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
[IO.File]::WriteAllText($outFull, $notesContent, (New-Object Text.UTF8Encoding $false))
$outFull
