using LocalModelStudio.Domain;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Reflection;
using LocalModelStudio.Feasibility;

namespace LocalModelStudio.Catalog
{
    internal sealed class ModelCatalogService
    {
        public ModelCatalog Load(string path)
        {
            string json;
            if (File.Exists(path)) json = File.ReadAllText(path, Encoding.UTF8);
            else
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LocalModelStudio.catalogs.models.json"))
                {
                    if (stream == null) throw new FileNotFoundException("外部模型清单不存在，程序内置清单也不可用。请求路径：" + path, path);
                    using (var reader = new StreamReader(stream, Encoding.UTF8, true)) json = reader.ReadToEnd();
                }
            }
            var catalog = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<ModelCatalog>(json);
            if (catalog == null || catalog.Models == null) throw new InvalidDataException("模型清单格式无效。来源：" + path);
            foreach (var model in catalog.Models) Validate(model);
            return catalog;
        }

        public List<ModelRecommendation> Recommend(ModelCatalog catalog, EnvironmentSnapshot environment)
        {
            var results = new List<ModelRecommendation>();
            var plan = new HardwarePlanner().Create(environment);
            foreach (var model in catalog.Models)
            {
                var sizeGiB = model.SizeBytes / 1073741824.0;
                if (environment.RamGiB < model.MinimumRamGiB) continue;
                if (environment.FreeDiskGiB < sizeGiB * 1.15) continue;
                if (sizeGiB > plan.MaximumModelGiB) continue;

                var item = new ModelRecommendation { Model = model, Score = 40 };

                if (environment.RamGiB >= model.RecommendedRamGiB)
                {
                    item.Score += 18;
                    item.Reasons.Add("RAM 达到推荐容量。");
                }
                else
                {
                    item.Score += 4;
                    item.Reasons.Add("RAM 达到最低容量，应降低 Context。");
                }

                // 依据首页检测到的硬件方案评估实际运行性能与卸载能力
                var estimatedRequiredMiB = sizeGiB * 1024.0 + 1024.0;
                if (plan.Backend != InferenceBackend.Cpu && environment.VramMiB > 0)
                {
                    if (estimatedRequiredMiB <= environment.VramMiB)
                    {
                        item.Score += 22;
                        item.Reasons.Add("可完整放入独立显存，" + plan.BackendLabel + " 推理速度最佳。");
                    }
                    else if (model.IsMoe && environment.RamGiB >= model.RecommendedRamGiB && environment.VramMiB >= 4096)
                    {
                        item.Score += 15;
                        item.Reasons.Add("MoE 架构支持注意力层进显存 + CPU 专家混合推理，内存余量充足。");
                    }
                    else if (environment.VramMiB >= model.RecommendedVramMiB)
                    {
                        item.Score += 16;
                        item.Reasons.Add("显存达到推荐值，可承担主要层 GPU offload。");
                    }
                    else
                    {
                        item.Score -= 10;
                        item.Reasons.Add("超出独立显存容量，部分权重需走系统内存，速度将下降。");
                    }
                }
                else
                {
                    if (sizeGiB <= 4.8)
                    {
                        item.Score += 16;
                        item.Reasons.Add("体积轻量，适合 " + plan.BackendLabel + " 模式流畅生成。");
                    }
                    else if (model.IsMoe && environment.RamGiB >= model.RecommendedRamGiB)
                    {
                        item.Score += 8;
                        item.Reasons.Add("MoE 激活参数较少，" + plan.BackendLabel + " 模式内存带宽压力相对可控。");
                    }
                    else if (model.ParameterCountB <= plan.RecommendedParametersB)
                    {
                        item.Score += 10;
                        item.Reasons.Add("符合当前 " + plan.BackendLabel + " 主机算力规模。");
                    }
                    else
                    {
                        item.Score -= 18;
                        item.Reasons.Add("纯 " + plan.BackendLabel + " 运行较重，首字与生成速度偏慢。");
                    }
                }

                if (model.ParameterCountB > plan.RecommendedParametersB)
                {
                    item.Score -= model.IsMoe ? 6 : 22;
                    item.Reasons.Add("可装入内存，但超过首页推荐规模（" + plan.RecommendedParametersB.ToString("0") + "B）。");
                }
                else
                {
                    var utilRatio = Math.Min(1.0, model.ParameterCountB / Math.Max(1.0, plan.RecommendedParametersB));
                    var fitBonus = plan.Backend == InferenceBackend.Cpu
                        ? (int)Math.Round(10.0 * (1.0 - utilRatio * 0.4))
                        : (int)Math.Round(6.0 + 6.0 * utilRatio);
                    item.Score += fitBonus;
                    item.Reasons.Add("参数规模契合首页硬件方案。");
                }

                if (string.Equals(model.Quantization, "IQ4_NL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(model.Quantization, "Q4_K_M", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(model.Quantization, "Q4_K_S", StringComparison.OrdinalIgnoreCase))
                {
                    item.Score += 6;
                }
                else if (string.Equals(model.Quantization, "Q4_0", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(model.Quantization, "Q5_K_M", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(model.Quantization, "IQ4_XS", StringComparison.OrdinalIgnoreCase))
                {
                    item.Score += 4;
                }

                if (model.IsDownloadEnabled) item.Score += 4;
                if (model.RequiresAuthentication)
                {
                    item.Score -= 25;
                    item.Reasons.Add("需要登录并接受许可证，当前不能直接下载。");
                }
                else if (string.Equals(model.SourceTier, "Official", StringComparison.OrdinalIgnoreCase))
                {
                    item.Score += 3;
                    item.Reasons.Add("官方发布且哈希已验证。");
                }
                else if (string.Equals(model.SourceTier, "VerifiedCommunity", StringComparison.OrdinalIgnoreCase))
                {
                    item.Score += 1;
                    item.Reasons.Add("社区量化来源可追溯且哈希已验证。");
                }
                else
                {
                    item.Reasons.Add("本地运行已审计，下载来源尚未完成验证。");
                }

                results.Add(item);
            }

            return results
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Model.ParameterCountB <= plan.RecommendedParametersB)
                .ThenBy(x => x.Model.SizeBytes)
                .ToList();
        }

        private static void Validate(ModelEntry model)
        {
            if (string.IsNullOrWhiteSpace(model.Id) || string.IsNullOrWhiteSpace(model.FileName)) throw new InvalidDataException("模型条目缺少 id 或 fileName。");
            if (model.SourceTier != "Official" && model.SourceTier != "VerifiedCommunity" && model.SourceTier != "LocalAudited") throw new InvalidDataException(model.Id + " 的 sourceTier 无效。");
            if (model.SizeBytes <= 0) throw new InvalidDataException(model.Id + " 的 sizeBytes 无效。");
            if (model.ParameterCountB <= 0) throw new InvalidDataException(model.Id + " 的 parameterCountB 无效。");
            if (string.IsNullOrWhiteSpace(model.Sha256) || model.Sha256.Length != 64) throw new InvalidDataException(model.Id + " 缺少有效 SHA-256。");
            if (model.IsDownloadEnabled && (model.DownloadUrls == null || model.DownloadUrls.Count == 0)) throw new InvalidDataException(model.Id + " 没有下载来源。");
            if (model.IsDownloadEnabled && string.IsNullOrWhiteSpace(model.ProvenanceUrl)) throw new InvalidDataException(model.Id + " 缺少可追溯的发布页。");
            if (model.IsDownloadEnabled && model.Sha256.Trim('0').Length == 0) throw new InvalidDataException(model.Id + " 不能使用占位 SHA-256。");
        }
    }
}

