using System.Collections.Generic;

namespace LocalModelStudio.Domain
{
    internal sealed class ModelCatalog
    {
        public int SchemaVersion { get; set; }
        public List<ModelEntry> Models { get; set; }
        public ModelCatalog() { Models = new List<ModelEntry>(); }
    }

    internal sealed class ModelEntry
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Family { get; set; }
        public string Publisher { get; set; }
        public string SourceTier { get; set; }
        public string BaseModelUrl { get; set; }
        public string ProvenanceUrl { get; set; }
        public string AuditStatus { get; set; }
        public string CompatibilityNotes { get; set; }
        public string Format { get; set; }
        public string Quantization { get; set; }
        public double ParameterCountB { get; set; }
        public string FileName { get; set; }
        public long SizeBytes { get; set; }
        public double MinimumRamGiB { get; set; }
        public double RecommendedRamGiB { get; set; }
        public int RecommendedVramMiB { get; set; }
        public bool IsMoe { get; set; }
        public string LicenseUrl { get; set; }
        public string Sha256 { get; set; }
        public bool IsDownloadEnabled { get; set; }
        public bool RequiresAuthentication { get; set; }
        public List<string> ModelTypes { get; set; }
        public List<string> DownloadUrls { get; set; }
        public ModelEntry() { DownloadUrls = new List<string>(); ModelTypes = new List<string>(); }
    }

    internal sealed class ModelRecommendation
    {
        public ModelEntry Model { get; set; }
        public int Score { get; set; }
        public List<string> Reasons { get; private set; }
        public ModelRecommendation() { Reasons = new List<string>(); }
    }
}

