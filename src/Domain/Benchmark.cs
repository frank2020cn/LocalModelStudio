using System;
using System.Collections.Generic;
namespace LocalModelStudio.Domain
{
    internal sealed class BenchmarkCaseResult { public string Name { get; set; } public bool Passed { get; set; } public int HttpStatus { get; set; } public double TotalSeconds { get; set; } public double FirstTokenSeconds { get; set; } public double PromptTokensPerSecond { get; set; } public double GenerationTokensPerSecond { get; set; } public string Detail { get; set; } }
    internal sealed class BenchmarkReport
    {
        public string InstanceId { get; set; } public DateTime StartedAt { get; set; } public DateTime FinishedAt { get; set; }
        public double LoadSeconds { get; set; } public bool ColdStart { get; set; } public long PeakWorkingSetBytes { get; set; }
        public int PeakVramMiB { get; set; } public int PeakGpuPercent { get; set; } public double PeakCpuPercent { get; set; }
        public bool CudaObserved { get; set; } public bool Stable { get; set; }
        public List<string> LogWarnings { get; set; } public List<BenchmarkCaseResult> Cases { get; set; }
        public BenchmarkReport() { LogWarnings = new List<string>(); Cases = new List<BenchmarkCaseResult>(); }
    }
    internal sealed class TuningCandidateResult { public int CpuMoeLayers { get; set; } public int Threads { get; set; } public double Score { get; set; } public BenchmarkReport Benchmark { get; set; } }
    internal sealed class TuningReport { public string InstanceId { get; set; } public int RecommendedCpuMoeLayers { get; set; } public int RecommendedThreads { get; set; } public string Rationale { get; set; } public List<TuningCandidateResult> Candidates { get; set; } public TuningReport() { Candidates = new List<TuningCandidateResult>(); } }
}
