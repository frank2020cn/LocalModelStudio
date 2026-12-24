param(
    [string]$Version = 'auto',
    [string]$Remote = 'origin',
    [string]$Branch = 'main',
    [string]$NotesFile = '',
    [switch]$Draft,
    [switch]$Prerelease,
    [switch]$AllowDirty,
    [switch]$UpdateExisting,
    [switch]$SkipTests,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
Push-Location $root
try {
    $appInfoText = Get-Content -LiteralPath (Join-Path $root 'src\App\AppInfo.cs') -Raw -Encoding UTF8
    $verMatch = [regex]::Match($appInfoText, 'public\s+const\s+string\s+Version\s*=\s*"([^"]+)"')
    if (-not $verMatch.Success) { throw 'Cannot parse AppInfo.Version from src\App\AppInfo.cs.' }
    $sourceVersion = $verMatch.Groups[1].Value.Trim()

    if ([string]::IsNullOrWhiteSpace($Version) -or $Version.Equals('auto', [StringComparison]::OrdinalIgnoreCase)) {
        $Version = $sourceVersion
    } elseif (-not $Version.Equals($sourceVersion, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Requested Version ($Version) does not match AppInfo.Version ($sourceVersion)."
    }

    $tagName = "v$Version"
    $currentBranch = (& git rev-parse --abbrev-ref HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Failed to inspect current git branch.' }
    if (-not $AllowDirty) {
        if (-not $currentBranch.Equals($Branch, [StringComparison]::Ordinal)) {
            throw "Current branch is '$currentBranch', expected '$Branch'. Use -AllowDirty to override."
        }
        $dirty = & git status --porcelain
        if ($dirty) {
            throw "Git working tree is not clean. Commit or stash changes first (or pass -AllowDirty)."
        }
    }

    if (-not $DryRun) {
        $gh = Get-Command gh -ErrorAction SilentlyContinue
        if (-not $gh) { throw 'GitHub CLI (gh.exe) not found. Please install gh CLI first.' }
        & gh auth status | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'GitHub CLI is not authenticated. Run "gh auth login" first.' }
    }

    Write-Host "[1/6] Building LocalModel Studio v$Version..."
    & (Join-Path $root 'build.cmd')
    if ($LASTEXITCODE -ne 0) { throw "build.cmd failed with exit code $LASTEXITCODE." }

    if (-not $SkipTests) {
        Write-Host '[2/6] Running hardware matrix validation...'
        $matrixDir = Join-Path $root 'artifacts\matrix-check'
        $pMatrix = Start-Process -FilePath (Join-Path $root 'artifacts\LocalModelStudio.exe') -ArgumentList @('--validate-matrix', $matrixDir) -Wait -PassThru
        if ($pMatrix.ExitCode -ne 0) { throw "Hardware matrix validation failed with exit code $($pMatrix.ExitCode)." }

        Write-Host '[3/6] Running download resume & SHA-256 test...'
        & (Join-Path $root 'tests\run-download-test.ps1') | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Download test failed with exit code $LASTEXITCODE." }

        Write-Host '[4/6] Running release install/update/rollback test...'
        $releaseTest = & (Join-Path $root 'tests\run-release-test.ps1') -Version $Version
        if ($LASTEXITCODE -ne 0 -or $releaseTest.Result -ne 'PASS') { throw 'Release test did not pass.' }
    } else {
        Write-Host '[2-4/6] Skipping tests (-SkipTests).'
    }

    Write-Host '[5/6] Packaging final release artifacts...'
    $releaseDir = Join-Path $root 'artifacts\release'
    & (Join-Path $PSScriptRoot 'package-release.ps1') -Version $Version -OutputDirectory $releaseDir | Out-Null
    $manifestPath = Join-Path $releaseDir 'release-manifest.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $packagePath = Join-Path $releaseDir $manifest.package
    if (-not (Test-Path -LiteralPath $packagePath -PathType Leaf)) { throw "Package not found: $packagePath" }

    function Invoke-NativeQuiet([scriptblock]$Action) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try { & $Action 2>$null } finally { $ErrorActionPreference = $prevEap }
    }

    $generatedNotes = Join-Path $releaseDir ("release-notes-$Version.md")
    if ([string]::IsNullOrWhiteSpace($NotesFile)) {
        $NotesFile = & (Join-Path $PSScriptRoot 'generate-release-notes.ps1') -Tag $tagName -ManifestPath $manifestPath -OutputPath $generatedNotes -TargetRef 'HEAD'
    } else {
        $NotesFile = [IO.Path]::GetFullPath($NotesFile)
        if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) { throw "Notes file not found: $NotesFile" }
    }

    if ($DryRun) {
        Write-Host '[6/6] DryRun mode: skipping git tag, git push, and gh release create.'
        [pscustomobject]@{
            DryRun = $true
            Tag = $tagName
            Branch = $currentBranch
            Commit = (& git rev-parse --short HEAD).Trim()
            Package = $packagePath
            Manifest = $manifestPath
            Sha256 = $manifest.sha256
            Size = $manifest.size
            NotesFile = $NotesFile
        }
        return
    }

    Write-Host "[6/6] Tagging $tagName, pushing to $Remote, and publishing GitHub Release..."
    $headSha = (& git rev-parse HEAD).Trim()
    $existingTag = "$(git tag -l $tagName)".Trim()
    $forcePushTag = $false
    if (-not [string]::IsNullOrWhiteSpace($existingTag)) {
        $existingTagSha = (& git rev-list -n 1 $tagName).Trim()
        if (-not $existingTagSha.Equals($headSha, [StringComparison]::OrdinalIgnoreCase)) {
            if (-not $UpdateExisting) {
                throw "Tag $tagName already exists at $existingTagSha, not HEAD ($headSha). Pass -UpdateExisting to move tag and overwrite release."
            }
            & git tag -fa $tagName -m "Release $tagName"
            if ($LASTEXITCODE -ne 0) { throw "Failed to update tag $tagName." }
            $forcePushTag = $true
        }
    } else {
        & git tag -a $tagName -m "Release $tagName"
        if ($LASTEXITCODE -ne 0) { throw "Failed to create tag $tagName." }
    }

    & git push $Remote $currentBranch
    if ($LASTEXITCODE -ne 0) { throw "Failed to push branch $currentBranch to $Remote." }
    if ($forcePushTag) {
        & git push --force $Remote $tagName
    } else {
        & git push $Remote $tagName
    }
    if ($LASTEXITCODE -ne 0) { throw "Failed to push tag $tagName to $Remote." }

    Invoke-NativeQuiet { gh release view $tagName 1>$null } | Out-Null
    $releaseExists = ($LASTEXITCODE -eq 0)
    if ($releaseExists) {
        if (-not $UpdateExisting) {
            throw "GitHub Release $tagName already exists. Pass -UpdateExisting to replace assets and notes."
        }
        & gh release upload $tagName $packagePath $manifestPath --clobber
        if ($LASTEXITCODE -ne 0) { throw 'Failed to upload assets to existing GitHub Release.' }
        $editArgs = @('release', 'edit', $tagName, '--title', "LocalModel Studio $tagName", '--notes-file', $NotesFile)
        if ($Draft) { $editArgs += '--draft' } else { $editArgs += '--draft=false' }
        if ($Prerelease) { $editArgs += '--prerelease' } else { $editArgs += '--prerelease=false' }
        & gh @editArgs
        if ($LASTEXITCODE -ne 0) { throw 'Failed to update existing GitHub Release metadata.' }
    } else {
        $createArgs = @('release', 'create', $tagName, $packagePath, $manifestPath, '--title', "LocalModel Studio $tagName", '--notes-file', $NotesFile)
        if ($Draft) { $createArgs += '--draft' }
        if ($Prerelease) { $createArgs += '--prerelease' }
        & gh @createArgs
        if ($LASTEXITCODE -ne 0) { throw 'Failed to create GitHub Release.' }
    }

    $releaseUrl = (& gh release view $tagName --json url --jq '.url').Trim()
    [pscustomobject]@{
        Published = $true
        Tag = $tagName
        Url = $releaseUrl
        Package = $manifest.package
        Sha256 = $manifest.sha256
        Size = $manifest.size
    }
} finally {
    Pop-Location
}
