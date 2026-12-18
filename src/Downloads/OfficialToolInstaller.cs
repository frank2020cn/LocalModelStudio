using LocalModelStudio.Deployment;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalModelStudio.Downloads
{
    internal sealed class ToolInstallResult
    {
        public string ToolName;
        public string Version;
        public string ExecutablePath;
        public string InstallDirectory;
        public string SourceUrl;
    }

    internal sealed class OfficialToolInstaller
    {
        private const string GitReleasesApi = "https://api.github.com/repos/git-for-windows/git/releases/latest";
        private const string PythonDownloadsUrl = "https://www.python.org/downloads/windows/";

        public async Task<ToolInstallResult> InstallGitAsync(Action<string, int> progress, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var targetDir = Path.Combine(DeploymentPaths.Tools, "git");
            var existingExe = Path.Combine(targetDir, "cmd", "git.exe");
            if (File.Exists(existingExe))
            {
                return new ToolInstallResult
                {
                    ToolName = "git.exe",
                    Version = ReadToolVersion(existingExe, "--version"),
                    ExecutablePath = existingExe,
                    InstallDirectory = targetDir,
                    SourceUrl = GitReleasesApi
                };
            }

            string tag = null;
            string assetName = null;
            string assetUrl = null;
            string assetSha = null;

            using (var http = CreateHttp())
            {
                var json = await http.GetStringAsync(GitReleasesApi).ConfigureAwait(false);
                var release = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.DeserializeObject(json) as Dictionary<string, object>;
                if (release == null) throw new InvalidDataException("Git for Windows 发布元数据格式无效。");
                tag = Text(release, "tag_name");
                var assets = release.ContainsKey("assets") ? release["assets"] as object[] : null;
                if (assets != null)
                {
                    foreach (var raw in assets)
                    {
                        var asset = raw as Dictionary<string, object>;
                        if (asset == null) continue;
                        var name = Text(asset, "name");
                        if (!name.StartsWith("MinGit-", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!name.EndsWith("-64-bit.zip", StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.IndexOf("busybox", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        var digest = Text(asset, "digest");
                        if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || digest.Length != 71) continue;
                        assetName = name;
                        assetUrl = Text(asset, "browser_download_url");
                        assetSha = digest.Substring(7);
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(assetUrl) || string.IsNullOrEmpty(assetSha))
            {
                throw new InvalidOperationException("未在 Git for Windows 最新正式发布中找到带 SHA-256 的 MinGit 64-bit ZIP 包。");
            }

            var cacheDir = Path.Combine(DeploymentPaths.ProjectRoot, "downloads", "tools", "git", tag);
            Directory.CreateDirectory(cacheDir);
            var archivePath = Path.Combine(cacheDir, assetName);

            using (var downloader = new ResumableDownloader())
            {
                var reporter = new Progress<DownloadProgress>(p => { if (progress != null) progress("下载 " + assetName, p.Percentage); });
                await downloader.DownloadAsync(new DownloadRequest
                {
                    Source = new Uri(assetUrl),
                    Destination = archivePath,
                    Sha256 = assetSha,
                    Segments = 4
                }, reporter, token).ConfigureAwait(false);
            }

            if (progress != null) progress("正在解压 " + assetName + "…", 95);
            Directory.CreateDirectory(DeploymentPaths.Tools);
            var staging = Path.Combine(DeploymentPaths.Tools, ".git-install-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(staging);
                OfficialRuntimeInstaller.ExtractSafely(archivePath, staging);
                var stagedExe = Path.Combine(staging, "cmd", "git.exe");
                if (!File.Exists(stagedExe)) throw new InvalidDataException("解压后的 MinGit 压缩包中未找到 cmd\\git.exe。");
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                Directory.Move(staging, targetDir);
                var ver = ReadToolVersion(existingExe, "--version");
                if (progress != null) progress("安装完成", 100);
                return new ToolInstallResult
                {
                    ToolName = "git.exe",
                    Version = ver,
                    ExecutablePath = existingExe,
                    InstallDirectory = targetDir,
                    SourceUrl = assetUrl
                };
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            }
        }

        public async Task<ToolInstallResult> InstallPythonAsync(Action<string, int> progress, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var targetDir = Path.Combine(DeploymentPaths.Tools, "python");
            var existingExe = Path.Combine(targetDir, "python.exe");
            if (File.Exists(existingExe))
            {
                return new ToolInstallResult
                {
                    ToolName = "python.exe",
                    Version = ReadToolVersion(existingExe, "--version"),
                    ExecutablePath = existingExe,
                    InstallDirectory = targetDir,
                    SourceUrl = PythonDownloadsUrl
                };
            }

            string url = null;
            string version = null;
            using (var http = CreateHttp())
            {
                var html = await http.GetStringAsync(PythonDownloadsUrl).ConfigureAwait(false);
                var match = Regex.Match(html, @"https://www\.python\.org/ftp/python/(3\.\d+\.\d+)/python-(3\.\d+\.\d+)-embed-amd64\.zip", RegexOptions.IgnoreCase);
                if (!match.Success) throw new InvalidOperationException("未在 Python 官方页面找到稳定的 Windows 64-bit embeddable ZIP 链接。");
                url = match.Value;
                version = match.Groups[1].Value;
            }

            var fileName = "python-" + version + "-embed-amd64.zip";
            var cacheDir = Path.Combine(DeploymentPaths.ProjectRoot, "downloads", "tools", "python", version);
            Directory.CreateDirectory(cacheDir);
            var archivePath = Path.Combine(cacheDir, fileName);

            using (var http = CreateHttp())
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? -1L;
                var tempDownload = archivePath + ".part";
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = new FileStream(tempDownload, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[65536];
                    int read;
                    long received = 0;
                    while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                        received += read;
                        if (progress != null && total > 0)
                        {
                            progress("下载 " + fileName, (int)Math.Min(90, received * 90L / total));
                        }
                    }
                }
                if (File.Exists(archivePath)) File.Delete(archivePath);
                File.Move(tempDownload, archivePath);
            }

            if (progress != null) progress("正在解压 " + fileName + "…", 95);
            Directory.CreateDirectory(DeploymentPaths.Tools);
            var staging = Path.Combine(DeploymentPaths.Tools, ".python-install-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(staging);
                OfficialRuntimeInstaller.ExtractSafely(archivePath, staging);
                var stagedExe = Path.Combine(staging, "python.exe");
                if (!File.Exists(stagedExe)) throw new InvalidDataException("解压后的 Python 压缩包中未找到 python.exe。");
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                Directory.Move(staging, targetDir);
                var ver = ReadToolVersion(existingExe, "--version");
                if (progress != null) progress("安装完成", 100);
                return new ToolInstallResult
                {
                    ToolName = "python.exe",
                    Version = ver,
                    ExecutablePath = existingExe,
                    InstallDirectory = targetDir,
                    SourceUrl = url
                };
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            }
        }

        private static string ReadToolVersion(string exePath, string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }))
                {
                    var output = (p.StandardOutput.ReadToEnd() + " " + p.StandardError.ReadToEnd()).Trim();
                    p.WaitForExit(3000);
                    return string.IsNullOrWhiteSpace(output) ? "已安装" : output;
                }
            }
            catch { return "已安装"; }
        }

        private static HttpClient CreateHttp()
        {
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(LocalModelStudio.App.AppInfo.UserAgent);
            return http;
        }

        private static string Text(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : "";
        }
    }
}
