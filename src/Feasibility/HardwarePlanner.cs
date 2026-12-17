using LocalModelStudio.Domain;
using System;
using System.Collections.Generic;

namespace LocalModelStudio.Feasibility
{
    internal enum InferenceBackend { Cpu, Cuda, Vulkan }

    internal sealed class HardwarePlan
    {
        public InferenceBackend Backend { get; set; }
        public string BackendLabel { get; set; }
        public string RuntimeBackend { get; set; }
        public bool AccelerationTentative { get; set; }
        public int ContextSize { get; set; }
        public string CacheTypeK { get; set; }
        public string CacheTypeV { get; set; }
        public int GpuLayers { get; set; }
        public double ReservedRamGiB { get; set; }
        public double MaximumModelGiB { get; set; }
        public double RecommendedParametersB { get; set; }
        public List<string> Reasons { get; private set; }
        public HardwarePlan() { Reasons = new List<string>(); }
    }

    internal sealed class HardwarePlanner
    {
        public HardwarePlan Create(EnvironmentSnapshot environment)
        {
            var adapter = environment.DisplayAdapterName ?? ""; var cuda = environment.GpuName ?? "";
            var nvidia = cuda.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
            var amd = adapter.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || adapter.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0;
            var intelArc = adapter.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 && adapter.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;
            var plan = new HardwarePlan { ContextSize = environment.RamGiB >= 16 ? 8192 : 4096, CacheTypeK = "q8_0", ReservedRamGiB = Math.Max(6, environment.RamGiB * 0.25) };
            plan.MaximumModelGiB = Math.Max(2, environment.RamGiB - plan.ReservedRamGiB);
            if (nvidia)
            {
                plan.Backend = InferenceBackend.Cuda; plan.BackendLabel = "NVIDIA CUDA"; plan.RuntimeBackend = "cuda12.4"; plan.CacheTypeV = "q8_0"; plan.GpuLayers = -1; plan.AccelerationTentative = true;
                plan.RecommendedParametersB = environment.RamGiB >= 48 ? 35 : environment.RamGiB >= 24 ? 14 : 8; plan.Reasons.Add("检测到 NVIDIA CUDA 设备；启动后仍需由设备日志证明 GPU 实际参与推理。");
            }
            else if (amd || intelArc)
            {
                plan.Backend = InferenceBackend.Vulkan; plan.BackendLabel = amd ? "AMD Vulkan" : "Intel Arc Vulkan"; plan.RuntimeBackend = "vulkan"; plan.CacheTypeV = "f16"; plan.GpuLayers = -1; plan.AccelerationTentative = true;
                plan.RecommendedParametersB = environment.RamGiB >= 48 ? 20 : environment.RamGiB >= 32 ? 8 : 4; plan.Reasons.Add("检测到兼容 Vulkan 的候选显卡；首次加载失败时自动回退 CPU。");
            }
            else
            {
                plan.Backend = InferenceBackend.Cpu; plan.BackendLabel = "CPU"; plan.RuntimeBackend = "cpu"; plan.CacheTypeV = "f16"; plan.GpuLayers = 0; plan.AccelerationTentative = false;
                plan.RecommendedParametersB = environment.RamGiB >= 48 ? 14 : environment.RamGiB >= 32 ? 8 : environment.RamGiB >= 16 ? 4 : 3; plan.Reasons.Add("未发现已支持的独立计算后端；使用兼容性最高的 CPU 运行时。");
            }
            return plan;
        }
    }
}
