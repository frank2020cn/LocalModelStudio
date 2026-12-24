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

### 下载与校验信息
- **应用程序**：``$($manifest.package)``（``$sizeFormatted`` 字节，单文件绿色版）
- **清单文件**：``release-manifest.json``
- **SHA-256**：``$($manifest.sha256)``

> 注：发布物仅包含单个主程序文件，**不包含** GGUF 模型权重、``llama.cpp`` 运行时、托管实例、下载缓存或日志。

---

### 安装与升级方式

- **首次使用**：直接下载下方 **``$($manifest.package)``**，放到任意文件夹后双击即可运行，无需解压多个目录或配置环境。
- **在线升级**：已在使用的用户只需打开软件 **“4. 帮助与更新”** 页面，点击 **“立即在线更新”**，程序会自动下载、校验 SHA-256 并重启完成升级（不会影响已下载的模型和配置）；也可以直接下载新版 **``$($manifest.package)``** 覆盖原文件。
"@

$outFull = [IO.Path]::GetFullPath($OutputPath)
$outDir = Split-Path -Parent $outFull
if (-not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
[IO.File]::WriteAllText($outFull, $notesContent, (New-Object Text.UTF8Encoding $false))
$outFull
