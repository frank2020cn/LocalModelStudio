using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace LocalModelStudio.Runtime
{
    internal sealed class ManagedLlamaService : IDisposable
    {
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        private int _previousPid;
        private double _previousCpuSeconds;
        private DateTime _previousCpuAt;
        private DateTime _lastGpuSampleAt;
        private int _cachedGpuPercent, _cachedVramUsed, _cachedVramTotal, _cachedGpuTemp;
        public string LastStartupAdjustment { get; private set; }

        public Process Start(DeploymentProfile profile)
        {
            Validate(profile);
            var owned = FindOwnedProcess(profile);
            if (owned != null) return owned;
            var sameRuntime = FindByExecutable(profile.ServerExecutable);
            if (sameRuntime.Count > 0)
            {
                foreach (var existingProcess in sameRuntime) existingProcess.Dispose();
                throw new InvalidOperationException("发现使用同一运行时但不属于当前实例状态的 llama-server。为避免误停进程，请先人工确认。");
            }
            var logName = "server-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log";
            var preferredLog = Path.Combine(profile.InstanceDirectory, "logs", logName);
            Directory.CreateDirectory(Path.GetDirectoryName(preferredLog));
            var log = AsciiPathHelper.ResolveWritableLogPath(preferredLog, profile.InstanceId);
            var workingDir = AsciiPathHelper.ResolveReadableDirectory(profile.RuntimeDirectory, "runtime");
            var processInfo = new ProcessStartInfo
            {
                FileName = profile.ServerExecutable, WorkingDirectory = workingDir,
                Arguments = BuildArguments(profile, log), UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            var process = Process.Start(processInfo);
            try
            {
                var state = StateDirectory(profile); Directory.CreateDirectory(state);
                WriteState(state, "server.pid", process.Id.ToString(CultureInfo.InvariantCulture));
                WriteState(state, "server.log", log); WriteState(state, "server.exe", Path.GetFullPath(profile.ServerExecutable));
            }
            catch { try { if (!process.HasExited) process.Kill(); } catch { } throw; }
            return process;
        }

        public bool Stop(DeploymentProfile profile)
        {
            var process = FindOwnedProcess(profile);
            if (process == null) return false;
            try { process.Kill(); process.WaitForExit(15000); }
            finally { process.Dispose(); ClearState(profile); }
            return true;
        }

        public bool IsRunning(DeploymentProfile profile)
        {
            var process = FindOwnedProcess(profile);
            if (process == null) return false;
            process.Dispose();
            return true;
        }

        public async Task<ServiceStatus> GetStatusAsync(DeploymentProfile profile)
        {
            var status = new ServiceStatus { LogPath = CurrentLogPath(profile) };
            var process = await Task.Run(() => FindOwnedProcess(profile));
            if (process == null) return status;
            try
            {
                process.Refresh();
                status.IsRunning = true;
                status.ProcessId = process.Id;
                status.WorkingSetBytes = process.WorkingSet64;
                status.Uptime = DateTime.Now - process.StartTime;
                status.CpuPercent = SampleCpu(process);
                var healthTask = IsHealthyAsync(profile.Port);
                var gpuTask = ReadGpuCachedAsync(status);
                await Task.WhenAll(healthTask, gpuTask);
                status.IsHealthy = healthTask.Result;
            }
            finally { process.Dispose(); }
            return status;
        }

        public async Task<bool> WaitForHealthyAsync(DeploymentProfile profile, TimeSpan timeout)
        {
            LastStartupAdjustment = null; var until = DateTime.UtcNow + timeout; var fallbacks = 0;
            while (DateTime.UtcNow < until)
            {
                var process = FindOwnedProcess(profile);
                if (process == null)
                {
                    var log = ReadCurrentLog(profile); string adjustment;
                    if (fallbacks >= 3 || !ApplyCompatibilityFallback(profile, log, out adjustment)) return false;
                    fallbacks++; LastStartupAdjustment = string.IsNullOrEmpty(LastStartupAdjustment) ? adjustment : LastStartupAdjustment + "；" + adjustment;
                    new DeploymentBuilder().Save(profile); var restarted = Start(profile); restarted.Dispose(); await Task.Delay(750); continue;
                }
                process.Dispose();
                if (await IsHealthyAsync(profile.Port)) { VerifyBackend(profile); new DeploymentBuilder().Save(profile); return true; }
                await Task.Delay(1000);
            }
            return false;
        }

        private static bool ApplyCompatibilityFallback(DeploymentProfile profile, string log, out string adjustment)
        {
            adjustment = null; var text = log ?? "";
            if (text.IndexOf("quantized V cache requires flash_attn", StringComparison.OrdinalIgnoreCase) >= 0 && !string.Equals(profile.CacheTypeV, "f16", StringComparison.OrdinalIgnoreCase))
            {
                profile.CacheTypeV = "f16"; profile.FlashAttention = false; profile.CompatibilityFallback = "Flash Attention 不可用，V Cache 已降级为 f16";
                adjustment = profile.CompatibilityFallback; return true;
            }
            var gpuFailure = text.IndexOf("CUDA error", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("out of memory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("failed to allocate", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("no CUDA", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("ggml_cuda_init", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("Vulkan error", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("no Vulkan", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("ggml_vulkan: error", StringComparison.OrdinalIgnoreCase) >= 0;
            if (gpuFailure && profile.GpuLayers.GetValueOrDefault(-1) != 0)
            {
                profile.GpuLayers = 0; profile.Backend = "cpu"; profile.FlashAttention = false; profile.CacheTypeV = "f16"; profile.ContextSize = Math.Max(2048, Math.Min(profile.ContextSize, 4096));
                profile.CompatibilityFallback = "CUDA/显存初始化失败，已切换 CPU 推理、f16 V Cache 和保守 Context"; adjustment = profile.CompatibilityFallback; return true;
            }
            var contextFailure = text.IndexOf("failed to create context", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("failed to create_context", StringComparison.OrdinalIgnoreCase) >= 0;
            if (contextFailure && (profile.FlashAttention || !string.Equals(profile.CacheTypeK, "f16", StringComparison.OrdinalIgnoreCase) || !string.Equals(profile.CacheTypeV, "f16", StringComparison.OrdinalIgnoreCase) || profile.ContextSize > 4096))
            {
                profile.GpuLayers = 0; profile.Backend = "cpu"; profile.FlashAttention = false; profile.CacheTypeK = "f16"; profile.CacheTypeV = "f16"; profile.ContextSize = Math.Max(2048, Math.Min(profile.ContextSize, 4096));
                profile.CompatibilityFallback = "上下文创建失败，已切换通用 CPU/f16 兼容配置"; adjustment = profile.CompatibilityFallback; return true;
            }
            return false;
        }

        private static string ReadCurrentLog(DeploymentProfile profile)
        {
            try { var path = CurrentLogPath(profile); return !string.IsNullOrEmpty(path) && File.Exists(path) ? SharedLogReader.ReadAllText(path) : ""; } catch { return ""; }
        }

        private static void VerifyBackend(DeploymentProfile profile)
        {
            var log = ReadCurrentLog(profile); var backend = (profile.Backend ?? "cpu").ToLowerInvariant();
            profile.BackendVerified = backend == "cpu" || (backend == "cuda" && (log.IndexOf("CUDA0", StringComparison.OrdinalIgnoreCase) >= 0 || log.IndexOf("ggml_cuda", StringComparison.OrdinalIgnoreCase) >= 0 || log.IndexOf("CUDA :", StringComparison.OrdinalIgnoreCase) >= 0)) ||
                (backend == "vulkan" && (log.IndexOf("Vulkan", StringComparison.OrdinalIgnoreCase) >= 0 || log.IndexOf("ggml_vulkan", StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private async Task<bool> IsHealthyAsync(int port)
        {
            try
            {
                var response = await _http.GetAsync("http://127.0.0.1:" + port + "/health");
                if (!response.IsSuccessStatusCode) return false;
                return (await response.Content.ReadAsStringAsync()).IndexOf("ok", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        private double SampleCpu(Process process)
        {
            try
            {
                var now = DateTime.UtcNow; var seconds = process.TotalProcessorTime.TotalSeconds;
                if (_previousPid != process.Id || _previousCpuAt == default(DateTime)) { _previousPid = process.Id; _previousCpuSeconds = seconds; _previousCpuAt = now; return 0; }
                var elapsed = (now - _previousCpuAt).TotalSeconds;
                var value = elapsed <= 0 ? 0 : 100.0 * (seconds - _previousCpuSeconds) / elapsed / Environment.ProcessorCount;
                _previousCpuSeconds = seconds; _previousCpuAt = now; return Math.Max(0, Math.Min(100, value));
            }
            catch { return 0; }
        }

        private async Task ReadGpuCachedAsync(ServiceStatus status)
        {
            if (_lastGpuSampleAt != default(DateTime) && (DateTime.UtcNow - _lastGpuSampleAt).TotalSeconds < 3.0)
            {
                status.GpuPercent = _cachedGpuPercent;
                status.VramUsedMiB = _cachedVramUsed;
                status.VramTotalMiB = _cachedVramTotal;
                status.GpuTemperature = _cachedGpuTemp;
                return;
            }
            await ReadGpuAsync(status);
            _cachedGpuPercent = status.GpuPercent;
            _cachedVramUsed = status.VramUsedMiB;
            _cachedVramTotal = status.VramTotalMiB;
            _cachedGpuTemp = status.GpuTemperature;
            _lastGpuSampleAt = DateTime.UtcNow;
        }

        private static async Task ReadGpuAsync(ServiceStatus status)
        {
            var smi = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"); if (!File.Exists(smi)) return;
            try
            {
                using (var process = Process.Start(new ProcessStartInfo
                {
                    FileName = smi, Arguments = "--query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits",
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
                }))
                {
                    var line = await process.StandardOutput.ReadLineAsync(); if (!process.WaitForExit(3000)) { process.Kill(); return; }
                    var values = (line ?? "").Split(',').Select(x => x.Trim()).ToArray(); if (values.Length < 4) return;
                    int gpu, used, total, temperature;
                    int.TryParse(values[0], out gpu); int.TryParse(values[1], out used); int.TryParse(values[2], out total); int.TryParse(values[3], out temperature);
                    status.GpuPercent = gpu; status.VramUsedMiB = used; status.VramTotalMiB = total; status.GpuTemperature = temperature;
                }
            }
            catch { }
        }

        private Process FindOwnedProcess(DeploymentProfile profile)
        {
            var state = StateDirectory(profile); var pidPath = Path.Combine(state, "server.pid"); var exePath = Path.Combine(state, "server.exe");
            try
            {
                int pid; if (!File.Exists(pidPath) || !int.TryParse(File.ReadAllText(pidPath).Trim(), out pid)) return null;
                if (!File.Exists(exePath) || !string.Equals(Path.GetFullPath(File.ReadAllText(exePath).Trim()), Path.GetFullPath(profile.ServerExecutable), StringComparison.OrdinalIgnoreCase)) return null;
                var process = Process.GetProcessById(pid);
                if (!string.Equals(Path.GetFullPath(process.MainModule.FileName), Path.GetFullPath(profile.ServerExecutable), StringComparison.OrdinalIgnoreCase)) { process.Dispose(); return null; }
                return process;
            }
            catch { return null; }
        }

        private static List<Process> FindByExecutable(string executable)
        {
            var result = new List<Process>(); var expected = Path.GetFullPath(executable);
            foreach (var process in Process.GetProcessesByName("llama-server"))
            {
                try { if (string.Equals(Path.GetFullPath(process.MainModule.FileName), expected, StringComparison.OrdinalIgnoreCase)) result.Add(process); else process.Dispose(); }
                catch { process.Dispose(); }
            }
            return result;
        }

        internal static string BuildArguments(DeploymentProfile p, string log)
        {
            var b = new StringBuilder();
            var modelArg = AsciiPathHelper.ResolveReadableFile(p.ModelPath, "models");
            Add(b, "-m", modelArg); Add(b, "-c", p.ContextSize.ToString()); Add(b, "-np", "1");
            Add(b, "-t", p.Threads.ToString()); Add(b, "-tb", p.BatchThreads.ToString()); Add(b, "-fa", p.FlashAttention ? "on" : "off");
            Add(b, "-ctk", string.IsNullOrWhiteSpace(p.CacheTypeK) ? "f16" : p.CacheTypeK); Add(b, "-ctv", string.IsNullOrWhiteSpace(p.CacheTypeV) ? "f16" : p.CacheTypeV); if (p.IsMoe) Add(b, "-ncmoe", p.CpuMoeLayers.ToString());
            var gpuLayers = p.GpuLayers.HasValue ? (p.GpuLayers.Value < 0 ? "all" : p.GpuLayers.Value.ToString()) : (File.Exists(Path.Combine(p.RuntimeDirectory, "ggml-cuda.dll")) || File.Exists(Path.Combine(p.RuntimeDirectory, "ggml-vulkan.dll")) ? "all" : "0");
            Add(b, "-ngl", gpuLayers); Add(b, "--cache-ram", p.PromptCacheMiB.ToString());
            if (!string.IsNullOrWhiteSpace(p.TemplatePath)) Add(b, "--chat-template-file", AsciiPathHelper.ResolveReadableFile(p.TemplatePath, "templates"));
            if (string.Equals(p.WebUiLanguage, "zh-CN", StringComparison.OrdinalIgnoreCase))
            {
                var webUiZh = DeploymentPaths.EnsureWebUiZhDirectory();
                if (Directory.Exists(webUiZh) && File.Exists(Path.Combine(webUiZh, "index.html"))) Add(b, "--path", AsciiPathHelper.ResolveReadableDirectory(webUiZh, "webui-zh"));
            }
            Add(b, "--host", p.AllowLan ? "0.0.0.0" : "127.0.0.1"); Add(b, "--port", p.Port.ToString());
            Add(b, "--log-file", AsciiPathHelper.ResolveWritableLogPath(log, p.InstanceId)); Add(b, "--log-colors", "off"); b.Append(" --metrics"); return b.ToString();
        }

        private static void Add(StringBuilder b, string key, string value)
        {
            if (value.IndexOf('\"') >= 0) throw new ArgumentException("参数不得包含引号。"); b.Append(' ').Append(key).Append(" \"").Append(value).Append('\"');
        }

        private static string StateDirectory(DeploymentProfile profile) { return Path.Combine(DeploymentPaths.InstancesState, profile.InstanceId); }
        private static void WriteState(string directory, string name, string value) { File.WriteAllText(Path.Combine(directory, name), value, new UTF8Encoding(false)); }
        private static string CurrentLogPath(DeploymentProfile profile) { var p = Path.Combine(StateDirectory(profile), "server.log"); try { return File.Exists(p) ? File.ReadAllText(p).Trim() : null; } catch { return null; } }
        private static void ClearState(DeploymentProfile profile) { var d = StateDirectory(profile); foreach (var n in new[] { "server.pid", "server.log", "server.exe" }) try { var p = Path.Combine(d, n); if (File.Exists(p)) File.Delete(p); } catch { } }
        private static void Validate(DeploymentProfile p)
        {
            if (p == null) throw new ArgumentNullException("profile");
            if (!File.Exists(p.ServerExecutable)) throw new FileNotFoundException("llama-server.exe 不存在。", p.ServerExecutable);
            if (!File.Exists(p.ModelPath)) throw new FileNotFoundException("模型文件不存在。", p.ModelPath);
        }

        public void Dispose() { _http.Dispose(); }
    }
}
