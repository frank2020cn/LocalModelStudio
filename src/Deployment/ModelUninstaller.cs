using LocalModelStudio.Domain;
using LocalModelStudio.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace LocalModelStudio.Deployment
{
    internal sealed class UninstallAnalysis
    {
        public List<DeploymentProfile> Targets { get; private set; }
        public List<string> ExclusiveRuntimeDirectories { get; private set; }
        public List<string> SharedRuntimeDirectories { get; private set; }
        public List<string> DeletableModelPaths { get; private set; }
        public List<string> SharedModelPaths { get; private set; }
        public long ExclusiveRuntimeBytes { get; set; }
        public long DeletableModelBytes { get; set; }
        public bool AnyExternalModelPaths { get; set; }

        public UninstallAnalysis()
        {
            Targets = new List<DeploymentProfile>();
            ExclusiveRuntimeDirectories = new List<string>();
            SharedRuntimeDirectories = new List<string>();
            DeletableModelPaths = new List<string>();
            SharedModelPaths = new List<string>();
        }
    }

    internal sealed class UninstallOptions
    {
        public bool RemoveUnusedRuntime { get; set; }
        public bool DeleteModelFile { get; set; }
    }

    internal sealed class UninstallResult
    {
        public List<string> RemovedInstanceIds { get; private set; }
        public List<string> RemovedRuntimeDirectories { get; private set; }
        public List<string> DeletedModelPaths { get; private set; }
        public List<string> Warnings { get; private set; }

        public UninstallResult()
        {
            RemovedInstanceIds = new List<string>();
            RemovedRuntimeDirectories = new List<string>();
            DeletedModelPaths = new List<string>();
            Warnings = new List<string>();
        }
    }

    internal sealed class StandaloneCleanupItem
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public long SizeBytes { get; set; }
        public bool CanDelete { get; set; }
        public string StatusText { get; set; }
    }

    internal static class ModelUninstaller
    {
        public static UninstallAnalysis Analyze(IList<DeploymentProfile> targets, IList<DeploymentProfile> allProfiles)
        {
            var analysis = new UninstallAnalysis();
            if (targets == null || targets.Count == 0) return analysis;

            var targetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in targets)
            {
                if (t == null) continue;
                analysis.Targets.Add(t);
                if (!string.IsNullOrWhiteSpace(t.InstanceDirectory)) targetKeys.Add(NormalizePath(t.InstanceDirectory));
                if (!string.IsNullOrWhiteSpace(t.InstanceId)) targetKeys.Add(t.InstanceId.Trim());
            }

            var remaining = new List<DeploymentProfile>();
            if (allProfiles != null)
            {
                foreach (var p in allProfiles)
                {
                    if (p == null) continue;
                    var dirKey = !string.IsNullOrWhiteSpace(p.InstanceDirectory) ? NormalizePath(p.InstanceDirectory) : "";
                    var idKey = !string.IsNullOrWhiteSpace(p.InstanceId) ? p.InstanceId.Trim() : "";
                    if ((dirKey.Length > 0 && targetKeys.Contains(dirKey)) || (idKey.Length > 0 && targetKeys.Contains(idKey))) continue;
                    remaining.Add(p);
                }
            }

            var remainingRuntimes = new HashSet<string>(
                remaining.Where(x => !string.IsNullOrWhiteSpace(x.RuntimeDirectory)).Select(x => NormalizePath(x.RuntimeDirectory)),
                StringComparer.OrdinalIgnoreCase);

            var remainingModels = new HashSet<string>(
                remaining.Where(x => !string.IsNullOrWhiteSpace(x.ModelPath)).Select(x => NormalizePath(x.ModelPath)),
                StringComparer.OrdinalIgnoreCase);

            var seenRuntimes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var runtimesRoot = NormalizePath(DeploymentPaths.Runtimes);
            var modelsRoot = NormalizePath(DeploymentPaths.Models);

            foreach (var t in analysis.Targets)
            {
                if (!string.IsNullOrWhiteSpace(t.RuntimeDirectory))
                {
                    var rt = NormalizePath(t.RuntimeDirectory);
                    if (seenRuntimes.Add(rt) && Directory.Exists(rt) && IsPathWithin(rt, runtimesRoot))
                    {
                        if (remainingRuntimes.Contains(rt))
                        {
                            analysis.SharedRuntimeDirectories.Add(rt);
                        }
                        else
                        {
                            analysis.ExclusiveRuntimeDirectories.Add(rt);
                            analysis.ExclusiveRuntimeBytes += ComputeDirectorySize(rt);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(t.ModelPath))
                {
                    var mp = NormalizePath(t.ModelPath);
                    if (seenModels.Add(mp) && File.Exists(mp))
                    {
                        if (!IsPathWithin(mp, modelsRoot)) analysis.AnyExternalModelPaths = true;
                        if (remainingModels.Contains(mp))
                        {
                            analysis.SharedModelPaths.Add(mp);
                        }
                        else
                        {
                            analysis.DeletableModelPaths.Add(mp);
                            try { analysis.DeletableModelBytes += new FileInfo(mp).Length; } catch { }
                        }
                    }
                }
            }

            return analysis;
        }

        public static async Task<UninstallResult> ExecuteAsync(UninstallAnalysis analysis, UninstallOptions options, ManagedLlamaService service)
        {
            var result = new UninstallResult();
            if (analysis == null || analysis.Targets.Count == 0) return result;
            if (options == null) options = new UninstallOptions();

            var managedRoot = NormalizePath(DeploymentPaths.Managed);
            var runtimesRoot = NormalizePath(DeploymentPaths.Runtimes);

            foreach (var profile in analysis.Targets)
            {
                try
                {
                    if (service != null)
                    {
                        await Task.Run(() => service.Stop(profile)).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    result.Warnings.Add(profile.InstanceId + " 停止服务时出现提示：" + ex.Message);
                }

                if (!string.IsNullOrWhiteSpace(profile.InstanceDirectory))
                {
                    var instDir = NormalizePath(profile.InstanceDirectory);
                    if (Directory.Exists(instDir) && IsPathWithin(instDir, managedRoot))
                    {
                        try
                        {
                            Directory.Delete(instDir, true);
                        }
                        catch (Exception ex)
                        {
                            result.Warnings.Add("删除实例目录失败（" + instDir + "）：" + ex.Message);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(profile.InstanceId))
                {
                    try
                    {
                        var stateDir = Path.Combine(DeploymentPaths.InstancesState, profile.InstanceId);
                        if (Directory.Exists(stateDir)) Directory.Delete(stateDir, true);
                    }
                    catch (Exception ex)
                    {
                        result.Warnings.Add("清理运行状态目录失败（" + profile.InstanceId + "）：" + ex.Message);
                    }
                    result.RemovedInstanceIds.Add(profile.InstanceId);
                }
            }

            if (options.RemoveUnusedRuntime)
            {
                foreach (var rt in analysis.ExclusiveRuntimeDirectories)
                {
                    try
                    {
                        var full = NormalizePath(rt);
                        if (Directory.Exists(full) && IsPathWithin(full, runtimesRoot))
                        {
                            Directory.Delete(full, true);
                            result.RemovedRuntimeDirectories.Add(full);
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Warnings.Add("清理运行时目录失败（" + rt + "）：" + ex.Message);
                    }
                }
            }

            if (options.DeleteModelFile)
            {
                foreach (var mp in analysis.DeletableModelPaths)
                {
                    try
                    {
                        if (File.Exists(mp))
                        {
                            File.Delete(mp);
                            result.DeletedModelPaths.Add(mp);
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Warnings.Add("删除模型文件失败（" + mp + "）：" + ex.Message);
                    }
                }
            }

            return result;
        }

        public static List<StandaloneCleanupItem> InspectRuntimes(IList<DeploymentProfile> allProfiles)
        {
            var items = new List<StandaloneCleanupItem>();
            if (!Directory.Exists(DeploymentPaths.Runtimes)) return items;

            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (allProfiles != null)
            {
                foreach (var p in allProfiles)
                {
                    if (p != null && !string.IsNullOrWhiteSpace(p.RuntimeDirectory))
                        referenced.Add(NormalizePath(p.RuntimeDirectory));
                }
            }

            foreach (var dir in Directory.GetDirectories(DeploymentPaths.Runtimes))
            {
                var norm = NormalizePath(dir);
                var name = Path.GetFileName(norm);
                if (name.IndexOf(".staging-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var inUse = referenced.Contains(norm);
                var size = ComputeDirectorySize(norm);
                items.Add(new StandaloneCleanupItem
                {
                    Name = name,
                    FullPath = norm,
                    SizeBytes = size,
                    CanDelete = !inUse,
                    StatusText = inUse ? "被已安装实例引用（不可删）" : "未被引用（可安全卸载）"
                });
            }
            return items;
        }

        public static List<StandaloneCleanupItem> InspectModels(IEnumerable<string> ggufPaths, IList<DeploymentProfile> allProfiles)
        {
            var items = new List<StandaloneCleanupItem>();
            if (ggufPaths == null) return items;

            var referencedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var referencedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (allProfiles != null)
            {
                foreach (var p in allProfiles)
                {
                    if (p != null && !string.IsNullOrWhiteSpace(p.ModelPath))
                    {
                        var norm = NormalizePath(p.ModelPath);
                        referencedPaths.Add(norm);
                        referencedNames.Add(Path.GetFileName(norm));
                    }
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in ggufPaths)
            {
                if (string.IsNullOrWhiteSpace(raw) || !File.Exists(raw)) continue;
                var norm = NormalizePath(raw);
                if (!seen.Add(norm)) continue;
                var inUse = referencedPaths.Contains(norm) || referencedNames.Contains(Path.GetFileName(norm));
                long size = 0;
                try { size = new FileInfo(norm).Length; } catch { }
                items.Add(new StandaloneCleanupItem
                {
                    Name = Path.GetFileName(norm),
                    FullPath = norm,
                    SizeBytes = size,
                    CanDelete = !inUse,
                    StatusText = inUse ? "正被已安装实例使用（请先卸载实例）" : "未安装（可删除）"
                });
            }
            return items;
        }

        public static void DeleteStandaloneRuntime(string runtimeDirectory, IList<DeploymentProfile> allProfiles)
        {
            if (string.IsNullOrWhiteSpace(runtimeDirectory)) throw new ArgumentException("运行时路径为空。");
            var full = NormalizePath(runtimeDirectory);
            var root = NormalizePath(DeploymentPaths.Runtimes);
            if (!IsPathWithin(full, root)) throw new InvalidOperationException("拒绝删除受控 runtimes 目录之外的路径：" + full);
            if (allProfiles != null && allProfiles.Any(p => p != null && !string.IsNullOrWhiteSpace(p.RuntimeDirectory) && string.Equals(NormalizePath(p.RuntimeDirectory), full, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("该 llama.cpp 运行时仍被已安装实例引用，不能删除。");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }

        public static void DeleteStandaloneModel(string modelFilePath, IList<DeploymentProfile> allProfiles)
        {
            if (string.IsNullOrWhiteSpace(modelFilePath)) throw new ArgumentException("模型路径为空。");
            var full = NormalizePath(modelFilePath);
            if (!full.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("仅允许删除 .gguf 模型文件。");
            if (allProfiles != null && allProfiles.Any(p => p != null && !string.IsNullOrWhiteSpace(p.ModelPath) && (string.Equals(NormalizePath(p.ModelPath), full, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(p.ModelPath), Path.GetFileName(full), StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("该模型正被已安装实例使用，请先卸载实例后再删除文件。");
            if (File.Exists(full)) File.Delete(full);
        }

        private static long ComputeDirectorySize(string directory)
        {
            long total = 0;
            try
            {
                foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(file).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        private static string NormalizePath(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsPathWithin(string path, string root)
        {
            var p = NormalizePath(path);
            var r = NormalizePath(root);
            return p.Length > r.Length && p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }
}
