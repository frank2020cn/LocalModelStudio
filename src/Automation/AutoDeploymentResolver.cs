using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using System;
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
            var runtimes = Directory.Exists(DeploymentPaths.Runtimes) ? Directory.GetDirectories(DeploymentPaths.Runtimes).Where(x => File.Exists(Path.Combine(x, "llama-server.exe"))).ToList() : new System.Collections.Generic.List<string>();
            if (runtimes.Count == 0) throw new InvalidOperationException("未找到已审计的 llama.cpp 运行时。请先导入或下载运行时。");
            var plan = new HardwarePlanner().Create(environment);
            var runtime = runtimes.Where(x => MatchesPlanBackend(x, plan)).OrderByDescending(x => Directory.GetLastWriteTimeUtc(x)).FirstOrDefault();
            if (runtime == null && plan.Backend != InferenceBackend.Cpu) runtime = runtimes.Where(x => !File.Exists(Path.Combine(x, "ggml-cuda.dll")) && !File.Exists(Path.Combine(x, "ggml-vulkan.dll"))).OrderByDescending(x => Directory.GetLastWriteTimeUtc(x)).FirstOrDefault();
            if (runtime == null) throw new InvalidOperationException("没有找到与首页硬件方案匹配的 llama.cpp " + plan.RuntimeBackend + " 运行时。");
            var actualBackend = File.Exists(Path.Combine(runtime, "ggml-cuda.dll")) ? "CUDA" : File.Exists(Path.Combine(runtime, "ggml-vulkan.dll")) ? "Vulkan" : "CPU";
            var template = ResolveTemplate(model, modelPath); var context = environment.RamGiB >= 16 ? 8192 : 4096;
            return new AutoDeploymentSelection { RuntimeDirectory = runtime, RuntimeId = new DirectoryInfo(runtime).Name, ModelPath = Path.GetFullPath(modelPath), TemplatePath = template, ContextSize = context, IsMoe = model.IsMoe, Summary = "首页方案：" + plan.BackendLabel + "；运行时：" + new DirectoryInfo(runtime).Name + "（" + actualBackend + "）；模型：" + model.DisplayName + "；模板：" + (template == null ? "GGUF 内置" : Path.GetFileName(template)) + "；Context：" + context };
        }

        public static bool HasMatchingRuntime(HardwarePlan plan)
        {
            return !string.IsNullOrEmpty(FindMatchingRuntimeDirectory(plan));
        }

        public static string FindMatchingRuntimeDirectory(HardwarePlan plan)
        {
            if (plan == null || !Directory.Exists(DeploymentPaths.Runtimes)) return null;
            return Directory.GetDirectories(DeploymentPaths.Runtimes)
                .Where(x => File.Exists(Path.Combine(x, "llama-server.exe")) && MatchesPlanBackend(x, plan))
                .OrderByDescending(x => Directory.GetLastWriteTimeUtc(x))
                .FirstOrDefault();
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
                var path = Path.Combine(DeploymentPaths.ProjectRoot, "templates", "peg-claude-compatible.jinja"); if (!File.Exists(path)) throw new FileNotFoundException("匹配的受控模板不存在。", path); return path;
            }
            return null;
        }
        private static void ValidateGguf(string path) { using (var stream = File.OpenRead(path)) { var bytes = new byte[4]; if (stream.Read(bytes, 0, 4) != 4 || bytes[0] != (byte)'G' || bytes[1] != (byte)'G' || bytes[2] != (byte)'U' || bytes[3] != (byte)'F') throw new InvalidDataException("模型文件头不是 GGUF。"); } }
    }
}
