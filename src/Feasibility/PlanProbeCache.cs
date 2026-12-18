using LocalModelStudio.Domain;
using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace LocalModelStudio.Feasibility
{
    internal sealed class PlanProbeCacheEntry
    {
        public string Fingerprint { get; set; }
        public bool Passed { get; set; }
        public string Summary { get; set; }
        public string FailureActionId { get; set; }
        public string FailureActionTitle { get; set; }
        public string VerifiedAtUtc { get; set; }
    }

    internal static class PlanProbeCache
    {
        private static readonly string CacheDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalModelStudio");
        private static readonly string CachePath = Path.Combine(CacheDirectory, "plan-probe-cache.json");

        public static string BuildFingerprint(EnvironmentSnapshot snapshot, HardwarePlan plan, string runtimeDir)
        {
            var exePath = string.IsNullOrWhiteSpace(runtimeDir) ? "" : Path.Combine(runtimeDir, "llama-server.exe");
            var exeTicks = 0L;
            try
            {
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    exeTicks = File.GetLastWriteTimeUtc(exePath).Ticks;
            }
            catch { }

            return string.Join("|", new[]
            {
                (snapshot != null ? snapshot.GpuName : "") ?? "",
                (snapshot != null ? snapshot.DisplayAdapterName : "") ?? "",
                (snapshot != null ? snapshot.NvidiaDriver : "") ?? "",
                (snapshot != null ? snapshot.CudaCompatibility : "") ?? "",
                plan != null ? plan.Backend.ToString() : "",
                (runtimeDir ?? "").Trim(),
                exeTicks.ToString()
            });
        }

        public static PlanProbeCacheEntry LoadMatching(string fingerprint)
        {
            if (string.IsNullOrWhiteSpace(fingerprint)) return null;
            try
            {
                if (!File.Exists(CachePath)) return null;
                var json = File.ReadAllText(CachePath, Encoding.UTF8);
                var entry = new JavaScriptSerializer().Deserialize<PlanProbeCacheEntry>(json);
                if (entry != null && string.Equals(entry.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }
            catch { }
            return null;
        }

        public static void Save(PlanProbeCacheEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Fingerprint)) return;
            try
            {
                Directory.CreateDirectory(CacheDirectory);
                entry.VerifiedAtUtc = DateTime.UtcNow.ToString("O");
                File.WriteAllText(CachePath, new JavaScriptSerializer().Serialize(entry), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
