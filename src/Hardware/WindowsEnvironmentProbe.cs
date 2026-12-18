using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace LocalModelStudio.Hardware
{
    internal sealed class WindowsEnvironmentProbe
    {
        public EnvironmentSnapshot Capture()
        {
            var result = new EnvironmentSnapshot { CapturedAt = DateTime.Now };
            ReadWindows(result);
            ReadWmi(result);
            ReadDisplayAdapter(result);
            ReadNvidia(result);
            ReadComputeEcosystems(result);
            ReadDisk(result);
            ReadTools(result);
            ReadDiscoveredHostPaths(result);
            return result;
        }

        private static void ReadDiscoveredHostPaths(EnvironmentSnapshot result)
        {
            try
            {
                System.Collections.Generic.List<string> runtimes;
                System.Collections.Generic.List<string> models;
                HostPathScanner.DiscoverHostPaths(null, out runtimes, out models);
                result.DiscoveredRuntimes.AddRange(runtimes);
                result.DiscoveredModelDirectories.AddRange(models);
            }
            catch { }
        }

        private static void ReadDisplayAdapter(EnvironmentSnapshot result)
        {
            try
            {
                using (var search = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController"))
                foreach (ManagementObject item in search.Get())
                {
                    var name = Convert.ToString(item["Name"]).Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var drv = Convert.ToString(item["DriverVersion"]).Trim();
                    var label = string.IsNullOrWhiteSpace(drv) ? name : (name + " (驱动 " + drv + ")");
                    if (name.IndexOf("Microsoft Basic", StringComparison.OrdinalIgnoreCase) < 0)
                        result.DisplayAdapters.Add(label);

                    if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) result.HasNvidiaGpu = true;
                    if (name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("ATI ", StringComparison.OrdinalIgnoreCase) >= 0) result.HasAmdGpu = true;
                    if (name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0) result.HasIntelGpu = true;

                    if (string.IsNullOrWhiteSpace(result.DisplayAdapterName) || name.IndexOf("Microsoft Basic", StringComparison.OrdinalIgnoreCase) < 0) result.DisplayAdapterName = name;
                }
            }
            catch (Exception ex) { result.Warnings.Add("显示适配器读取失败: " + ex.Message); }
        }

        private static void ReadWindows(EnvironmentSnapshot result)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    var name = Convert.ToString(key.GetValue("ProductName"));
                    var display = Convert.ToString(key.GetValue("DisplayVersion"));
                    var build = Convert.ToString(key.GetValue("CurrentBuildNumber"));
                    result.WindowsVersion = name + " " + display + " (" + build + ") x64";
                }
            }
            catch { result.WindowsVersion = Environment.OSVersion.VersionString; }
        }

        private static void ReadWmi(EnvironmentSnapshot result)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    result.CpuName = Convert.ToString(key.GetValue("ProcessorNameString")).Trim();
                result.LogicalProcessors = Environment.ProcessorCount;
            }
            catch (Exception ex) { result.Warnings.Add("CPU 注册表读取失败: " + ex.Message); }

            try
            {
                var memory = new MemoryStatusEx();
                if (GlobalMemoryStatusEx(memory)) result.RamGiB = memory.TotalPhysical / 1073741824.0;
            }
            catch (Exception ex) { result.Warnings.Add("RAM Win32 读取失败: " + ex.Message); }

            if (!string.IsNullOrEmpty(result.CpuName) && result.RamGiB > 0) return;
            try
            {
                using (var search = new ManagementObjectSearcher("SELECT Name,NumberOfLogicalProcessors FROM Win32_Processor"))
                foreach (ManagementObject item in search.Get())
                {
                    result.CpuName = Convert.ToString(item["Name"]).Trim();
                    result.LogicalProcessors += Convert.ToInt32(item["NumberOfLogicalProcessors"]);
                }
            }
            catch (Exception ex) { result.Warnings.Add("CPU 读取失败: " + ex.Message); }

            try
            {
                using (var search = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                foreach (ManagementObject item in search.Get()) result.RamGiB = Convert.ToDouble(item["TotalPhysicalMemory"]) / 1073741824.0;
            }
            catch (Exception ex) { result.Warnings.Add("RAM 读取失败: " + ex.Message); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private sealed class MemoryStatusEx
        {
            public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx));
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

        private static void ReadNvidia(EnvironmentSnapshot result)
        {
            var smi = FindExecutable("nvidia-smi.exe");
            if (smi == null)
            {
                if (result.HasNvidiaGpu) result.Warnings.Add("检测到 NVIDIA GPU 但未找到 nvidia-smi，请安装或修复 NVIDIA 驱动。");
                return;
            }
            try
            {
                var output = Run(smi, "--query-gpu=name,memory.total,driver_version --format=csv,noheader,nounits", 5000);
                var values = output.Trim().Split(',');
                if (values.Length >= 3)
                {
                    result.HasNvidiaGpu = true;
                    result.GpuName = values[0].Trim();
                    result.DisplayAdapterName = result.GpuName;
                    int vram; int.TryParse(values[1].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out vram); result.VramMiB = vram;
                    result.NvidiaDriver = values[2].Trim();
                    var full = Run(smi, "", 5000);
                    var cuda = Regex.Match(full, @"CUDA(?: UMD)? Version:\s*([0-9.]+)", RegexOptions.IgnoreCase);
                    result.CudaCompatibility = cuda.Success ? cuda.Groups[1].Value : "未知";
                }
            }
            catch (Exception ex) { result.Warnings.Add("NVIDIA 检测失败: " + ex.Message); }
        }

        private static void ReadComputeEcosystems(EnvironmentSnapshot result)
        {
            var hasVulkan = File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll"));

            // AMD 计算生态检测（WDDM 驱动 / Vulkan / ROCm HIP）
            if (!result.HasAmdGpu)
            {
                result.AmdComputeStatus = "不适用";
                result.AmdComputeDetail = "未检测到 AMD GPU（不适用）";
            }
            else
            {
                var amdAdapter = FindAdapterText(result, "AMD", "Radeon", "ATI ") ?? result.DisplayAdapterName;
                var hasHip = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HIP_PATH"))
                    || File.Exists(Path.Combine(Environment.SystemDirectory, "amdhip64_6.dll"))
                    || File.Exists(Path.Combine(Environment.SystemDirectory, "amdhip64.dll"))
                    || FindExecutable("amdhip64.dll") != null;
                result.AmdComputeStatus = (hasVulkan || hasHip) ? "正常" : "按需";
                result.AmdComputeDetail = amdAdapter + "；" + (hasHip ? "已检测到 HIP/ROCm" : "未安装 HIP/ROCm（可选）") + "；" + (hasVulkan ? "已检测到 vulkan-1.dll（支持 Vulkan 后端）" : "未检测到 vulkan-1.dll");
            }

            // Intel 计算生态检测（WDDM 驱动 / oneAPI Level Zero / OpenCL / Vulkan）
            if (!result.HasIntelGpu)
            {
                result.IntelComputeStatus = "不适用";
                result.IntelComputeDetail = "未检测到 Intel GPU（不适用）";
            }
            else
            {
                var intelAdapter = FindAdapterText(result, "Intel") ?? result.DisplayAdapterName;
                var isArc = intelAdapter.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;
                var hasZe = File.Exists(Path.Combine(Environment.SystemDirectory, "ze_loader.dll")) || FindExecutable("ze_loader.dll") != null;
                var hasOpenCl = File.Exists(Path.Combine(Environment.SystemDirectory, "OpenCL.dll"));
                result.IntelComputeStatus = (hasVulkan || hasZe || hasOpenCl) ? "正常" : (isArc ? "缺失" : "按需");
                result.IntelComputeDetail = intelAdapter + "；" + (hasZe ? "已检测到 oneAPI Level Zero" : "未安装 Level Zero") + "；" + (hasVulkan ? "已检测到 vulkan-1.dll" : "未检测到 Vulkan") + (hasOpenCl ? "；已检测到 OpenCL" : "");
            }
        }

        private static string FindAdapterText(EnvironmentSnapshot result, params string[] keywords)
        {
            foreach (var adapter in result.DisplayAdapters)
            {
                foreach (var kw in keywords)
                {
                    if (adapter.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return adapter;
                }
            }
            return null;
        }

        private static void ReadDisk(EnvironmentSnapshot result)
        {
            try
            {
                var root = Path.GetPathRoot(AppDomain.CurrentDomain.BaseDirectory);
                var drive = new DriveInfo(root);
                result.ProjectDrive = drive.Name;
                result.FreeDiskGiB = drive.AvailableFreeSpace / 1073741824.0;
            }
            catch (Exception ex) { result.Warnings.Add("磁盘读取失败: " + ex.Message); }
        }

        private static void ReadTools(EnvironmentSnapshot result)
        {
            foreach (var name in new[] { "powershell.exe", "git.exe", "python.exe", "py.exe", "nvidia-smi.exe" })
                result.Tools[name] = FindExecutable(name) ?? "未找到";
        }

        private static string FindExecutable(string name)
        {
            if (string.Equals(name, "git.exe", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var localGitCmd = Path.Combine(DeploymentPaths.Tools, "git", "cmd", "git.exe");
                    if (File.Exists(localGitCmd)) return localGitCmd;
                    var localGitBin = Path.Combine(DeploymentPaths.Tools, "git", "bin", "git.exe");
                    if (File.Exists(localGitBin)) return localGitBin;
                }
                catch { }
            }
            if (string.Equals(name, "python.exe", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var localPy = Path.Combine(DeploymentPaths.Tools, "python", "python.exe");
                    if (File.Exists(localPy)) return localPy;
                }
                catch { }
            }
            var system = Path.Combine(Environment.SystemDirectory, name);
            if (File.Exists(system)) return system;
            if (string.Equals(name, "python.exe", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var uvRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "uv", "python");
                    if (Directory.Exists(uvRoot))
                    {
                        var candidates = Directory.GetFiles(uvRoot, "python.exe", SearchOption.AllDirectories);
                        if (candidates.Length > 0) return candidates[0];
                    }
                }
                catch { }
            }
            try
            {
                var value = Run(Path.Combine(Environment.SystemDirectory, "where.exe"), name, 3000).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                return value.Length > 0 && File.Exists(value[0]) ? value[0] : null;
            }
            catch { return null; }
        }

        private static string Run(string file, string arguments, int timeout)
        {
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = file, Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                var output = process.StandardOutput.ReadToEnd(); var error = process.StandardError.ReadToEnd();
                if (!process.WaitForExit(timeout)) { process.Kill(); throw new TimeoutException(file + " 运行超时。"); }
                if (process.ExitCode != 0) throw new InvalidOperationException(error.Trim());
                return output;
            }
        }
    }
}

