using LocalModelStudio.Domain;
using LocalModelStudio.Feasibility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
namespace LocalModelStudio.Validation
{
    internal sealed class MatrixCase { public string Name { get; set; } public double RamGiB { get; set; } public int VramMiB { get; set; } public double DiskGiB { get; set; } public FeasibilityLevel Expected { get; set; } public FeasibilityLevel Actual { get; set; } public string ExpectedBackend { get; set; } public string ActualBackend { get; set; } public bool Passed { get; set; } public string Recommendation { get; set; } }
    internal sealed class MatrixReport { public DateTime CreatedAt { get; set; } public bool Passed { get; set; } public List<MatrixCase> Cases { get; set; } public MatrixReport() { Cases = new List<MatrixCase>(); } }
    internal static class HardwareMatrixValidator
    {
        public static MatrixReport Run()
        {
            var definitions = new[] {
                Case("8GB RAM / iGPU", 8, 0, 100, FeasibilityLevel.NotReady), Case("16GB CPU-only", 16, 0, 100, FeasibilityLevel.CpuOnly),
                Case("32GB CPU-only", 32, 0, 100, FeasibilityLevel.CpuOnly), Case("Ultra 5 / 32GB / Intel iGPU", 32, 0, 100, FeasibilityLevel.CpuOnly), Case("32GB / AMD Radeon RX", 32, 0, 100, FeasibilityLevel.HybridRecommended), Case("32GB / AMD Radeon iGPU", 32, 0, 100, FeasibilityLevel.HybridRecommended), Case("32GB / Intel Arc", 32, 0, 100, FeasibilityLevel.HybridRecommended), Case("32GB / 6GB NVIDIA", 32, 6144, 100, FeasibilityLevel.HybridRecommended),
                Case("64GB / 8GB NVIDIA", 64, 8192, 100, FeasibilityLevel.HybridRecommended), Case("64GB / 24GB NVIDIA", 64, 24576, 100, FeasibilityLevel.HybridRecommended),
                Case("64GB / 8GB / low disk", 64, 8192, 10, FeasibilityLevel.NotReady) };
            var report = new MatrixReport { CreatedAt = DateTime.Now, Passed = true }; var evaluator = new FeasibilityEvaluator();
            foreach (var item in definitions) { var adapter = item.Name.IndexOf("Intel iGPU", StringComparison.OrdinalIgnoreCase) >= 0 ? "Intel(R) Graphics" : item.Name.IndexOf("Intel Arc", StringComparison.OrdinalIgnoreCase) >= 0 ? "Intel(R) Arc(TM) Graphics" : item.Name.IndexOf("AMD Radeon", StringComparison.OrdinalIgnoreCase) >= 0 ? "AMD Radeon Graphics" : null; var snapshot = new EnvironmentSnapshot { RamGiB = item.RamGiB, VramMiB = item.VramMiB, FreeDiskGiB = item.DiskGiB, DisplayAdapterName = adapter, GpuName = item.VramMiB > 0 ? "Synthetic NVIDIA GPU" : null, LogicalProcessors = 8 }; var result = evaluator.Evaluate(snapshot); item.Actual = result.Level; item.ActualBackend = result.HardwarePlan.BackendLabel; item.ExpectedBackend = item.VramMiB > 0 ? "NVIDIA CUDA" : item.Name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 ? "AMD Vulkan" : item.Name.IndexOf("Intel Arc", StringComparison.OrdinalIgnoreCase) >= 0 ? "Intel Arc Vulkan" : "CPU"; item.Passed = item.Expected == item.Actual && string.Equals(item.ExpectedBackend, item.ActualBackend, StringComparison.OrdinalIgnoreCase); item.Recommendation = result.RecommendedModelClass + " / " + result.RecommendedQuantization; report.Passed &= item.Passed; report.Cases.Add(item); }
            return report;
        }
        public static void Write(MatrixReport r, string directory)
        {
            Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, "hardware-matrix.json"), new JavaScriptSerializer().Serialize(r), new UTF8Encoding(false)); var b = new StringBuilder().AppendLine("# 多机型规则验证").AppendLine().AppendLine("| 场景 | 预期 | 实际 | 后端 | 结果 | 推荐 |").AppendLine("|---|---|---|---|---:|---|"); foreach (var c in r.Cases) b.AppendLine("| " + c.Name + " | " + c.Expected + " | " + c.Actual + " | " + c.ActualBackend + " | " + (c.Passed ? "通过" : "失败") + " | " + c.Recommendation + " |"); File.WriteAllText(Path.Combine(directory, "hardware-matrix.md"), b.ToString(), new UTF8Encoding(false));
        }
        private static MatrixCase Case(string name, double ram, int vram, double disk, FeasibilityLevel expected) { return new MatrixCase { Name = name, RamGiB = ram, VramMiB = vram, DiskGiB = disk, Expected = expected }; }
    }
}
