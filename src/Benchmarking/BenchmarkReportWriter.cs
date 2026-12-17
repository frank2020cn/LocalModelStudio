using LocalModelStudio.Domain;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
namespace LocalModelStudio.Benchmarking
{
    internal static class BenchmarkReportWriter
    {
        public static void Write(BenchmarkReport r, string directory)
        {
            Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, "benchmark.json"), new JavaScriptSerializer().Serialize(r), new UTF8Encoding(false));
            var b = new StringBuilder().AppendLine("# LocalModel Studio 性能与稳定性报告").AppendLine(); b.AppendLine("- 实例：`" + r.InstanceId + "`").AppendLine("- 测试时间：" + r.StartedAt.ToString("yyyy-MM-dd HH:mm:ss")).AppendLine("- 启动类型：" + (r.ColdStart ? "冷启动" : "已运行服务")).AppendLine("- 加载/健康等待：" + r.LoadSeconds.ToString("0.00") + " 秒").AppendLine("- RAM 峰值：" + (r.PeakWorkingSetBytes / 1073741824.0).ToString("0.00") + " GiB").AppendLine("- VRAM 峰值：" + r.PeakVramMiB + " MiB").AppendLine("- GPU 峰值：" + r.PeakGpuPercent + "%").AppendLine("- CUDA 证据：" + (r.CudaObserved ? "通过" : "不足")).AppendLine("- 稳定性：" + (r.Stable ? "通过" : "需检查"));
            b.AppendLine().AppendLine("| 测试 | 结果 | 总耗时(s) | 首Token(s) | Prompt tok/s | Generation tok/s |").AppendLine("|---|---:|---:|---:|---:|---:|"); foreach (var c in r.Cases) b.AppendLine("| " + c.Name + " | " + (c.Passed ? "通过" : "失败") + " | " + c.TotalSeconds.ToString("0.00") + " | " + c.FirstTokenSeconds.ToString("0.00") + " | " + c.PromptTokensPerSecond.ToString("0.00") + " | " + c.GenerationTokensPerSecond.ToString("0.00") + " |");
            if (r.LogWarnings.Count > 0) { b.AppendLine().AppendLine("## 日志告警"); foreach (var w in r.LogWarnings) b.AppendLine("- " + w); } File.WriteAllText(Path.Combine(directory, "benchmark.md"), b.ToString(), new UTF8Encoding(false));
        }
    }
}
