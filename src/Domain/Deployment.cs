using System;

namespace LocalModelStudio.Domain
{
    internal sealed class DeploymentProfile
    {
        public string InstanceId { get; set; }
        public string DisplayName { get; set; }
        public string InstanceDirectory { get; set; }
        public string RuntimeDirectory { get; set; }
        public string ServerExecutable { get; set; }
        public string ModelPath { get; set; }
        public string ModelSha256 { get; set; }
        public string TemplatePath { get; set; }
        public int Port { get; set; }
        public int ContextSize { get; set; }
        public int Threads { get; set; }
        public int BatchThreads { get; set; }
        public int CpuMoeLayers { get; set; }
        public int PromptCacheMiB { get; set; }
        public bool FlashAttention { get; set; }
        public bool AllowLan { get; set; }
        public bool IsMoe { get; set; }
        public string Backend { get; set; }
        public bool BackendVerified { get; set; }
        public int? GpuLayers { get; set; }
        public string CacheTypeK { get; set; }
        public string CacheTypeV { get; set; }
        public string WebUiLanguage { get; set; }
        public string CompatibilityFallback { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    internal sealed class DeploymentRequest
    {
        public string InstanceId { get; set; }
        public string DisplayName { get; set; }
        public string RuntimeSourceDirectory { get; set; }
        public string RuntimeId { get; set; }
        public string SourceModelPath { get; set; }
        public string ModelSha256 { get; set; }
        public string TemplateSourcePath { get; set; }
        public bool IsMoe { get; set; }
        public int Port { get; set; }
        public int ContextSize { get; set; }
        public bool AllowLan { get; set; }
        public string WebUiLanguage { get; set; }
    }

    internal sealed class ServiceStatus
    {
        public bool IsRunning { get; set; }
        public bool IsHealthy { get; set; }
        public int ProcessId { get; set; }
        public long WorkingSetBytes { get; set; }
        public TimeSpan Uptime { get; set; }
        public string LogPath { get; set; }
        public double CpuPercent { get; set; }
        public int GpuPercent { get; set; }
        public int VramUsedMiB { get; set; }
        public int VramTotalMiB { get; set; }
        public int GpuTemperature { get; set; }
    }
}
