using LocalModelStudio.App;
using LocalModelStudio.Downloads;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalModelStudio.Updates
{
    internal sealed class AppUpdateSettings
    {
        public bool AutoCheckOnStartup { get; set; }
        public string GitHubRepoUrl { get; set; }

        public AppUpdateSettings()
        {
            AutoCheckOnStartup = true;
            GitHubRepoUrl = AppInfo.DefaultGitHubUrl;
        }
    }

    internal sealed class AppUpdateCheckResult
    {
        public string CurrentVersion { get; set; }
        public string RepositorySlug { get; set; }
        public string ReleaseTag { get; set; }
        public string LatestVersion { get; set; }
        public bool HasUpdate { get; set; }
        public bool CanAutoUpdate { get; set; }
        public string HtmlUrl { get; set; }
        public string PublishedAt { get; set; }
        public string ReleaseNotes { get; set; }
        public string PackageFileName { get; set; }
        public string PackageDownloadUrl { get; set; }
        public long PackageSizeBytes { get; set; }
        public string PackageSha256 { get; set; }
        public string ManifestDownloadUrl { get; set; }
        public string Summary { get; set; }
    }

    internal sealed class StartupUpdateNotice
    {
        public bool HasNotice { get; set; }
        public bool Succeeded { get; set; }
        public string Message { get; set; }
    }

    internal sealed class PendingUpdateMarker
    {
        public string PreviousVersion { get; set; }
        public string TargetVersion { get; set; }
        public string InstallRoot { get; set; }
        public string ExecutablePath { get; set; }
        public string CreatedAtUtc { get; set; }
    }

    internal static class AppUpdateService
    {
        private static readonly string AppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LocalModelStudio");
        private static readonly string RepoSettingsPath = Path.Combine(AppDataDir, "github-repo.txt");
        private static readonly string UpdateSettingsPath = Path.Combine(AppDataDir, "update-settings.json");
        private static readonly string UpdatesRoot = Path.Combine(AppDataDir, "updates");
        private static readonly string PendingMarkerPath = Path.Combine(UpdatesRoot, "pending-update.json");
        private static readonly string ErrorMarkerPath = Path.Combine(UpdatesRoot, "last-update-error.txt");

        public static AppUpdateSettings LoadSettings()
        {
            var settings = new AppUpdateSettings
            {
                GitHubRepoUrl = LoadRepoUrl()
            };
            try
            {
                if (File.Exists(UpdateSettingsPath))
                {
                    var raw = File.ReadAllText(UpdateSettingsPath, Encoding.UTF8);
                    var parsed = new JavaScriptSerializer().Deserialize<AppUpdateSettings>(raw);
                    if (parsed != null)
                    {
                        settings.AutoCheckOnStartup = parsed.AutoCheckOnStartup;
                        if (!string.IsNullOrWhiteSpace(parsed.GitHubRepoUrl))
                            settings.GitHubRepoUrl = NormalizeRepoUrl(parsed.GitHubRepoUrl);
                    }
                }
            }
            catch { }
            return settings;
        }

        public static void SaveSettings(AppUpdateSettings settings)
        {
            if (settings == null) return;
            var repo = NormalizeRepoUrl(settings.GitHubRepoUrl);
            SaveRepoUrl(repo);
            try
            {
                Directory.CreateDirectory(AppDataDir);
                var payload = new AppUpdateSettings
                {
                    AutoCheckOnStartup = settings.AutoCheckOnStartup,
                    GitHubRepoUrl = repo
                };
                File.WriteAllText(UpdateSettingsPath, new JavaScriptSerializer().Serialize(payload), new UTF8Encoding(false));
            }
            catch { }
        }

        public static string LoadRepoUrl()
        {
            try
            {
                if (File.Exists(RepoSettingsPath))
                {
                    var text = File.ReadAllText(RepoSettingsPath, Encoding.UTF8).Trim();
                    if (!string.IsNullOrWhiteSpace(text) &&
                        !string.Equals(text, "https://github.com/LocalModelStudio/LocalModelStudio", StringComparison.OrdinalIgnoreCase))
                    {
                        return text;
                    }
                }
            }
            catch { }
            return AppInfo.DefaultGitHubUrl;
        }

        public static string SaveRepoUrl(string candidate)
        {
            var raw = NormalizeRepoUrl(candidate);
            try
            {
                Directory.CreateDirectory(AppDataDir);
                File.WriteAllText(RepoSettingsPath, raw, new UTF8Encoding(false));
            }
            catch { }
            return raw;
        }

        public static string NormalizeRepoUrl(string candidate)
        {
            return string.IsNullOrWhiteSpace(candidate) ? AppInfo.DefaultGitHubUrl : candidate.Trim();
        }

        public static string ExtractGitHubSlug(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return null;
            if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return null;
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts.Length < 2) return null;
            var repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
                ? parts[1].Substring(0, parts[1].Length - 4)
                : parts[1];
            return string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(repo)
                ? null
                : parts[0] + "/" + repo;
        }

        public static int CompareSemanticVersions(string remoteTag, string currentVersion)
        {
            var rParts = ParseVersionNumbers(remoteTag);
            var cParts = ParseVersionNumbers(currentVersion);
            for (var i = 0; i < Math.Max(rParts.Length, cParts.Length); i++)
            {
                var rv = i < rParts.Length ? rParts[i] : 0;
                var cv = i < cParts.Length ? cParts[i] : 0;
                if (rv != cv) return rv.CompareTo(cv);
            }
            return 0;
        }

        public static async Task<AppUpdateCheckResult> CheckLatestAsync(string repoUrl, CancellationToken token)
        {
            var slug = ExtractGitHubSlug(NormalizeRepoUrl(repoUrl));
            if (string.IsNullOrWhiteSpace(slug))
                throw new InvalidOperationException("GitHub 仓库地址无效，请输入类似 https://github.com/owner/repo 的地址。");

            var release = await FetchLatestGitHubReleaseJsonAsync(slug, token).ConfigureAwait(false);
            if (release == null)
                throw new InvalidDataException("GitHub Release 接口返回数据无效。");

            var tag = GetString(release, "tag_name");
            var htmlUrl = GetString(release, "html_url");
            var publishedAt = GetString(release, "published_at");
            var body = GetString(release, "body");
            var latestVersion = tag.Trim().TrimStart('v', 'V');

            var result = new AppUpdateCheckResult
            {
                CurrentVersion = AppInfo.Version,
                RepositorySlug = slug,
                ReleaseTag = tag,
                LatestVersion = latestVersion,
                HasUpdate = CompareSemanticVersions(tag, AppInfo.Version) > 0,
                HtmlUrl = string.IsNullOrWhiteSpace(htmlUrl) ? "https://github.com/" + slug + "/releases" : htmlUrl,
                PublishedAt = publishedAt,
                ReleaseNotes = body
            };

            string assetDigestSha = null;
            var hasExeAsset = false;
            var assets = release.ContainsKey("assets") ? release["assets"] as object[] : null;
            if (assets != null)
            {
                foreach (var obj in assets)
                {
                    var asset = obj as Dictionary<string, object>;
                    if (asset == null) continue;
                    var name = GetString(asset, "name");
                    var url = GetString(asset, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                    if (string.Equals(name, "release-manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        result.ManifestDownloadUrl = url;
                    }
                    else if (IsSingleExecutableAsset(name))
                    {
                        if (!hasExeAsset || string.Equals(name, "LocalModelStudio.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            hasExeAsset = true;
                            result.PackageFileName = name;
                            result.PackageDownloadUrl = url;
                            result.PackageSizeBytes = GetLong(asset, "size");
                            var digest = GetString(asset, "digest");
                            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 71)
                                assetDigestSha = digest.Substring(7).ToLowerInvariant();
                        }
                    }
                    else if (!hasExeAsset && IsWindowsReleaseZip(name))
                    {
                        if (string.IsNullOrEmpty(result.PackageDownloadUrl) ||
                            name.StartsWith("LocalModelStudio-", StringComparison.OrdinalIgnoreCase))
                        {
                            result.PackageFileName = name;
                            result.PackageDownloadUrl = url;
                            result.PackageSizeBytes = GetLong(asset, "size");
                            var digest = GetString(asset, "digest");
                            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 71)
                                assetDigestSha = digest.Substring(7).ToLowerInvariant();
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(result.ManifestDownloadUrl))
            {
                try
                {
                    var manifestJson = await DownloadStringAsync(result.ManifestDownloadUrl, token).ConfigureAwait(false);
                    manifestJson = (manifestJson ?? "").TrimStart('\uFEFF').Trim();
                    var manifest = new JavaScriptSerializer().DeserializeObject(manifestJson) as Dictionary<string, object>;
                    if (manifest != null)
                    {
                        var mfSha = GetString(manifest, "sha256").Trim().ToLowerInvariant();
                        var mfPkg = GetString(manifest, "package").Trim();
                        var mfSize = GetLong(manifest, "size");
                        if (IsValidSha256(mfSha))
                        {
                            if (!string.IsNullOrEmpty(assetDigestSha) && !string.Equals(assetDigestSha, mfSha, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("Release 清单与 GitHub 资产 SHA-256 不一致，已拒绝自动更新。");
                            result.PackageSha256 = mfSha;
                        }
                        if (mfSize > 0 && result.PackageSizeBytes <= 0)
                            result.PackageSizeBytes = mfSize;
                        if (!string.IsNullOrWhiteSpace(mfPkg) && string.IsNullOrWhiteSpace(result.PackageFileName))
                            result.PackageFileName = mfPkg;
                    }
                }
                catch (InvalidDataException) { throw; }
                catch { }
            }

            if (string.IsNullOrEmpty(result.PackageSha256) && IsValidSha256(assetDigestSha))
                result.PackageSha256 = assetDigestSha;

            result.CanAutoUpdate =
                !string.IsNullOrWhiteSpace(result.PackageDownloadUrl) &&
                IsValidSha256(result.PackageSha256);

            if (result.HasUpdate)
            {
                result.Summary = result.CanAutoUpdate
                    ? "发现新版本 " + result.ReleaseTag + "（当前 v" + AppInfo.Version + "），支持一键在线热更新。"
                    : "发现新版本 " + result.ReleaseTag + "（当前 v" + AppInfo.Version + "），但该发布未包含带 SHA-256 的 Windows 安装包，请打开 Release 页面手动下载。";
            }
            else
            {
                result.Summary = "当前版本 v" + AppInfo.Version + " 已是最新（远程最新：" + (string.IsNullOrWhiteSpace(tag) ? "未知" : tag) + "）。";
            }

            return result;
        }

        public static async Task<string> DownloadPackageAsync(
            AppUpdateCheckResult release,
            IProgress<DownloadProgress> progress,
            CancellationToken token)
        {
            if (release == null || !release.CanAutoUpdate)
                throw new InvalidOperationException("当前 Release 不支持自动校验更新（缺少安装包直链或 SHA-256）。");

            var uri = new Uri(release.PackageDownloadUrl);
            if (uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("在线更新仅支持 HTTPS 下载地址。");

            var versionFolder = Regex.Replace(string.IsNullOrWhiteSpace(release.LatestVersion) ? "latest" : release.LatestVersion, @"[^0-9A-Za-z._-]", "_");
            var targetDir = Path.Combine(UpdatesRoot, versionFolder);
            Directory.CreateDirectory(targetDir);
            var fileName = string.IsNullOrWhiteSpace(release.PackageFileName)
                ? "LocalModelStudio-" + versionFolder + "-win-x64.zip"
                : Path.GetFileName(release.PackageFileName);
            var destination = Path.Combine(targetDir, fileName);

            using (var downloader = new ResumableDownloader())
            {
                await downloader.DownloadAsync(new DownloadRequest
                {
                    Source = uri,
                    Destination = destination,
                    Sha256 = release.PackageSha256,
                    Segments = 4
                }, progress, token).ConfigureAwait(false);
            }

            await HashVerifier.VerifyAsync(destination, release.PackageSha256, token).ConfigureAwait(false);
            return destination;
        }

        public static void StageAndLaunchHotUpdate(AppUpdateCheckResult release, string downloadedPackagePath)
        {
            if (release == null) throw new ArgumentNullException("release");
            if (string.IsNullOrWhiteSpace(downloadedPackagePath) || !File.Exists(downloadedPackagePath))
                throw new FileNotFoundException("更新包文件不存在。", downloadedPackagePath);
            if (!IsValidSha256(release.PackageSha256))
                throw new InvalidDataException("更新包 SHA-256 无效。");

            var currentExe = Path.GetFullPath(typeof(AppUpdateService).Assembly.Location);
            var exeDir = Path.GetDirectoryName(currentExe);
            var isStandardLayout = string.Equals(Path.GetFileName(exeDir), "artifacts", StringComparison.OrdinalIgnoreCase);
            var installRoot = isStandardLayout ? Directory.GetParent(exeDir).FullName : exeDir;
            var isDirectExe = downloadedPackagePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

            Directory.CreateDirectory(UpdatesRoot);
            if (File.Exists(ErrorMarkerPath)) File.Delete(ErrorMarkerPath);

            var applyScript = "";
            if (!isDirectExe)
            {
                var scriptsDir = Path.Combine(UpdatesRoot, "scripts");
                if (Directory.Exists(scriptsDir)) Directory.Delete(scriptsDir, true);
                Directory.CreateDirectory(scriptsDir);

                ExtractReleaseScripts(downloadedPackagePath, scriptsDir);
                applyScript = Path.Combine(scriptsDir, "apply-update.ps1");
                if (!File.Exists(applyScript))
                {
                    var localApply = Path.Combine(installRoot, "tools", "release", "apply-update.ps1");
                    if (File.Exists(localApply))
                    {
                        File.Copy(localApply, applyScript, true);
                        var localRollback = Path.Combine(installRoot, "tools", "release", "rollback.ps1");
                        if (File.Exists(localRollback)) File.Copy(localRollback, Path.Combine(scriptsDir, "rollback.ps1"), true);
                    }
                }
            }

            var marker = new PendingUpdateMarker
            {
                PreviousVersion = AppInfo.Version,
                TargetVersion = string.IsNullOrWhiteSpace(release.LatestVersion) ? release.ReleaseTag : release.LatestVersion,
                InstallRoot = installRoot,
                ExecutablePath = currentExe,
                CreatedAtUtc = DateTime.UtcNow.ToString("O")
            };
            File.WriteAllText(PendingMarkerPath, new JavaScriptSerializer().Serialize(marker), new UTF8Encoding(false));

            var runnerPath = Path.Combine(UpdatesRoot, "run-hot-update.ps1");
            var runnerContent = BuildHotUpdateRunnerScript(
                Process.GetCurrentProcess().Id,
                downloadedPackagePath,
                release.PackageSha256,
                installRoot,
                currentExe,
                isStandardLayout,
                isDirectExe,
                applyScript,
                ErrorMarkerPath);
            File.WriteAllText(runnerPath, runnerContent, new UTF8Encoding(true));

            var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(ps)) ps = "powershell.exe";

            Process.Start(new ProcessStartInfo
            {
                FileName = ps,
                Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + runnerPath + "\"",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        public static StartupUpdateNotice ConsumeStartupUpdateStatus()
        {
            var notice = new StartupUpdateNotice();
            try
            {
                if (File.Exists(ErrorMarkerPath))
                {
                    var error = File.ReadAllText(ErrorMarkerPath, Encoding.UTF8).Trim();
                    try { File.Delete(ErrorMarkerPath); } catch { }
                    try { if (File.Exists(PendingMarkerPath)) File.Delete(PendingMarkerPath); } catch { }
                    notice.HasNotice = true;
                    notice.Succeeded = false;
                    notice.Message = "在线更新未能完成（已保持或自动回滚原版本）：" + error;
                    return notice;
                }

                if (File.Exists(PendingMarkerPath))
                {
                    var json = File.ReadAllText(PendingMarkerPath, Encoding.UTF8);
                    var marker = new JavaScriptSerializer().Deserialize<PendingUpdateMarker>(json);
                    try { File.Delete(PendingMarkerPath); } catch { }
                    if (marker != null && CompareSemanticVersions(AppInfo.Version, marker.TargetVersion) >= 0)
                    {
                        notice.HasNotice = true;
                        notice.Succeeded = true;
                        notice.Message = "已完成在线热更新：v" + marker.PreviousVersion + " → v" + AppInfo.Version + "（旧版本已自动备份）。";
                        return notice;
                    }
                }
            }
            catch { }
            return notice;
        }

        private static string BuildHotUpdateRunnerScript(
            int parentPid,
            string packagePath,
            string expectedSha256,
            string installRoot,
            string currentExe,
            bool isStandardLayout,
            bool isDirectExe,
            string applyScript,
            string errorMarkerPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$parentPid = " + parentPid);
            sb.AppendLine("$packagePath = '" + Ps(packagePath) + "'");
            sb.AppendLine("$expectedSha256 = '" + Ps(expectedSha256) + "'");
            sb.AppendLine("$installRoot = '" + Ps(installRoot) + "'");
            sb.AppendLine("$currentExe = '" + Ps(currentExe) + "'");
            sb.AppendLine("$isStandard = " + (isStandardLayout ? "$true" : "$false"));
            sb.AppendLine("$isDirectExe = " + (isDirectExe ? "$true" : "$false"));
            sb.AppendLine("$applyScript = '" + Ps(applyScript) + "'");
            sb.AppendLine("$errorMarker = '" + Ps(errorMarkerPath) + "'");
            sb.AppendLine();
            sb.AppendLine("$deadline = [DateTime]::UtcNow.AddSeconds(25)");
            sb.AppendLine("while ([DateTime]::UtcNow -lt $deadline) {");
            sb.AppendLine("    $proc = Get-Process -Id $parentPid -ErrorAction SilentlyContinue");
            sb.AppendLine("    if (-not $proc) { break }");
            sb.AppendLine("    Start-Sleep -Milliseconds 200");
            sb.AppendLine("}");
            sb.AppendLine("if (Get-Process -Id $parentPid -ErrorAction SilentlyContinue) {");
            sb.AppendLine("    Set-Content -LiteralPath $errorMarker -Value '主程序未在规定时间内退出，已取消替换。' -Encoding UTF8");
            sb.AppendLine("    exit 1");
            sb.AppendLine("}");
            sb.AppendLine("Start-Sleep -Milliseconds 350");
            sb.AppendLine();
            sb.AppendLine("try {");
            sb.AppendLine("    if ($isDirectExe) {");
            sb.AppendLine("        $actual = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash");
            sb.AppendLine("        if (-not $actual.Equals($expectedSha256, [StringComparison]::OrdinalIgnoreCase)) { throw '更新包 SHA-256 校验失败。' }");
            sb.AppendLine("        $hdr = [IO.File]::ReadAllBytes($packagePath)");
            sb.AppendLine("        if ($hdr.Length -lt 2 -or $hdr[0] -ne 0x4D -or $hdr[1] -ne 0x5A) { throw '更新包不是有效的 Windows 可执行文件。' }");
            sb.AppendLine("        $backupDir = Join-Path $installRoot ('backups\\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))");
            sb.AppendLine("        $relExe = if ($isStandard) { 'artifacts\\LocalModelStudio.exe' } else { 'LocalModelStudio.exe' }");
            sb.AppendLine("        $backupExe = Join-Path $backupDir $relExe");
            sb.AppendLine("        try {");
            sb.AppendLine("            if (Test-Path -LiteralPath $currentExe -PathType Leaf) {");
            sb.AppendLine("                New-Item -ItemType Directory -Path (Split-Path -Parent $backupExe) -Force | Out-Null");
            sb.AppendLine("                Copy-Item -LiteralPath $currentExe -Destination $backupExe -Force");
            sb.AppendLine("                Set-Content -LiteralPath (Join-Path $backupDir 'backup.complete') -Value 'ok' -Encoding ASCII");
            sb.AppendLine("            }");
            sb.AppendLine("            Copy-Item -LiteralPath $packagePath -Destination $currentExe -Force");
            sb.AppendLine("            Set-Content -LiteralPath (Join-Path $installRoot 'install.complete') -Value $actual.ToLowerInvariant() -Encoding ASCII");
            sb.AppendLine("            $launchExe = $currentExe");
            sb.AppendLine("        } catch {");
            sb.AppendLine("            if (Test-Path -LiteralPath $backupExe -PathType Leaf) { Copy-Item -LiteralPath $backupExe -Destination $currentExe -Force }");
            sb.AppendLine("            throw");
            sb.AppendLine("        }");
            sb.AppendLine("    } elseif ($isStandard -and (Test-Path -LiteralPath $applyScript -PathType Leaf)) {");
            sb.AppendLine("        & $applyScript -PackagePath $packagePath -ExpectedSha256 $expectedSha256 -InstallRoot $installRoot | Out-Null");
            sb.AppendLine("        $launchExe = Join-Path $installRoot 'artifacts\\LocalModelStudio.exe'");
            sb.AppendLine("    } else {");
            sb.AppendLine("        $actual = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash");
            sb.AppendLine("        if (-not $actual.Equals($expectedSha256, [StringComparison]::OrdinalIgnoreCase)) { throw '更新包 SHA-256 校验失败。' }");
            sb.AppendLine("        $stage = Join-Path $env:TEMP ('lms-hotupdate-' + [Guid]::NewGuid().ToString('N'))");
            sb.AppendLine("        $backupExe = $currentExe + '.bak'");
            sb.AppendLine("        try {");
            sb.AppendLine("            Expand-Archive -LiteralPath $packagePath -DestinationPath $stage -Force");
            sb.AppendLine("            $newExe = Join-Path $stage 'artifacts\\LocalModelStudio.exe'");
            sb.AppendLine("            if (-not (Test-Path -LiteralPath $newExe -PathType Leaf)) { throw '更新包中缺少 LocalModelStudio.exe。' }");
            sb.AppendLine("            if (Test-Path -LiteralPath $currentExe -PathType Leaf) { Copy-Item -LiteralPath $currentExe -Destination $backupExe -Force }");
            sb.AppendLine("            Copy-Item -LiteralPath $newExe -Destination $currentExe -Force");
            sb.AppendLine("            foreach ($dirName in @('assets','catalogs','templates','tools')) {");
            sb.AppendLine("                $src = Join-Path $stage $dirName");
            sb.AppendLine("                if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $installRoot -Recurse -Force }");
            sb.AppendLine("            }");
            sb.AppendLine("            $launchExe = $currentExe");
            sb.AppendLine("        } catch {");
            sb.AppendLine("            if (Test-Path -LiteralPath $backupExe -PathType Leaf) { Copy-Item -LiteralPath $backupExe -Destination $currentExe -Force }");
            sb.AppendLine("            throw");
            sb.AppendLine("        } finally {");
            sb.AppendLine("            if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("    if (-not (Test-Path -LiteralPath $launchExe -PathType Leaf)) { $launchExe = $currentExe }");
            sb.AppendLine("    Start-Process -FilePath $launchExe -WorkingDirectory $installRoot | Out-Null");
            sb.AppendLine("} catch {");
            sb.AppendLine("    Set-Content -LiteralPath $errorMarker -Value $_.Exception.Message -Encoding UTF8");
            sb.AppendLine("    if (Test-Path -LiteralPath $currentExe -PathType Leaf) { Start-Process -FilePath $currentExe -WorkingDirectory $installRoot | Out-Null }");
            sb.AppendLine("    exit 1");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void ExtractReleaseScripts(string zipPath, string destinationDir)
        {
            var destRoot = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var normalized = entry.FullName.Replace('/', '\\');
                    if (!normalized.StartsWith(@"tools\release\", StringComparison.OrdinalIgnoreCase)) continue;
                    var target = Path.GetFullPath(Path.Combine(destinationDir, entry.Name));
                    if (!target.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新包脚本路径越界：" + entry.FullName);
                    entry.ExtractToFile(target, true);
                }
            }
        }

        private static async Task<Dictionary<string, object>> FetchLatestGitHubReleaseJsonAsync(string repoSlug, CancellationToken token)
        {
            using (var http = CreateHttp(15))
            using (var response = await http.GetAsync("https://api.github.com/repos/" + repoSlug + "/releases/latest", token).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException("仓库 " + repoSlug + " 暂无已发布的正式 Release。");
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(json) as Dictionary<string, object>;
            }
        }

        private static async Task<string> DownloadStringAsync(string url, CancellationToken token)
        {
            using (var http = CreateHttp(15))
            using (var response = await http.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        private static HttpClient CreateHttp(int timeoutSeconds)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
            http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            return http;
        }

        private static bool IsSingleExecutableAsset(string name)
        {
            return string.Equals(name, "LocalModelStudio.exe", StringComparison.OrdinalIgnoreCase) ||
                   (name.EndsWith("-win-x64.exe", StringComparison.OrdinalIgnoreCase) &&
                    name.IndexOf("LocalModelStudio", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool IsWindowsReleaseZip(string name)
        {
            return name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) &&
                   name.IndexOf("LocalModelStudio", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsValidSha256(string sha256)
        {
            return !string.IsNullOrWhiteSpace(sha256) && Regex.IsMatch(sha256.Trim(), "^[0-9a-fA-F]{64}$");
        }

        private static int[] ParseVersionNumbers(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return new[] { 0 };
            var clean = value.Trim().TrimStart('v', 'V');
            var dash = clean.IndexOf('-');
            if (dash >= 0) clean = clean.Substring(0, dash);
            var tokens = clean.Split('.');
            var list = new List<int>();
            foreach (var t in tokens)
            {
                int n;
                if (int.TryParse(t, out n)) list.Add(n);
            }
            return list.Count == 0 ? new[] { 0 } : list.ToArray();
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            return dict != null && dict.TryGetValue(key, out val) && val != null ? Convert.ToString(val) : "";
        }

        private static long GetLong(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return 0;
            try { return Convert.ToInt64(val); }
            catch { return 0; }
        }

        private static string Ps(string value)
        {
            return (value ?? "").Replace("'", "''");
        }
    }
}
