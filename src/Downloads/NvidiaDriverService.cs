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
using System.Xml;

namespace LocalModelStudio.Downloads
{
    internal sealed class NvidiaDriverInfo
    {
        public string Version;
        public string DownloadUrl;
        public string FileSizeText;
        public string ReleaseDate;
    }

    internal static class NvidiaDriverService
    {
        private const string LookupXmlUrl = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3";
        private const string DriverLookupTemplate = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={0}&pfid={1}&osID=57&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&qnf=0&ctk=null&sort1=0&numberOfResults=1";
        private static readonly object CacheLock = new object();
        private static string _cachedKey;
        private static NvidiaDriverInfo _cachedInfo;
        private static DateTime _cachedAtUtc;

        public static async Task<NvidiaDriverInfo> GetLatestWhqlDriverAsync(string gpuName, CancellationToken token)
        {
            var key = (gpuName ?? "").Trim();
            lock (CacheLock)
            {
                if (_cachedInfo != null && string.Equals(_cachedKey, key, StringComparison.OrdinalIgnoreCase) && (DateTime.UtcNow - _cachedAtUtc).TotalMinutes < 30)
                {
                    return _cachedInfo;
                }
            }

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var ids = await ResolveProductIdsAsync(key, token).ConfigureAwait(false);
            var lookupUrl = string.Format(DriverLookupTemplate, ids[0], ids[1]);

            using (var http = CreateHttp(12))
            {
                var json = await http.GetStringAsync(lookupUrl).ConfigureAwait(false);
                var parsed = ParseDriverJson(json);
                if (parsed == null && (ids[0] != "112" || ids[1] != "895"))
                {
                    var fallbackJson = await http.GetStringAsync(string.Format(DriverLookupTemplate, "112", "895")).ConfigureAwait(false);
                    parsed = ParseDriverJson(fallbackJson);
                }
                if (parsed != null)
                {
                    lock (CacheLock)
                    {
                        _cachedKey = key;
                        _cachedInfo = parsed;
                        _cachedAtUtc = DateTime.UtcNow;
                    }
                }
                return parsed;
            }
        }

        public static int CompareVersions(string left, string right)
        {
            var a = ParseParts(left);
            var b = ParseParts(right);
            var count = Math.Max(a.Length, b.Length);
            for (var i = 0; i < count; i++)
            {
                var x = i < a.Length ? a[i] : 0;
                var y = i < b.Length ? b[i] : 0;
                if (x != y) return x > y ? 1 : -1;
            }
            return 0;
        }

        public static async Task<string> DownloadInstallerAsync(NvidiaDriverInfo info, Action<string, int> progress, CancellationToken token)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
                throw new InvalidOperationException("未获取到可用的 NVIDIA 官方驱动下载地址。");

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var uri = new Uri(info.DownloadUrl);
            if (uri.Scheme != Uri.UriSchemeHttps ||
                (!uri.Host.EndsWith(".nvidia.com", StringComparison.OrdinalIgnoreCase) &&
                 !uri.Host.EndsWith(".geforce.com", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Host, "nvidia.com", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("NVIDIA 驱动下载地址不在官方域名范围内：" + uri.Host);
            }
            var fileName = Path.GetFileName(uri.AbsolutePath);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "nvidia-driver-" + (info.Version ?? "latest") + ".exe";

            var dir = Path.Combine(DeploymentPaths.ProjectRoot, "downloads", "drivers");
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, fileName);

            using (var downloader = new ResumableDownloader())
            {
                var reporter = new Progress<DownloadProgress>(p => { if (progress != null) progress("下载官方驱动 " + fileName, p.Percentage); });
                await downloader.DownloadSignedInstallerAsync(uri, dest, 4, "NVIDIA", reporter, token).ConfigureAwait(false);
            }
            return dest;
        }

        private static async Task<string[]> ResolveProductIdsAsync(string gpuName, CancellationToken token)
        {
            var defaultIds = new[] { "112", "895" };
            if (string.IsNullOrWhiteSpace(gpuName)) return defaultIds;
            try
            {
                using (var http = CreateHttp(8))
                {
                    var xml = await http.GetStringAsync(LookupXmlUrl).ConfigureAwait(false);
                    var doc = new XmlDocument();
                    doc.LoadXml(xml);
                    var nodes = doc.SelectNodes("//LookupValue");
                    if (nodes == null) return defaultIds;

                    var normalizedTarget = NormalizeName(gpuName);
                    string bestPsid = null;
                    string bestPfid = null;
                    var bestScore = -1;

                    foreach (XmlNode node in nodes)
                    {
                        var nameNode = node.SelectSingleNode("Name");
                        var valNode = node.SelectSingleNode("Value");
                        var parentAttr = node.Attributes != null ? node.Attributes["ParentID"] : null;
                        if (nameNode == null || valNode == null || parentAttr == null) continue;

                        var normalizedCandidate = NormalizeName(nameNode.InnerText);
                        if (string.IsNullOrEmpty(normalizedCandidate)) continue;
                        var score = ScoreMatch(normalizedTarget, normalizedCandidate);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestPfid = valNode.InnerText.Trim();
                            bestPsid = parentAttr.Value.Trim();
                        }
                    }

                    if (bestScore > 0 && !string.IsNullOrEmpty(bestPsid) && !string.IsNullOrEmpty(bestPfid))
                    {
                        return new[] { bestPsid, bestPfid };
                    }
                }
            }
            catch { }
            return defaultIds;
        }

        private static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var s = Regex.Replace(name, @"\bNVIDIA\b|\bGeForce\b", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s.ToUpperInvariant(), @"[^A-Z0-9]+", " ").Trim();
        }

        private static int ScoreMatch(string target, string candidate)
        {
            if (string.Equals(target, candidate, StringComparison.OrdinalIgnoreCase)) return 1000;
            if (target.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0) return 500 + candidate.Length;
            if (candidate.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0) return 300 + target.Length;
            return -1;
        }

        private static NvidiaDriverInfo ParseDriverJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var root = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return null;
            var ids = root.ContainsKey("IDS") ? root["IDS"] as object[] : null;
            if (ids == null || ids.Length == 0) return null;
            var first = ids[0] as Dictionary<string, object>;
            if (first == null || !first.ContainsKey("downloadInfo")) return null;
            var info = first["downloadInfo"] as Dictionary<string, object>;
            if (info == null) return null;
            var ver = info.ContainsKey("Version") && info["Version"] != null ? Convert.ToString(info["Version"]).Trim() : "";
            var url = info.ContainsKey("DownloadURL") && info["DownloadURL"] != null ? Convert.ToString(info["DownloadURL"]).Trim() : "";
            if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(url)) return null;
            return new NvidiaDriverInfo
            {
                Version = ver,
                DownloadUrl = url,
                FileSizeText = info.ContainsKey("DownloadURLFileSize") && info["DownloadURLFileSize"] != null ? Convert.ToString(info["DownloadURLFileSize"]).Trim() : "",
                ReleaseDate = info.ContainsKey("ReleaseDateTime") && info["ReleaseDateTime"] != null ? Convert.ToString(info["ReleaseDateTime"]).Trim() : ""
            };
        }

        private static int[] ParseParts(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return new int[0];
            var matches = Regex.Matches(version, @"\d+");
            var arr = new int[matches.Count];
            for (var i = 0; i < matches.Count; i++)
            {
                int val;
                if (int.TryParse(matches[i].Value, out val)) arr[i] = val;
            }
            return arr;
        }

        private static HttpClient CreateHttp(int timeoutSeconds)
        {
            var http = new HttpClient();
            http.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            http.DefaultRequestHeaders.UserAgent.ParseAdd(LocalModelStudio.App.AppInfo.UserAgent);
            return http;
        }
    }
}
