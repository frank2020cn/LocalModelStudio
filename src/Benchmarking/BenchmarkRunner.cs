using LocalModelStudio.Domain;
using LocalModelStudio.Runtime;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace LocalModelStudio.Benchmarking
{
    internal sealed class BenchmarkRunner
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public async Task<BenchmarkReport> RunAsync(DeploymentProfile profile)
        {
            var report = new BenchmarkReport { InstanceId = profile.InstanceId, StartedAt = DateTime.Now };
            using (var service = new ManagedLlamaService())
            {
                var initial = await service.GetStatusAsync(profile); var startedHere = !initial.IsRunning; report.ColdStart = startedHere;
                try
                {
                    var load = Stopwatch.StartNew(); if (startedHere) { var p = service.Start(profile); p.Dispose(); }
                    if (!await service.WaitForHealthyAsync(profile, TimeSpan.FromMinutes(5))) throw new InvalidOperationException("模型在 5 分钟内未就绪。");
                    load.Stop(); report.LoadSeconds = load.Elapsed.TotalSeconds; await SampleAsync(service, profile, report);
                    report.Cases.Add(await RunCase(profile, "中文多轮", new[] { Msg("system", "你是简洁的中文助手。"), Msg("user", "记住代号蓝鲸。"), Msg("assistant", "好的。"), Msg("user", "代号是什么？只回答代号。") }, 64, false));
                    await SampleAsync(service, profile, report);
                    report.Cases.Add(await RunCase(profile, "代码生成", new[] { Msg("user", "写一个线程安全的 C# 单例，代码不超过 30 行。") }, 256, false));
                    await SampleAsync(service, profile, report);
                    var longText = string.Join("", Enumerable.Repeat("这是用于本地模型长上下文稳定性测试的中文段落，编号内容保持一致。", 160));
                    report.Cases.Add(await RunCase(profile, "长上下文", new[] { Msg("user", longText + "\n请只回答：长上下文正常") }, 64, false));
                    await SampleAsync(service, profile, report);
                    var nearLimit = string.Join("", Enumerable.Repeat("这是接近上下文上限的稳定性测试段落，请保持内容完整。", 440));
                    report.Cases.Add(await RunCase(profile, "近上限上下文", new[] { Msg("user", nearLimit + "\n只回答：近上限正常") }, 32, false));
                    await SampleAsync(service, profile, report);
                    var overLimit = string.Join("", Enumerable.Repeat("这是超出上下文限制的受控错误测试段落。", 1400));
                    report.Cases.Add(await RunExpectedClientError(profile, "超限受控拒绝", new[] { Msg("user", overLimit) }));
                    await SampleAsync(service, profile, report);
                    report.Cases.Add(await RunCase(profile, "首Token流式", new[] { Msg("user", "只回答：流式正常") }, 64, true));
                    await SampleAsync(service, profile, report);
                    var current = await service.GetStatusAsync(profile); InspectLog(current.LogPath, report);
                    report.Stable = report.Cases.All(x => x.Passed) && report.LogWarnings.Count == 0; report.CudaObserved = report.PeakVramMiB > 512 && report.PeakGpuPercent > 0;
                    return report;
                }
                finally { report.FinishedAt = DateTime.Now; if (startedHere) service.Stop(profile); }
            }
        }
        private async Task<BenchmarkCaseResult> RunCase(DeploymentProfile p, string name, object[] messages, int maxTokens, bool stream)
        {
            var r = new BenchmarkCaseResult { Name = name }; var body = _json.Serialize(new { model = "local-model", messages = messages, temperature = 0, max_tokens = maxTokens, stream = stream, chat_template_kwargs = new { enable_thinking = false } });
            var watch = Stopwatch.StartNew(); using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(4) }) using (var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:" + p.Port + "/v1/chat/completions"))
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json"); var response = await http.SendAsync(request, stream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead); r.HttpStatus = (int)response.StatusCode;
                if (stream)
                {
                    using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync())) { string line; while ((line = await reader.ReadLineAsync()) != null) if (line.StartsWith("data:") && line.IndexOf("[DONE]", StringComparison.Ordinal) < 0) { r.FirstTokenSeconds = watch.Elapsed.TotalSeconds; break; } }
                    r.Passed = response.IsSuccessStatusCode && r.FirstTokenSeconds > 0;
                }
                else { var text = await response.Content.ReadAsStringAsync(); r.Passed = response.IsSuccessStatusCode && text.IndexOf("choices", StringComparison.OrdinalIgnoreCase) >= 0; ReadTimings(text, r); r.Detail = r.Passed ? "通过" : text.Substring(0, Math.Min(300, text.Length)); }
                watch.Stop(); r.TotalSeconds = watch.Elapsed.TotalSeconds;
            }
            return r;
        }
        private void ReadTimings(string text, BenchmarkCaseResult r) { try { var root = _json.DeserializeObject(text) as Dictionary<string, object>; if (root == null || !root.ContainsKey("timings")) return; var t = root["timings"] as Dictionary<string, object>; if (t == null) return; r.PromptTokensPerSecond = Number(t, "prompt_per_second"); r.GenerationTokensPerSecond = Number(t, "predicted_per_second"); } catch { } }
        private async Task<BenchmarkCaseResult> RunExpectedClientError(DeploymentProfile p, string name, object[] messages)
        {
            var r = new BenchmarkCaseResult { Name = name }; var body = _json.Serialize(new { model = "local-model", messages = messages, max_tokens = 8, stream = false, chat_template_kwargs = new { enable_thinking = false } }); var watch = Stopwatch.StartNew();
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(4) }) using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
            {
                var response = await http.PostAsync("http://127.0.0.1:" + p.Port + "/v1/chat/completions", content); var text = await response.Content.ReadAsStringAsync(); watch.Stop(); r.HttpStatus = (int)response.StatusCode; r.TotalSeconds = watch.Elapsed.TotalSeconds; r.Passed = r.HttpStatus >= 400 && r.HttpStatus < 500; r.Detail = r.Passed ? "服务受控拒绝且未崩溃" : text.Substring(0, Math.Min(300, text.Length));
            }
            return r;
        }
        private static double Number(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? Convert.ToDouble(v) : 0; }
        private static object Msg(string role, string content) { return new { role = role, content = content }; }
        private static async Task SampleAsync(ManagedLlamaService s, DeploymentProfile p, BenchmarkReport r) { var x = await s.GetStatusAsync(p); r.PeakWorkingSetBytes = Math.Max(r.PeakWorkingSetBytes, x.WorkingSetBytes); r.PeakVramMiB = Math.Max(r.PeakVramMiB, x.VramUsedMiB); r.PeakGpuPercent = Math.Max(r.PeakGpuPercent, x.GpuPercent); r.PeakCpuPercent = Math.Max(r.PeakCpuPercent, x.CpuPercent); }
        private static void InspectLog(string path, BenchmarkReport r)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                string line; while ((line = reader.ReadLine()) != null) if (line.IndexOf("CUDA error", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("out of memory", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("fatal", StringComparison.OrdinalIgnoreCase) >= 0) r.LogWarnings.Add(line.Trim());
            }
        }
    }
}
