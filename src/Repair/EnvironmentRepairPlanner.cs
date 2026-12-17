using LocalModelStudio.Domain;

namespace LocalModelStudio.Repair
{
    internal sealed class EnvironmentRepairPlanner
    {
        public RepairPlan Create(EnvironmentSnapshot environment, FeasibilityResult feasibility)
        {
            var plan = new RepairPlan();

            if (environment.Tools.ContainsKey("powershell.exe") && environment.Tools["powershell.exe"] == "未找到")
                plan.Actions.Add(Action("powershell", "安装 PowerShell", "缺少部署脚本运行环境。", RepairRisk.ManualOnly, true, false));
            if (!environment.Tools.ContainsKey("git.exe") || environment.Tools["git.exe"] == "未找到")
                plan.Actions.Add(Action("git", "安装 Git", "可选开发工具；模型运行本身不依赖 Git。", RepairRisk.ConfirmationRequired, false, false));
            if ((!environment.Tools.ContainsKey("python.exe") || environment.Tools["python.exe"] == "未找到") && (!environment.Tools.ContainsKey("py.exe") || environment.Tools["py.exe"] == "未找到"))
                plan.Actions.Add(Action("python", "安装 Python", "可选开发工具；预编译 llama.cpp 与 GGUF 部署不依赖 Python。", RepairRisk.ConfirmationRequired, false, false));

            if (string.IsNullOrEmpty(environment.GpuName))
                plan.Actions.Add(Action("cpu-runtime", "使用 CPU 运行时", "未检测到可用的 NVIDIA GPU，将选择 llama.cpp CPU 后端。", RepairRisk.Safe, false, true));
            else if (!environment.Tools.ContainsKey("nvidia-smi.exe") || environment.Tools["nvidia-smi.exe"] == "未找到")
                plan.Actions.Add(Action("nvidia-driver", "修复 NVIDIA 驱动", "检测到 NVIDIA GPU，但 nvidia-smi 不可用。", RepairRisk.ManualOnly, true, false));

            if (environment.FreeDiskGiB < 40)
                plan.Actions.Add(Action("disk-space", "释放磁盘空间", "建议至少预留 40 GiB 供模型、分片下载和运行时使用。", RepairRisk.ManualOnly, true, false));

            plan.Actions.Add(Action("runtime-directory", "创建独立运行目录", "为模型、运行时、日志和状态创建相互分离的目录。", RepairRisk.Safe, true, true));
            plan.Actions.Add(Action("vc-runtime", "检查 Visual C++ Runtime", "只有在 llama.cpp 启动检测证实缺失时才安装微软官方运行库。", RepairRisk.AdministratorRequired, false, true));
            plan.Actions.Add(Action("firewall", "配置局域网防火墙", "默认不执行；仅当用户启用局域网访问时创建 LocalSubnet 规则。", RepairRisk.AdministratorRequired, false, true));
            plan.Actions.Add(Action("driver", "NVIDIA 驱动升级", "不自动执行。只在当前驱动无法运行已选 llama.cpp CUDA 版本时建议。", RepairRisk.ManualOnly, false, false));
            return plan;
        }

        private static RepairAction Action(string id, string title, string description, RepairRisk risk, bool required, bool automate)
        {
            return new RepairAction { Id = id, Title = title, Description = description, Risk = risk, IsRequired = required, CanAutomate = automate };
        }
    }
}

