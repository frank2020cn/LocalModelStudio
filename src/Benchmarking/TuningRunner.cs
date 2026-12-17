using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using LocalModelStudio.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalModelStudio.Benchmarking
{
    internal sealed class TuningRunner
    {
        public async Task<TuningReport> RunAsync(DeploymentProfile source)
        {
            var result = new TuningReport { InstanceId = source.InstanceId };
            var isCudaBackend = string.Equals(source.Backend, "cuda", StringComparison.OrdinalIgnoreCase);

            var candidatesToRun = new List<DeploymentProfile>();
            if (source.IsMoe)
            {
                var values = new List<int> { source.CpuMoeLayers };
                if (source.CpuMoeLayers >= 4) values.Add(source.CpuMoeLayers - 4);
                foreach (var value in values.Distinct())
                {
                    var p = Clone(source);
                    p.CpuMoeLayers = value;
                    p.InstanceId = source.InstanceId + "-tune-ncmoe-" + value;
                    candidatesToRun.Add(p);
                }
            }
            else
            {
                var threadCandidates = new List<int> { Math.Max(1, source.Threads) };
                if (string.Equals(source.Backend, "cpu", StringComparison.OrdinalIgnoreCase) || source.GpuLayers == 0)
                {
                    var logical = Math.Max(2, Environment.ProcessorCount);
                    var half = Math.Max(2, logical / 2);
                    var mid = Math.Max(2, Math.Min(12, logical - 2));
                    if (!threadCandidates.Contains(half)) threadCandidates.Add(half);
                    if (!threadCandidates.Contains(mid)) threadCandidates.Add(mid);
                }
                foreach (var tc in threadCandidates.Distinct().Take(3))
                {
                    var p = Clone(source);
                    p.Threads = tc;
                    p.InstanceId = source.InstanceId + "-tune-t-" + tc;
                    candidatesToRun.Add(p);
                }
            }

            var wasRunning = false;
            using (var manager = new ManagedLlamaService())
            {
                wasRunning = manager.IsRunning(source);
                if (wasRunning)
                {
                    await Task.Run(() => manager.Stop(source)).ConfigureAwait(false);
                    await Task.Delay(600).ConfigureAwait(false);
                }
            }

            Exception tuningError = null;
            try
            {
                foreach (var p in candidatesToRun)
                {
                    try
                    {
                        var benchmark = await new BenchmarkRunner().RunAsync(p).ConfigureAwait(false);
                        var generations = benchmark.Cases.Where(x => x.GenerationTokensPerSecond > 0).ToList();
                        var speed = generations.Count == 0 ? 0 : generations.Average(x => x.GenerationTokensPerSecond);
                        var headroomPenalty = benchmark.PeakVramMiB > 7000 ? (benchmark.PeakVramMiB - 7000) / 100.0 : 0;
                        var backendOk = !isCudaBackend || benchmark.CudaObserved;
                        var score = benchmark.Stable && backendOk ? speed - headroomPenalty : -1000;
                        result.Candidates.Add(new TuningCandidateResult
                        {
                            CpuMoeLayers = p.CpuMoeLayers,
                            Threads = p.Threads,
                            Score = score,
                            Benchmark = benchmark
                        });
                    }
                    finally
                    {
                        try
                        {
                            var tuneStateDir = Path.Combine(DeploymentPaths.InstancesState, p.InstanceId);
                            if (Directory.Exists(tuneStateDir)) Directory.Delete(tuneStateDir, true);
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                tuningError = ex;
            }

            if (wasRunning)
            {
                using (var manager = new ManagedLlamaService())
                {
                    try
                    {
                        if (!manager.IsRunning(source))
                        {
                            var restarted = manager.Start(source);
                            restarted.Dispose();
                            await manager.WaitForHealthyAsync(source, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
                        }
                    }
                    catch { }
                }
            }

            if (tuningError != null) throw tuningError;

            var best = result.Candidates.OrderByDescending(x => x.Score).ThenBy(x => x.Benchmark.PeakVramMiB).First();
            result.RecommendedCpuMoeLayers = best.CpuMoeLayers;
            result.RecommendedThreads = best.Threads;
            result.Rationale = source.IsMoe
                ? "在稳定且满足后端观测条件的候选中，优先平均生成速度，并对超过 7000 MiB 的显存占用施加惩罚。当前推荐 ncmoe=" + best.CpuMoeLayers + "。"
                : "在稳定运行的线程候选中优先平均生成速度。当前推荐线程数 -t=" + best.Threads + "。";
            return result;
        }

        public static void Write(TuningReport r, string directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tuning.json"), new JavaScriptSerializer().Serialize(r), new UTF8Encoding(false));
            var b = new StringBuilder()
                .AppendLine("# 自动调优报告")
                .AppendLine()
                .AppendLine("- 实例：`" + r.InstanceId + "`")
                .AppendLine("- 推荐：`-ncmoe " + r.RecommendedCpuMoeLayers + "` / `-t " + r.RecommendedThreads + "`")
                .AppendLine("- 依据：" + r.Rationale)
                .AppendLine()
                .AppendLine("| ncmoe | threads | 分数 | 稳定 | RAM GiB | VRAM MiB | 平均生成 tok/s |")
                .AppendLine("|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var c in r.Candidates)
            {
                var g = c.Benchmark.Cases.Where(x => x.GenerationTokensPerSecond > 0).ToList();
                var speed = g.Count == 0 ? 0 : g.Average(x => x.GenerationTokensPerSecond);
                b.AppendLine("| " + c.CpuMoeLayers + " | " + c.Threads + " | " + c.Score.ToString("0.00") + " | " + (c.Benchmark.Stable ? "是" : "否") + " | " + (c.Benchmark.PeakWorkingSetBytes / 1073741824.0).ToString("0.00") + " | " + c.Benchmark.PeakVramMiB + " | " + speed.ToString("0.00") + " |");
            }
            File.WriteAllText(Path.Combine(directory, "tuning.md"), b.ToString(), new UTF8Encoding(false));
        }

        private static DeploymentProfile Clone(DeploymentProfile p)
        {
            var s = new JavaScriptSerializer();
            return s.Deserialize<DeploymentProfile>(s.Serialize(p));
        }
    }
}
