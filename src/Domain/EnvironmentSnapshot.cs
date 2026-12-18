using System;
using System.Collections.Generic;

namespace LocalModelStudio.Domain
{
    internal sealed class EnvironmentSnapshot
    {
        public DateTime CapturedAt { get; set; }
        public string WindowsVersion { get; set; }
        public string CpuName { get; set; }
        public int LogicalProcessors { get; set; }
        public double RamGiB { get; set; }
        public string DisplayAdapterName { get; set; }
        public List<string> DisplayAdapters { get; private set; }
        public bool HasNvidiaGpu { get; set; }
        public bool HasAmdGpu { get; set; }
        public bool HasIntelGpu { get; set; }
        public string AmdComputeStatus { get; set; }
        public string AmdComputeDetail { get; set; }
        public string IntelComputeStatus { get; set; }
        public string IntelComputeDetail { get; set; }
        public string GpuName { get; set; }
        public int VramMiB { get; set; }
        public string NvidiaDriver { get; set; }
        public string CudaCompatibility { get; set; }
        public double FreeDiskGiB { get; set; }
        public string ProjectDrive { get; set; }
        public Dictionary<string, string> Tools { get; private set; }
        public List<string> DiscoveredRuntimes { get; private set; }
        public List<string> DiscoveredModelDirectories { get; private set; }
        public List<string> Warnings { get; private set; }

        public EnvironmentSnapshot()
        {
            DisplayAdapters = new List<string>();
            Tools = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            DiscoveredRuntimes = new List<string>();
            DiscoveredModelDirectories = new List<string>();
            Warnings = new List<string>();
        }
    }

    internal enum FeasibilityLevel
    {
        NotReady,
        RepairRequired,
        CpuOnly,
        HybridRecommended,
        GpuRecommended
    }

    internal sealed class FeasibilityResult
    {
        public FeasibilityLevel Level { get; set; }
        public string Title { get; set; }
        public string RecommendedModelClass { get; set; }
        public string RecommendedQuantization { get; set; }
        public int RecommendedContext { get; set; }
        public LocalModelStudio.Feasibility.HardwarePlan HardwarePlan { get; set; }
        public List<string> Reasons { get; private set; }
        public List<string> Repairs { get; private set; }

        public FeasibilityResult()
        {
            Reasons = new List<string>();
            Repairs = new List<string>();
        }
    }
}

