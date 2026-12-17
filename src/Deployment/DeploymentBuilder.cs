using LocalModelStudio.Domain;
using LocalModelStudio.Downloads;
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using LocalModelStudio.Feasibility;

namespace LocalModelStudio.Deployment
{
    internal sealed class DeploymentBuilder
    {
        public DeploymentProfile Create(DeploymentRequest request, EnvironmentSnapshot environment)
        {
            Validate(request); RuntimeImporter.ValidateId(request.InstanceId);
            if (!string.IsNullOrWhiteSpace(request.ModelSha256))
                HashVerifier.VerifyAsync(request.SourceModelPath, request.ModelSha256, CancellationToken.None).GetAwaiter().GetResult();
            var runtime = new RuntimeImporter().ImportDirectory(request.RuntimeSourceDirectory, request.RuntimeId);
            var instance = Path.Combine(DeploymentPaths.Managed, request.InstanceId);
            if (Directory.Exists(instance)) throw new IOException("实例已存在，不会覆盖：" + instance);
            var staging = instance + ".staging-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(Path.Combine(staging, "logs"));
                string templateTarget = null;
                if (!string.IsNullOrWhiteSpace(request.TemplateSourcePath)) { templateTarget = Path.Combine(staging, "chat-template.jinja"); File.Copy(request.TemplateSourcePath, templateTarget, false); }
                var profile = BuildProfile(request, environment, instance, runtime,
                    Path.GetFullPath(request.SourceModelPath), templateTarget == null ? null : Path.Combine(instance, "chat-template.jinja"));
                File.WriteAllText(Path.Combine(staging, "instance.json"), new JavaScriptSerializer().Serialize(profile), new UTF8Encoding(false));
                Directory.CreateDirectory(DeploymentPaths.Managed); Directory.Move(staging, instance); return profile;
            }
            catch { try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { } throw; }
        }

        public DeploymentProfile Load(string instanceDirectory)
        {
            var path = Path.Combine(Path.GetFullPath(instanceDirectory), "instance.json");
            var profile = new JavaScriptSerializer().Deserialize<DeploymentProfile>(File.ReadAllText(path, Encoding.UTF8));
            if (profile == null) throw new InvalidDataException("实例配置无效。"); return profile;
        }

        public void Save(DeploymentProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.InstanceDirectory)) throw new ArgumentNullException("profile");
            var path = Path.Combine(Path.GetFullPath(profile.InstanceDirectory), "instance.json");
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(profile), new UTF8Encoding(false));
        }

        private static DeploymentProfile BuildProfile(DeploymentRequest request, EnvironmentSnapshot environment, string instance, string runtime, string model, string template)
        {
            var logical = Math.Max(1, environment.LogicalProcessors);
            var isTestedQwen35B = request.IsMoe && Path.GetFileName(request.SourceModelPath).IndexOf("Qwen3.6-35B", StringComparison.OrdinalIgnoreCase) >= 0 && environment.VramMiB >= 8192 && environment.RamGiB >= 48;
            var plan = new HardwarePlanner().Create(environment); var cudaRuntime = File.Exists(Path.Combine(runtime, "ggml-cuda.dll")); var vulkanRuntime = File.Exists(Path.Combine(runtime, "ggml-vulkan.dll")); var accelerated = cudaRuntime || vulkanRuntime;
            return new DeploymentProfile
            {
                InstanceId = request.InstanceId, DisplayName = request.DisplayName, InstanceDirectory = instance,
                RuntimeDirectory = runtime, ServerExecutable = Path.Combine(runtime, "llama-server.exe"), ModelPath = model,
                ModelSha256 = request.ModelSha256, TemplatePath = template, Port = request.Port, ContextSize = request.ContextSize,
                Threads = Math.Min(8, logical), BatchThreads = Math.Min(16, logical), CpuMoeLayers = request.IsMoe ? (isTestedQwen35B ? 34 : 38) : 0,
                PromptCacheMiB = 1024, FlashAttention = cudaRuntime, AllowLan = request.AllowLan,
                IsMoe = request.IsMoe, Backend = cudaRuntime ? "cuda" : vulkanRuntime ? "vulkan" : "cpu", GpuLayers = accelerated ? -1 : 0, CacheTypeK = plan.CacheTypeK, CacheTypeV = cudaRuntime ? plan.CacheTypeV : "f16",
                WebUiLanguage = string.IsNullOrWhiteSpace(request.WebUiLanguage) ? "zh-CN" : request.WebUiLanguage.Trim(), CreatedAt = DateTime.Now
            };
        }

        private static void Validate(DeploymentRequest request)
        {
            if (request == null) throw new ArgumentNullException("request");
            if (!File.Exists(request.SourceModelPath)) throw new FileNotFoundException("模型文件不存在。", request.SourceModelPath);
            if (request.Port < 1024 || request.Port > 65535) throw new ArgumentOutOfRangeException("Port");
            if (request.ContextSize < 2048 || request.ContextSize > 262144) throw new ArgumentOutOfRangeException("ContextSize");
            if (!string.IsNullOrEmpty(request.ModelSha256) && request.ModelSha256.Length != 64) throw new ArgumentException("SHA-256 无效。");
            if (!string.IsNullOrWhiteSpace(request.TemplateSourcePath) && !File.Exists(request.TemplateSourcePath)) throw new FileNotFoundException("模板文件不存在。", request.TemplateSourcePath);
        }

    }
}
