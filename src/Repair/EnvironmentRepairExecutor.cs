using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using LocalModelStudio.Runtime;
using Microsoft.Win32;
using System;
using System.IO;
namespace LocalModelStudio.Repair
{
    internal sealed class RepairState { public string Status { get; set; } public bool IsHealthy { get; set; } public bool CanRunNow { get; set; } public string Detail { get; set; } }
    internal sealed class EnvironmentRepairExecutor
    {
        public RepairState Inspect(RepairAction action, EnvironmentSnapshot environment, DeploymentProfile profile)
        {
            if (action.Id == "runtime-directory")
            {
                var hasExternalModels = !string.IsNullOrWhiteSpace(ModelStorageSettings.LoadRawWithoutFallback()) && Directory.Exists(ModelStorageSettings.LoadRawWithoutFallback());
                var hasExternalRuntimes = environment != null && environment.DiscoveredRuntimes.Count > 0;
                var runtimeReady = Directory.Exists(DeploymentPaths.Runtimes) || hasExternalRuntimes;
                var modelReady = Directory.Exists(DeploymentPaths.Models) || hasExternalModels || (environment != null && environment.DiscoveredModelDirectories.Count > 0);
                var managedReady = Directory.Exists(DeploymentPaths.Managed);
                var ok = runtimeReady && managedReady && modelReady;
                var detail = ok
                    ? "运行时：" + (Directory.Exists(DeploymentPaths.Runtimes) ? DeploymentPaths.Runtimes : environment.DiscoveredRuntimes[0]) + "；实例：" + DeploymentPaths.Managed
                    : "部分工作目录尚未创建（运行时/模型/实例），点击“修复”或使用一键部署时将自动初始化。";
                return State(ok ? "正常" : "需修复", ok, !ok, detail);
            }
            if (action.Id == "vc-runtime") { var ok = HasVcRuntime(); return State(ok ? "正常" : "待验证", ok, false, ok ? "检测到 VC++ x64 Runtime。" : "仅在 llama.cpp 报告缺少运行库时安装，需使用微软官方安装包。"); }
            if (action.Id == "firewall")
            {
                var firewall = new FirewallManager(); var rules = firewall.FindLanRules();
                if (profile == null)
                {
                    if (rules.Count == 0) return State(string.IsNullOrEmpty(firewall.LastInspectionError) ? "未配置（可选）" : "检测失败", string.IsNullOrEmpty(firewall.LastInspectionError), false, string.IsNullOrEmpty(firewall.LastInspectionError) ? "未发现面向 llama-server.exe 的 LocalSubnet TCP 入站规则。" : "防火墙只读检测失败：" + firewall.LastInspectionError);
                    var rule = rules[0]; var names = string.Join("、", rules.ConvertAll(x => "“" + x.Name + "”（TCP " + x.Port + "）").ToArray()); return State(rules.Exists(x => x.IsListening) ? "监听正常" : "已配置", true, false, "检测到实际规则：" + names + "；" + (rules.Exists(x => x.IsListening) ? "其中至少一个端口正在局域网地址监听。" : "服务当前未运行或未在局域网地址监听。"));
                }
                if (!profile.AllowLan) return State("实例未启用", true, false, rules.Count > 0 ? "当前实例关闭 LAN；系统中另有已配置的 LocalSubnet 规则。" : "当前实例仅监听 127.0.0.1。");
                var matching = firewall.FindMatchingRule(profile); var ok = matching != null;
                return State(ok ? (matching.IsListening ? "监听正常" : "已配置") : "需修复", ok, !ok, ok ? "实际规则“" + matching.Name + "”有效：LocalSubnet TCP " + matching.Port + "；" + (matching.IsListening ? "服务正在 LAN 地址监听。" : "服务当前未运行。") : "实例已启用 LAN，但端口、程序路径或 LocalSubnet 规则不匹配。");
            }
            if (action.Id == "cpu-runtime") return State(string.IsNullOrEmpty(environment.GpuName) ? "可用" : "不适用", true, false, "CPU 后端不需要系统级修复。");
            if (action.Id == "powershell") { var ok = ToolFound(environment, "powershell.exe"); return State(ok ? "正常" : "需人工", ok, false, ok ? environment.Tools["powershell.exe"] : "请从微软官方来源安装 PowerShell。"); }
            if (action.Id == "git") { var ok = ToolFound(environment, "git.exe"); return State(ok ? "正常" : "缺失（可自动安装）", ok, false, ok ? environment.Tools["git.exe"] : "未找到 Git；点击“修复”可自动从官方 GitHub 下载并解压便携版 MinGit 到独立 tools 目录。"); }
            if (action.Id == "python") { var ok = ToolFound(environment, "python.exe") || ToolFound(environment, "py.exe"); return State(ok ? "正常" : "缺失（可自动安装）", ok, false, ok ? "已检测到 Python 解释器或启动器。" : "未找到 Python；点击“修复”可自动从 Python 官方下载并解压便携版到独立 tools 目录。"); }
            if (action.Id == "nvidia-driver")
            {
                var ok = ToolFound(environment, "nvidia-smi.exe");
                if (!ok && !environment.HasNvidiaGpu)
                    return State("不适用", true, false, "非 NVIDIA 平台，无需 nvidia-smi.exe。");
                return State(ok ? "正常" : "需人工", ok, false, ok ? environment.Tools["nvidia-smi.exe"] : "检测到 NVIDIA GPU 但未找到 nvidia-smi.exe，请安装或修复 NVIDIA 官方驱动。");
            }
            if (action.Id == "disk-space") { var ok = environment.FreeDiskGiB >= 40; return State(ok ? "正常" : "需人工", ok, false, "当前可用 " + environment.FreeDiskGiB.ToString("0.0") + " GiB；不会自动删除用户文件。"); }
            if (action.Id == "driver") return State("按需", true, false, "当前 CUDA 运行正常时不升级驱动。");
            return State("未知", false, false, action.Description);
        }
        public string ExecuteSafe(RepairAction action)
        {
            if (action.Id != "runtime-directory") throw new InvalidOperationException("该项目不能作为无确认安全修复执行。");
            foreach (var path in new[] { DeploymentPaths.Runtimes, DeploymentPaths.Models, DeploymentPaths.Managed, Path.Combine(DeploymentPaths.ProjectRoot, "artifacts"), Path.Combine(DeploymentPaths.ProjectRoot, "downloads") }) Directory.CreateDirectory(path);
            return "独立运行目录已创建或确认存在。";
        }
        private static bool ToolFound(EnvironmentSnapshot e, string name) { return e.Tools.ContainsKey(name) && !string.Equals(e.Tools[name], "未找到", StringComparison.OrdinalIgnoreCase); }
        private static bool HasVcRuntime()
        {
            try { using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64")) return key != null && Convert.ToInt32(key.GetValue("Installed", 0)) == 1; } catch { return false; }
        }
        private static RepairState State(string status, bool healthy, bool canRun, string detail) { return new RepairState { Status = status, IsHealthy = healthy, CanRunNow = canRun, Detail = detail }; }
    }
}
