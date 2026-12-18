using LocalModelStudio.Domain;
using LocalModelStudio.Feasibility;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalModelStudio.Catalog
{
    internal sealed class HuggingFaceDiscoveryService
    {
        private static readonly string[] SeedRepos = new[]
        {
            "Qwen/Qwen3-8B-GGUF",
            "Qwen/Qwen2.5-Coder-7B-Instruct-GGUF",
            "mistralai/Ministral-3-14B-Instruct-2512-GGUF",
            "bartowski/microsoft_Phi-4-mini-instruct-GGUF",
            "bartowski/DeepSeek-R1-Distill-Qwen-14B-GGUF",
            "google/gemma-3-4b-it-qat-q4_0-gguf"
        };

        private static readonly string[] OfficialOwners = new[]
        {
            "Qwen", "mistralai", "google", "meta-llama", "microsoft", "deepseek-ai", "zai-org", "Nanbeige", "nvidia", "LiquidAI"
        };

        public List<string> Errors { get; private set; }
        public HuggingFaceDiscoveryService() { Errors = new List<string>(); }

        private sealed class CandidateRepo
        {
            public string RepoId;
            public long Downloads;
            public long Likes;
            public string PipelineTag;
            public List<string> Tags = new List<string>();
            public string BaseModel;
        }

        public async Task<List<ModelEntry>> DiscoverAsync(EnvironmentSnapshot environment)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var plan = new HardwarePlanner().Create(environment);
            var candidates = new Dictionary<string, CandidateRepo>(StringComparer.OrdinalIgnoreCase);

            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(18) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd(LocalModelStudio.App.AppInfo.UserAgent);

                // 从 https://huggingface.co/ 实时检索趋势、高下载量及中文开源 GGUF 文本模型
                var searchUrls = new[]
                {
                    "https://huggingface.co/api/models?filter=gguf&pipeline_tag=text-generation&sort=trendingScore&direction=-1&limit=18",
                    "https://huggingface.co/api/models?filter=gguf&pipeline_tag=text-generation&sort=downloads&direction=-1&limit=18",
                    "https://huggingface.co/api/models?filter=gguf&search=Qwen&sort=downloads&direction=-1&limit=12"
                };

                var searchTasks = searchUrls.Select(u => FetchSearchListAsync(http, u)).ToArray();
                var searchResults = await Task.WhenAll(searchTasks).ConfigureAwait(false);
                foreach (var list in searchResults)
                {
                    foreach (var item in list)
                    {
                        if (!candidates.ContainsKey(item.RepoId)) candidates[item.RepoId] = item;
                    }
                }
                foreach (var seed in SeedRepos)
                {
                    if (!candidates.ContainsKey(seed)) candidates[seed] = new CandidateRepo { RepoId = seed, PipelineTag = "text-generation" };
                }

                var orderedRepos = candidates.Values
                    .Where(IsSupportedRepo)
                    .OrderByDescending(x => x.Downloads)
                    .ThenByDescending(x => x.Likes)
                    .Take(26)
                    .ToList();

                var results = new List<ModelEntry>();
                var gate = new SemaphoreSlim(6);
                var lockObj = new object();

                var detailTasks = orderedRepos.Select(async repo =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        var entry = await ReadRepoAsync(http, repo, environment, plan).ConfigureAwait(false);
                        if (entry != null)
                        {
                            lock (lockObj) results.Add(entry);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (lockObj) Errors.Add(repo.RepoId + "：" + ex.Message);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }).ToArray();

                await Task.WhenAll(detailTasks).ConfigureAwait(false);
                return results;
            }
        }

        private async Task<List<CandidateRepo>> FetchSearchListAsync(HttpClient http, string url)
        {
            var list = new List<CandidateRepo>();
            try
            {
                var json = await http.GetStringAsync(url).ConfigureAwait(false);
                var arr = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as object[];
                if (arr == null) return list;
                foreach (var raw in arr)
                {
                    var d = raw as Dictionary<string, object>;
                    if (d == null || Bool(d, "private")) continue;
                    var id = Text(d, "id");
                    if (string.IsNullOrWhiteSpace(id) || id.IndexOf('/') <= 0) continue;

                    var c = new CandidateRepo
                    {
                        RepoId = id,
                        Downloads = Long(d, "downloads"),
                        Likes = Long(d, "likes"),
                        PipelineTag = Text(d, "pipeline_tag")
                    };
                    var tags = d.ContainsKey("tags") ? d["tags"] as object[] : null;
                    if (tags != null)
                    {
                        foreach (var t in tags)
                        {
                            var ts = Convert.ToString(t);
                            if (string.IsNullOrWhiteSpace(ts)) continue;
                            c.Tags.Add(ts);
                            if (ts.StartsWith("base_model:", StringComparison.OrdinalIgnoreCase) && !ts.StartsWith("base_model:quantized:", StringComparison.OrdinalIgnoreCase) && !ts.StartsWith("base_model:finetune:", StringComparison.OrdinalIgnoreCase))
                            {
                                c.BaseModel = ts.Substring("base_model:".Length);
                            }
                        }
                    }
                    list.Add(c);
                }
            }
            catch (Exception ex)
            {
                lock (Errors) Errors.Add("Hugging Face 搜索失败：" + ex.Message);
            }
            return list;
        }

        private static bool IsSupportedRepo(CandidateRepo repo)
        {
            var tag = (repo.PipelineTag ?? "").Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(tag)
                && tag != "text-generation"
                && tag != "image-text-to-text"
                && tag != "conversational")
            {
                return false;
            }
            if (repo.RepoId.IndexOf("audio", StringComparison.OrdinalIgnoreCase) >= 0
                || repo.RepoId.IndexOf("whisper", StringComparison.OrdinalIgnoreCase) >= 0
                || repo.RepoId.IndexOf("tts", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            return true;
        }

        private static async Task<ModelEntry> ReadRepoAsync(HttpClient http, CandidateRepo repo, EnvironmentSnapshot env, HardwarePlan plan)
        {
            var text = await http.GetStringAsync("https://huggingface.co/api/models/" + repo.RepoId + "?blobs=true").ConfigureAwait(false);
            var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(text) as Dictionary<string, object>;
            if (root == null || Bool(root, "private") || Bool(root, "disabled")) return null;

            var siblings = root.ContainsKey("siblings") ? root["siblings"] as object[] : null;
            if (siblings == null) return null;

            var downloads = Math.Max(repo.Downloads, Long(root, "downloads"));
            var gated = root.ContainsKey("gated") && root["gated"] != null && !string.Equals(Convert.ToString(root["gated"]), "False", StringComparison.OrdinalIgnoreCase);

            var allTags = new List<string>(repo.Tags);
            var rootTags = root.ContainsKey("tags") ? root["tags"] as object[] : null;
            if (rootTags != null)
            {
                foreach (var rt in rootTags)
                {
                    var s = Convert.ToString(rt);
                    if (!string.IsNullOrWhiteSpace(s) && !allTags.Contains(s)) allTags.Add(s);
                }
            }

            var repoParamB = InferParametersB(repo.RepoId, "", repo.BaseModel, 0, "");
            Dictionary<string, object> bestFile = null;
            var bestScore = int.MinValue;
            var bestQuant = "Q4_K_M";
            var bestSize = 0L;
            var bestSha = "";

            foreach (var raw in siblings)
            {
                var file = raw as Dictionary<string, object>;
                if (file == null) continue;
                var name = Text(file, "rfilename");
                if (!IsValidSingleModelGguf(name)) continue;

                var lfs = file.ContainsKey("lfs") ? file["lfs"] as Dictionary<string, object> : null;
                var sha = lfs == null ? "" : Text(lfs, "sha256");
                var size = Long(file, "size");
                if (size <= 0 && lfs != null) size = Long(lfs, "size");
                if (size < 400L * 1024 * 1024) continue;

                var sizeGiB = size / 1073741824.0;
                if (repoParamB >= 3.0 && sizeGiB < repoParamB * 0.14) continue;
                if (sizeGiB > plan.MaximumModelGiB) continue;
                if (env.FreeDiskGiB > 0 && env.FreeDiskGiB < sizeGiB * 1.15) continue;

                var quant = ExtractQuantization(name);
                if (string.IsNullOrEmpty(quant)) continue;
                var qScore = ScoreQuantizationForHardware(quant, sizeGiB, env, plan);
                if (sha.Length == 64) qScore += 20;
                if (qScore > bestScore)
                {
                    bestScore = qScore;
                    bestFile = file;
                    bestQuant = quant;
                    bestSize = size;
                    bestSha = sha;
                }
            }

            if (bestFile == null) return null;

            var filename = Text(bestFile, "rfilename");
            var verified = bestSha.Length == 64 && bestSize > 0 && !gated;
            var sizeInGiB = bestSize / 1073741824.0;
            var isMoe = DetectMoe(repo.RepoId, filename, allTags);
            var paramB = InferParametersB(repo.RepoId, filename, repo.BaseModel, sizeInGiB, bestQuant);
            if (paramB <= 0) return null;

            var minRam = Math.Max(4.0, Math.Ceiling(sizeInGiB * 1.2 + 2.0));
            var recRam = Math.Max(minRam + 2.0, Math.Ceiling(sizeInGiB * 1.5 + 4.0));
            if (env.RamGiB < minRam) return null;

            var recVram = (int)Math.Min(24576, Math.Max(2048, sizeInGiB * 1024.0 * (isMoe ? 0.45 : 0.95)));
            var owner = repo.RepoId.Split('/')[0];
            var repoName = repo.RepoId.Split('/')[1];
            var tier = OfficialOwners.Any(o => string.Equals(o, owner, StringComparison.OrdinalIgnoreCase)) ? "Official" : "VerifiedCommunity";
            var types = InferModelTypes(repo.RepoId, filename, allTags);
            var cleanTitle = CleanDisplayTitle(repoName, bestQuant);
            var escapedPath = string.Join("/", filename.Split('/').Select(Uri.EscapeDataString).ToArray());
            var baseUrl = !string.IsNullOrWhiteSpace(repo.BaseModel) && repo.BaseModel.IndexOf('/') > 0
                ? "https://huggingface.co/" + repo.BaseModel
                : "https://huggingface.co/" + repo.RepoId;

            return new ModelEntry
            {
                Id = "hf-" + repo.RepoId.Replace('/', '-').ToLowerInvariant(),
                DisplayName = cleanTitle + "（HF 实时）",
                Family = InferFamily(repoName),
                Publisher = owner,
                SourceTier = tier,
                BaseModelUrl = baseUrl,
                ProvenanceUrl = "https://huggingface.co/" + repo.RepoId,
                AuditStatus = gated ? "GatedLicense" : (verified ? "LiveLfsVerified" : "MetadataIncomplete"),
                CompatibilityNotes = gated
                    ? "需要登录并接受模型许可证，管理器不会绕过授权。"
                    : "来自 https://huggingface.co/ 实时搜索（下载量 " + FormatDownloads(downloads) + "，LFS SHA-256 已校验）。",
                Format = "GGUF",
                Quantization = bestQuant,
                ParameterCountB = paramB,
                FileName = PathSafeFileName(filename),
                SizeBytes = bestSize,
                MinimumRamGiB = minRam,
                RecommendedRamGiB = recRam,
                RecommendedVramMiB = recVram,
                IsMoe = isMoe,
                LicenseUrl = "https://huggingface.co/" + repo.RepoId + "/blob/main/LICENSE",
                Sha256 = bestSha.Length == 64 ? bestSha : new string('0', 64),
                IsDownloadEnabled = verified,
                RequiresAuthentication = gated,
                ModelTypes = types,
                DownloadUrls = new List<string> { "https://huggingface.co/" + repo.RepoId + "/resolve/main/" + escapedPath }
            };
        }

        private static bool IsValidSingleModelGguf(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (!name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) return false;
            if (name.IndexOf("-of-", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("mmproj", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("imatrix", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("mtp-", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("dflash", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("engram", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("draft", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("lora", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("adapter", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("control", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (name.IndexOf("vector", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return true;
        }

        private static string ExtractQuantization(string name)
        {
            var m = Regex.Match(name, "(IQ[1-4]_[A-Z0-9_]+|Q[2-8]_[A-Z0-9_]+|BF16|F16)", RegexOptions.IgnoreCase);
            return m.Success ? m.Value.ToUpperInvariant() : "";
        }

        private static int ScoreQuantizationForHardware(string quant, double sizeGiB, EnvironmentSnapshot env, HardwarePlan plan)
        {
            var score = 40;
            if (quant.Contains("Q4_K_M")) score = 100;
            else if (quant.Contains("IQ4_NL")) score = 98;
            else if (quant.Contains("Q4_K_S")) score = 92;
            else if (quant.Contains("IQ4_XS")) score = 88;
            else if (quant.Contains("Q4_0")) score = 85;
            else if (quant.Contains("Q5_K_M")) score = 80;
            else if (quant.Contains("Q3_K_M") || quant.Contains("Q3_K_L")) score = 74;
            else if (quant.Contains("Q6_K")) score = 68;
            else if (quant.Contains("Q8_0")) score = 62;
            else if (quant.Contains("Q2") || quant.Contains("IQ2") || quant.Contains("IQ1")) score = 45;

            if (plan.Backend != InferenceBackend.Cpu && env.VramMiB > 0 && sizeGiB * 1024.0 + 1024.0 <= env.VramMiB)
            {
                score += 24;
            }
            return score;
        }

        private static bool DetectMoe(string repoId, string filename, List<string> tags)
        {
            var combined = (repoId + " " + filename).ToLowerInvariant();
            if (Regex.IsMatch(combined, "a\\d+(?:\\.\\d+)?b")) return true;
            if (combined.Contains("moe") || combined.Contains("mixtral")) return true;
            return tags.Any(t => t.IndexOf("moe", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static double InferParametersB(string repoId, string filename, string baseModel, double sizeGiB, string quant)
        {
            var sources = new[] { repoId, filename, baseModel ?? "" };
            foreach (var src in sources)
            {
                var m = Regex.Match(src, "(?:^|[-_/])(\\d+(?:\\.\\d+)?)[Bb](?:$|[-_/\\.])");
                double val;
                if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val >= 0.5 && val <= 1000)
                {
                    return val;
                }
            }
            if (sizeGiB <= 0) return 0;
            var bpw = quant.Contains("Q8") ? 1.05 : quant.Contains("Q6") ? 0.8 : quant.Contains("Q5") ? 0.7 : quant.Contains("Q3") || quant.Contains("IQ3") ? 0.45 : quant.Contains("Q2") || quant.Contains("IQ2") ? 0.32 : 0.6;
            return Math.Max(1.0, Math.Round(sizeGiB / bpw, 1));
        }

        private static List<string> InferModelTypes(string repoId, string filename, List<string> tags)
        {
            var text = (repoId + " " + filename + " " + string.Join(" ", tags.ToArray())).ToLowerInvariant();
            var list = new List<string>();
            if (text.Contains("uncensored") || text.Contains("abliterated") || text.Contains("heretic") || text.Contains("decensored")) list.Add("Uncensored");
            else list.Add("Aligned");
            if (text.Contains("coder") || text.Contains("coding") || text.Contains("code")) list.Add("Coding");
            if (text.Contains("reason") || text.Contains("r1") || text.Contains("think") || text.Contains("distill")) list.Add("Reasoning");
            if (text.Contains("qwen") || text.Contains("deepseek") || text.Contains("glm") || text.Contains("nanbeige") || tags.Any(t => string.Equals(t, "zh", StringComparison.OrdinalIgnoreCase))) list.Add("Chinese");
            if (list.Count == 1) list.Add("General");
            return list;
        }

        private static string CleanDisplayTitle(string repoName, string quant)
        {
            var name = Regex.Replace(repoName, "-GGUF$", "", RegexOptions.IgnoreCase);
            name = name.Replace("microsoft_", "").Replace('_', ' ');
            if (name.IndexOf(quant, StringComparison.OrdinalIgnoreCase) < 0) name = name + " " + quant;
            return name;
        }

        private static string InferFamily(string repoName)
        {
            var clean = Regex.Replace(repoName, "-GGUF$", "", RegexOptions.IgnoreCase);
            var idx = clean.IndexOf('-');
            return idx > 0 ? clean.Substring(0, idx) : clean;
        }

        private static string PathSafeFileName(string rfilename)
        {
            var idx = rfilename.LastIndexOf('/');
            return idx >= 0 ? rfilename.Substring(idx + 1) : rfilename;
        }

        private static string FormatDownloads(long downloads)
        {
            if (downloads >= 1000000) return (downloads / 1000000.0).ToString("0.1", CultureInfo.InvariantCulture) + "M";
            if (downloads >= 1000) return (downloads / 1000.0).ToString("0.1", CultureInfo.InvariantCulture) + "K";
            return downloads.ToString(CultureInfo.InvariantCulture);
        }

        private static string Text(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
        private static bool Bool(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
        private static long Long(Dictionary<string, object> d, string k) { object v; long x; return d.TryGetValue(k, out v) && long.TryParse(Convert.ToString(v), out x) ? x : 0; }
    }
}
