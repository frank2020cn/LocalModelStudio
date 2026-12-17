using LocalModelStudio.Domain;

namespace LocalModelStudio.Feasibility
{
    internal sealed class FeasibilityEvaluator
    {
        public FeasibilityResult Evaluate(EnvironmentSnapshot s)
        {
            var plan = new HardwarePlanner().Create(s); var r = new FeasibilityResult { RecommendedContext = plan.ContextSize, HardwarePlan = plan };
            if (s.RamGiB < 16 || s.FreeDiskGiB < 15)
            {
                r.Level = FeasibilityLevel.NotReady; r.Title = "当前不建议部署大型本地模型";
                r.RecommendedModelClass = "1B–3B"; r.RecommendedQuantization = "Q4_K_M";
                if (s.RamGiB < 16) r.Repairs.Add("至少需要 16 GiB RAM，或选择小于 3B 的模型。");
                if (s.FreeDiskGiB < 15) r.Repairs.Add("释放至少 15 GiB 磁盘空间。");
                return r;
            }

            if (s.RamGiB >= 48 && s.VramMiB >= 7000)
            {
                r.Level = FeasibilityLevel.HybridRecommended; r.Title = "适合 CPU + NVIDIA GPU 混合推理";
                r.RecommendedModelClass = "30B–35B MoE"; r.RecommendedQuantization = "IQ4_NL / Q4_K_M";
                r.RecommendedContext = 8192;
                r.Reasons.Add("RAM 可承载量化模型和 CPU MoE experts。");
                r.Reasons.Add("显存可用于非专家层、KV Cache 和局部 GPU offload。");
            }
            else if (s.VramMiB >= 10000)
            {
                r.Level = FeasibilityLevel.GpuRecommended; r.Title = "适合以 GPU 为主的本地推理";
                r.RecommendedModelClass = "7B–14B"; r.RecommendedQuantization = "Q4_K_M / Q5_K_M";
            }
            else if (s.RamGiB >= 32)
            {
                r.Level = s.VramMiB > 0 && IsNvidia(s) ? FeasibilityLevel.HybridRecommended : FeasibilityLevel.CpuOnly;
                r.Title = r.Level == FeasibilityLevel.HybridRecommended ? "可进行 CPU/NVIDIA GPU 混合推理" : "适合 CPU 推理（集成显卡不作为 CUDA 设备）";
                r.RecommendedModelClass = r.Level == FeasibilityLevel.HybridRecommended ? "7B–14B，或低量化 MoE" : "4B–8B 日常使用；14B 可运行但较慢";
                r.RecommendedQuantization = "Q4_K_M / IQ4_NL";
                if (r.Level == FeasibilityLevel.CpuOnly) r.Reasons.Add("32 GiB RAM 可稳定承载常见 4B–8B Q4 模型；大模型需要评估内存余量和 CPU 速度。");
            }
            else
            {
                r.Level = FeasibilityLevel.CpuOnly; r.Title = "建议使用较小的量化模型";
                r.RecommendedModelClass = "3B–7B"; r.RecommendedQuantization = "Q4_K_M";
            }

            if (s.FreeDiskGiB < 40) r.Repairs.Add("建议预留至少 40 GiB，以容纳下载临时文件和运行时。");
            if (plan.Backend == InferenceBackend.Cpu) r.Repairs.Add("未检测到受支持的独立计算后端；将使用 CPU。集显共享显存不计为独立 VRAM。");
            else if (plan.Backend == InferenceBackend.Vulkan) r.Repairs.Add("未使用 CUDA；将实测 Vulkan，若设备初始化或模型加载失败则自动回退 CPU。");
            if (r.Level != FeasibilityLevel.NotReady)
            {
                if (plan.Backend == InferenceBackend.Vulkan)
                {
                    r.Level = FeasibilityLevel.HybridRecommended; r.Title = "可尝试 " + plan.BackendLabel + " 加速（失败自动回退 CPU）";
                    r.RecommendedModelClass = "最高约 " + plan.RecommendedParametersB.ToString("0") + "B 日常推荐"; r.RecommendedQuantization = "Q4_K_M / IQ4_NL";
                }
                foreach (var reason in plan.Reasons) if (!r.Reasons.Contains(reason)) r.Reasons.Add(reason);
            }
            return r;
        }

        private static bool IsNvidia(EnvironmentSnapshot s) { return !string.IsNullOrWhiteSpace(s.GpuName) && s.GpuName.IndexOf("NVIDIA", System.StringComparison.OrdinalIgnoreCase) >= 0; }
    }
}

