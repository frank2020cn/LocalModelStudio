using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using LocalModelStudio.Hardware;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LocalModelStudio.Feasibility;
namespace LocalModelStudio.Automation
{
    internal sealed class AutoDeploymentSelection
    {
        public string RuntimeDirectory { get; set; } public string RuntimeId { get; set; } public string ModelPath { get; set; }
        public string TemplatePath { get; set; } public int ContextSize { get; set; } public bool IsMoe { get; set; } public string Summary { get; set; }
    }
    internal sealed class AutoDeploymentResolver
    {
        public AutoDeploymentSelection Resolve(ModelEntry model, string modelPath, EnvironmentSnapshot environment)
        {
            if (model == null) throw new ArgumentNullException("model"); if (!File.Exists(modelPath)) throw new FileNotFoundException("已下载模型不存在。", modelPath); ValidateGguf(modelPath);
            var plan = new HardwarePlanner().Create(environment);
            var runtime = FindMatchingRuntimeDirectory(plan, environment != null ? environment.DiscoveredRuntimes : null);
            if (runtime == null && plan.Backend != InferenceBackend.Cpu)
            {
                var allCandidates = CollectAllRuntimeCandidates(environment != null ? environment.DiscoveredRuntimes : null);
                runtime = allCandidates.Where(x => !File.Exists(Path.Combine(x, "ggml-cuda.dll")) && !File.Exists(Path.Combine(x, "ggml-vulkan.dll"))).OrderByDescending(x => Directory.GetLastWriteTimeUtc(x)).FirstOrDefault();
            }
            if (runtime == null) throw new InvalidOperationException("没有找到与首页硬件方案匹配的 llama.cpp " + plan.RuntimeBackend + " 运行时。");
            var actualBackend = File.Exists(Path.Combine(runtime, "ggml-cuda.dll")) ? "CUDA" : File.Exists(Path.Combine(runtime, "ggml-vulkan.dll")) ? "Vulkan" : "CPU";
            var template = ResolveTemplate(model, modelPath); var context = environment.RamGiB >= 16 ? 8192 : 4096;
            return new AutoDeploymentSelection { RuntimeDirectory = runtime, RuntimeId = new DirectoryInfo(runtime).Name, ModelPath = Path.GetFullPath(modelPath), TemplatePath = template, ContextSize = context, IsMoe = model.IsMoe, Summary = "首页方案：" + plan.BackendLabel + "；运行时：" + new DirectoryInfo(runtime).Name + "（" + actualBackend + "）；模型：" + model.DisplayName + "；模板：" + (template == null ? "GGUF 内置" : Path.GetFileName(template)) + "；Context：" + context };
        }

        public static bool HasMatchingRuntime(HardwarePlan plan, IEnumerable<string> extraRuntimeDirs = null)
        {
            return !string.IsNullOrEmpty(FindMatchingRuntimeDirectory(plan, extraRuntimeDirs));
        }

        public static string FindMatchingRuntimeDirectory(HardwarePlan plan, IEnumerable<string> extraRuntimeDirs = null)
        {
            if (plan == null) return null;
            var candidates = CollectAllRuntimeCandidates(extraRuntimeDirs);
            var rootNorm = Path.GetFullPath(DeploymentPaths.Runtimes).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var matching = candidates
                .Where(x => MatchesPlanBackend(x, plan))
                .OrderByDescending(x => Path.GetFullPath(x).StartsWith(rootNorm, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(x => File.GetLastWriteTimeUtc(Path.Combine(x, "llama-server.exe")))
                .FirstOrDefault();
            return matching;
        }

        private static List<string> CollectAllRuntimeCandidates(IEnumerable<string> extraRuntimeDirs)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string dir)
            {
                if (string.IsNullOrWhiteSpace(dir)) return;
                try
                {
                    var full = Path.GetFullPath(dir.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!seen.Contains(full) && Directory.Exists(full) && File.Exists(Path.Combine(full, "llama-server.exe")))
                    {
                        seen.Add(full);
                        result.Add(full);
                    }
                }
                catch { }
            };
            if (Directory.Exists(DeploymentPaths.Runtimes))
            {
                foreach (var d in Directory.GetDirectories(DeploymentPaths.Runtimes)) add(d);
            }
            if (extraRuntimeDirs != null)
            {
                foreach (var d in extraRuntimeDirs) add(d);
            }
            foreach (var d in HostPathScanner.DiscoverRuntimeDirectories(extraRuntimeDirs)) add(d);
            return result;
        }

        private static bool MatchesPlanBackend(string runtimeDir, HardwarePlan plan)
        {
            if (plan.Backend == InferenceBackend.Cuda) return File.Exists(Path.Combine(runtimeDir, "ggml-cuda.dll"));
            if (plan.Backend == InferenceBackend.Vulkan) return File.Exists(Path.Combine(runtimeDir, "ggml-vulkan.dll"));
            return !File.Exists(Path.Combine(runtimeDir, "ggml-cuda.dll")) && !File.Exists(Path.Combine(runtimeDir, "ggml-vulkan.dll"));
        }
        private static string ResolveTemplate(ModelEntry model, string modelPath)
        {
            if (model.IsMoe && (model.Family ?? "").IndexOf("Qwen", StringComparison.OrdinalIgnoreCase) >= 0 && Path.GetFileName(modelPath).IndexOf("35B", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var path = DeploymentPaths.EnsureControlledTemplatePath("peg-claude-compatible.jinja");
                if (!File.Exists(path)) throw new FileNotFoundException("匹配的受控模板不存在。", path);
                return path;
            }
            return null;
        }
        private static void ValidateGguf(string path) { using (var stream = File.OpenRead(path)) { var bytes = new byte[4]; if (stream.Read(bytes, 0, 4) != 4 || bytes[0] != (byte)'G' || bytes[1] != (byte)'G' || bytes[2] != (byte)'U' || bytes[3] != (byte)'F') throw new InvalidDataException("模型文件头不是 GGUF。"); } }
    }
}
