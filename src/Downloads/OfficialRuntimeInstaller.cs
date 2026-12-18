using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using LocalModelStudio.Feasibility;

namespace LocalModelStudio.Downloads
{
    internal sealed class RuntimeInstallResult { public string RuntimeDirectory; public string ReleaseTag; public string Backend; }
    internal sealed class RuntimeAsset { public string Name; public string Url; public string Sha256; }

    internal sealed class OfficialRuntimeInstaller
    {
        private const string ReleasesApi = "https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=20";

        public async Task<RuntimeInstallResult> InstallAsync(EnvironmentSnapshot environment, Action<string, int> update, CancellationToken token)
        {
            var backend = new HardwarePlanner().Create(environment).RuntimeBackend;
            string tag; List<RuntimeAsset> assets;
            using (var http = CreateHttp()) { var json = await http.GetStringAsync(ReleasesApi); FindAssets(json, backend, out tag, out assets); }
            var target = Path.Combine(DeploymentPaths.Runtimes, "llama-" + tag + "-" + backend);
            if (File.Exists(Path.Combine(target, "llama-server.exe"))) return new RuntimeInstallResult { RuntimeDirectory = target, ReleaseTag = tag, Backend = backend };
            if (Directory.Exists(target))
            {
                try { Directory.Delete(target, true); }
                catch { throw new InvalidDataException("运行时目标目录已存在但不完整，请人工检查：" + target); }
            }

            Directory.CreateDirectory(DeploymentPaths.Runtimes);
            var cache = Path.Combine(DeploymentPaths.ProjectRoot, "downloads", "runtimes", tag);
            Directory.CreateDirectory(cache);
            var archives = new List<string>();
            using (var downloader = new ResumableDownloader())
            {
                for (var index = 0; index < assets.Count; index++)
                {
                    var asset = assets[index]; var destination = Path.Combine(cache, asset.Name); var number = index + 1;
                    var progress = new Progress<DownloadProgress>(p => { if (update != null) update("[" + number + "/" + assets.Count + "] " + asset.Name, p.Percentage); });
                    await downloader.DownloadAsync(new DownloadRequest { Source = new Uri(asset.Url), Destination = destination, Sha256 = asset.Sha256, Segments = 4 }, progress, token);
                    archives.Add(destination);
                }
            }

            var staging = Path.Combine(DeploymentPaths.Runtimes, ".install-" + Guid.NewGuid().ToString("N"));
            var output = staging + "-output";
            try
            {
                Directory.CreateDirectory(staging); Directory.CreateDirectory(output);
                foreach (var archive in archives) ExtractSafely(archive, staging);
                foreach (var file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories))
                {
                    var destination = Path.Combine(output, Path.GetFileName(file)); File.Copy(file, destination, true);
                }
                if (!File.Exists(Path.Combine(output, "llama-server.exe"))) throw new InvalidDataException("官方压缩包中未找到 llama-server.exe。");
                File.WriteAllText(Path.Combine(output, "runtime-source.txt"), "source=https://github.com/ggml-org/llama.cpp/releases/tag/" + tag + Environment.NewLine + "backend=" + backend + Environment.NewLine + "assets=" + string.Join(",", assets.Select(x => x.Name).ToArray()), new UTF8Encoding(false));
                Directory.Move(output, target);
                return new RuntimeInstallResult { RuntimeDirectory = target, ReleaseTag = tag, Backend = backend };
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                if (Directory.Exists(output)) Directory.Delete(output, true);
            }
        }

        private static HttpClient CreateHttp()
        {
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) }; http.DefaultRequestHeaders.UserAgent.ParseAdd(LocalModelStudio.App.AppInfo.UserAgent); return http;
        }

        private static void FindAssets(string json, string backend, out string tag, out List<RuntimeAsset> selected)
        {
            var releases = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.DeserializeObject(json) as object[];
            if (releases == null) throw new InvalidDataException("GitHub 发布数据格式无效。");
            foreach (var releaseObject in releases)
            {
                var release = releaseObject as Dictionary<string, object>; if (release == null || Bool(release, "draft")) continue;
                var releaseTag = Text(release, "tag_name"); var assetObjects = release.ContainsKey("assets") ? release["assets"] as object[] : null; if (assetObjects == null) continue;
                var assets = new List<RuntimeAsset>();
                foreach (var assetObject in assetObjects)
                {
                    var asset = assetObject as Dictionary<string, object>; if (asset == null) continue; var name = Text(asset, "name");
                    var wanted = string.Equals(backend, "cuda12.4", StringComparison.OrdinalIgnoreCase)
                        ? (name.StartsWith("llama-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-bin-win-cuda-12.4-x64.zip", StringComparison.OrdinalIgnoreCase)) || string.Equals(name, "cudart-llama-bin-win-cuda-12.4-x64.zip", StringComparison.OrdinalIgnoreCase)
                        : string.Equals(backend, "vulkan", StringComparison.OrdinalIgnoreCase)
                            ? name.StartsWith("llama-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-bin-win-vulkan-x64.zip", StringComparison.OrdinalIgnoreCase)
                            : name.StartsWith("llama-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-bin-win-cpu-x64.zip", StringComparison.OrdinalIgnoreCase);
                    if (!wanted) continue; var digest = Text(asset, "digest"); if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || digest.Length != 71) continue;
                    assets.Add(new RuntimeAsset { Name = name, Url = Text(asset, "browser_download_url"), Sha256 = digest.Substring(7) });
                }
                var expected = string.Equals(backend, "cuda12.4", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                if (assets.Count == expected) { tag = releaseTag; selected = assets; return; }
            }
            throw new InvalidOperationException("最近的 llama.cpp 官方发布中没有找到带 SHA-256 的 Windows " + backend + " x64 运行时。");
        }

        private static string Text(Dictionary<string, object> value, string key) { object result; return value.TryGetValue(key, out result) && result != null ? Convert.ToString(result) : ""; }
        private static bool Bool(Dictionary<string, object> value, string key) { object result; return value.TryGetValue(key, out result) && result != null && Convert.ToBoolean(result); }

        internal static void ExtractSafely(string archive, string destination)
        {
            var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(archive)) foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; var target = Path.GetFullPath(Path.Combine(destination, entry.FullName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("压缩包包含越界路径：" + entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)); entry.ExtractToFile(target, true);
            }
        }
    }
}
