using LocalModelStudio.Catalog;
using LocalModelStudio.Downloads;
using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using LocalModelStudio.Feasibility;
using LocalModelStudio.Hardware;
using LocalModelStudio.Repair;
using LocalModelStudio.Runtime;
using LocalModelStudio.Benchmarking;
using LocalModelStudio.Diagnostics;
using LocalModelStudio.Validation;
using LocalModelStudio.Automation;
using LocalModelStudio.Updates;
using System.Linq;
using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LocalModelStudio.App
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiFlag);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext((IntPtr)(-4))) return;
            }
            catch { }
            try
            {
                if (SetProcessDpiAwareness(2) == 0) return;
            }
            catch { }
            try { SetProcessDPIAware(); }
            catch { }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            EnableDpiAwareness();
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            if (args.Length == 2 && string.Equals(args[0], "--scan-report", StringComparison.OrdinalIgnoreCase))
            {
                var snapshot = new WindowsEnvironmentProbe().Capture();
                var result = new FeasibilityEvaluator().Evaluate(snapshot);
                var json = new JavaScriptSerializer().Serialize(new { Environment = snapshot, Feasibility = result });
                File.WriteAllText(Path.GetFullPath(args[1]), json, new UTF8Encoding(false));
                return;
            }
            if (args.Length == 3 && string.Equals(args[0], "--m2-report", StringComparison.OrdinalIgnoreCase))
            {
                var snapshot = new WindowsEnvironmentProbe().Capture();
                var feasibility = new FeasibilityEvaluator().Evaluate(snapshot);
                var repairs = new EnvironmentRepairPlanner().Create(snapshot, feasibility);
                var catalogService = new ModelCatalogService();
                var catalog = catalogService.Load(Path.GetFullPath(args[2]));
                var recommendations = catalogService.Recommend(catalog, snapshot);
                var json = new JavaScriptSerializer().Serialize(new { Environment = snapshot, Feasibility = feasibility, RepairPlan = repairs, Recommendations = recommendations });
                File.WriteAllText(Path.GetFullPath(args[1]), json, new UTF8Encoding(false));
                return;
            }
            if (args.Length == 6 && string.Equals(args[0], "--download", StringComparison.OrdinalIgnoreCase))
            {
                using (var downloader = new ResumableDownloader())
                {
                    downloader.DownloadAsync(new DownloadRequest
                    {
                        Source = new Uri(args[1]), Destination = Path.GetFullPath(args[2]), Sha256 = args[3], Segments = int.Parse(args[4])
                    }, null, CancellationToken.None).GetAwaiter().GetResult();
                }
                File.WriteAllText(Path.GetFullPath(args[5]), "ok", new UTF8Encoding(false));
                return;
            }
            if (args.Length == 3 && string.Equals(args[0], "--deploy", StringComparison.OrdinalIgnoreCase))
            {
                var request = new JavaScriptSerializer().Deserialize<DeploymentRequest>(File.ReadAllText(Path.GetFullPath(args[1]), Encoding.UTF8));
                var profile = new DeploymentBuilder().Create(request, new WindowsEnvironmentProbe().Capture());
                File.WriteAllText(Path.GetFullPath(args[2]), new JavaScriptSerializer().Serialize(profile), new UTF8Encoding(false));
                return;
            }
            if (args.Length == 4 && string.Equals(args[0], "--service", StringComparison.OrdinalIgnoreCase))
            {
                var profile = new DeploymentBuilder().Load(Path.GetFullPath(args[2]));
                using (var service = new ManagedLlamaService())
                {
                    object result;
                    if (string.Equals(args[1], "start", StringComparison.OrdinalIgnoreCase)) { var process = service.Start(profile); process.Dispose(); var healthy = service.WaitForHealthyAsync(profile, TimeSpan.FromMinutes(3)).GetAwaiter().GetResult(); var status = service.GetStatusAsync(profile).GetAwaiter().GetResult(); result = new { Started = healthy, ProcessId = status.ProcessId, Adjustment = service.LastStartupAdjustment }; }
                    else if (string.Equals(args[1], "stop", StringComparison.OrdinalIgnoreCase)) result = new { Stopped = service.Stop(profile) };
                    else if (string.Equals(args[1], "status", StringComparison.OrdinalIgnoreCase)) result = service.GetStatusAsync(profile).GetAwaiter().GetResult();
                    else throw new ArgumentException("未知服务操作：" + args[1]);
                    File.WriteAllText(Path.GetFullPath(args[3]), new JavaScriptSerializer().Serialize(result), new UTF8Encoding(false));
                }
                return;
            }
            if (args.Length == 3 && string.Equals(args[0], "--benchmark", StringComparison.OrdinalIgnoreCase))
            {
                var output = Path.GetFullPath(args[2]); Directory.CreateDirectory(output);
                try
                {
                    var profile = new DeploymentBuilder().Load(Path.GetFullPath(args[1]));
                    var report = new BenchmarkRunner().RunAsync(profile).GetAwaiter().GetResult();
                    BenchmarkReportWriter.Write(report, output);
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(output, "benchmark-error.txt"), ex.ToString(), new UTF8Encoding(false));
                    throw;
                }
                return;
            }
            if (args.Length == 3 && string.Equals(args[0], "--tune", StringComparison.OrdinalIgnoreCase))
            {
                var output = Path.GetFullPath(args[2]); Directory.CreateDirectory(output);
                try { var profile = new DeploymentBuilder().Load(Path.GetFullPath(args[1])); var report = new TuningRunner().RunAsync(profile).GetAwaiter().GetResult(); TuningRunner.Write(report, output); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(output, "tuning-error.txt"), ex.ToString(), new UTF8Encoding(false)); throw; }
                return;
            }
            if (args.Length == 4 && string.Equals(args[0], "--diagnostics", StringComparison.OrdinalIgnoreCase))
            {
                var profile = new DeploymentBuilder().Load(Path.GetFullPath(args[1])); DiagnosticBundle.Create(profile, new WindowsEnvironmentProbe().Capture(), Path.GetFullPath(args[2]), Path.GetFullPath(args[3])); return;
            }
            if (args.Length == 2 && string.Equals(args[0], "--validate-matrix", StringComparison.OrdinalIgnoreCase))
            {
                var report = HardwareMatrixValidator.Run(); HardwareMatrixValidator.Write(report, Path.GetFullPath(args[1])); if (!report.Passed) Environment.ExitCode = 2; return;
            }
            if (args.Length == 2 && string.Equals(args[0], "--repair-report", StringComparison.OrdinalIgnoreCase))
            {
                var snapshot = new WindowsEnvironmentProbe().Capture(); var feasibility = new FeasibilityEvaluator().Evaluate(snapshot); var plan = new EnvironmentRepairPlanner().Create(snapshot, feasibility); var executor = new EnvironmentRepairExecutor();
                var rows = new System.Collections.Generic.List<object>(); foreach (var action in plan.Actions) rows.Add(new { Action = action, State = executor.Inspect(action, snapshot, null) });
                File.WriteAllText(Path.GetFullPath(args[1]), new JavaScriptSerializer().Serialize(new { Environment = snapshot, Repairs = rows }), new UTF8Encoding(false)); return;
            }
            if (args.Length == 2 && string.Equals(args[0], "--repair-safe", StringComparison.OrdinalIgnoreCase))
            {
                var snapshot = new WindowsEnvironmentProbe().Capture(); var feasibility = new FeasibilityEvaluator().Evaluate(snapshot); var plan = new EnvironmentRepairPlanner().Create(snapshot, feasibility); var executor = new EnvironmentRepairExecutor(); var completed = new System.Collections.Generic.List<string>();
                foreach (var action in plan.Actions) { var state = executor.Inspect(action, snapshot, null); if (action.Risk == RepairRisk.Safe && state.CanRunNow) { executor.ExecuteSafe(action); completed.Add(action.Id); } }
                File.WriteAllText(Path.GetFullPath(args[1]), new JavaScriptSerializer().Serialize(new { Completed = completed }), new UTF8Encoding(false)); return;
            }
            if (args.Length == 5 && string.Equals(args[0], "--auto-resolve", StringComparison.OrdinalIgnoreCase))
            {
                var catalog = new ModelCatalogService().Load(Path.GetFullPath(args[3])); var model = catalog.Models.FirstOrDefault(x => string.Equals(x.Id, args[1], StringComparison.OrdinalIgnoreCase)); if (model == null) throw new InvalidDataException("模型目录中不存在指定 ID。");
                var selection = new AutoDeploymentResolver().Resolve(model, Path.GetFullPath(args[2]), new WindowsEnvironmentProbe().Capture()); File.WriteAllText(Path.GetFullPath(args[4]), new JavaScriptSerializer().Serialize(selection), new UTF8Encoding(false)); return;
            }
            if (args.Length == 2 && string.Equals(args[0], "--discover-models", StringComparison.OrdinalIgnoreCase))
            {
                var snapshot = new WindowsEnvironmentProbe().Capture(); var discovery = new HuggingFaceDiscoveryService(); var models = discovery.DiscoverAsync(snapshot).GetAwaiter().GetResult(); var catalog = new ModelCatalog(); foreach (var model in models) catalog.Models.Add(model); var recommendations = new ModelCatalogService().Recommend(catalog, snapshot);
                File.WriteAllText(Path.GetFullPath(args[1]), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new { Environment = snapshot, Models = models, Recommendations = recommendations, Errors = discovery.Errors }), new UTF8Encoding(false)); return;
            }
            if (args.Length == 3 && string.Equals(args[0], "--install-runtime", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var snapshot = new WindowsEnvironmentProbe().Capture();
                    if (string.Equals(args[1], "cpu", StringComparison.OrdinalIgnoreCase)) { snapshot.GpuName = ""; snapshot.DisplayAdapterName = ""; }
                    else if (string.Equals(args[1], "vulkan", StringComparison.OrdinalIgnoreCase)) { snapshot.GpuName = ""; snapshot.DisplayAdapterName = "AMD Radeon"; }
                    else if (string.Equals(args[1], "cuda", StringComparison.OrdinalIgnoreCase)) snapshot.GpuName = "NVIDIA GPU";
                    else if (!string.Equals(args[1], "auto", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("运行时类型只支持 auto、cpu、cuda 或 vulkan。");
                    var result = new OfficialRuntimeInstaller().InstallAsync(snapshot, null, CancellationToken.None).GetAwaiter().GetResult();
                    File.WriteAllText(Path.GetFullPath(args[2]), new JavaScriptSerializer().Serialize(result), new UTF8Encoding(false)); return;
                }
                catch (Exception ex) { File.WriteAllText(Path.GetFullPath(args[2]), new JavaScriptSerializer().Serialize(new { Error = ex.ToString() }), new UTF8Encoding(false)); Environment.ExitCode = 2; return; }
            }
            if (args.Length == 1 && string.Equals(args[0], "--version", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(AppInfo.Version);
                return;
            }
            if ((args.Length == 2 || args.Length == 3) && string.Equals(args[0], "--check-update", StringComparison.OrdinalIgnoreCase))
            {
                var repoUrl = args.Length == 3 ? args[2] : AppUpdateService.LoadRepoUrl();
                var updateResult = AppUpdateService.CheckLatestAsync(repoUrl, CancellationToken.None).GetAwaiter().GetResult();
                File.WriteAllText(Path.GetFullPath(args[1]), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(updateResult), new UTF8Encoding(false));
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(new WindowsEnvironmentProbe(), new FeasibilityEvaluator()));
        }
    }
}

