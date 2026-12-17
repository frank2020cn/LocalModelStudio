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
            ReadDisk(result);
            ReadTools(result);
            return result;
        }

        private static void ReadDisplayAdapter(EnvironmentSnapshot result)
        {
            try
            {
                using (var search = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                foreach (ManagementObject item in search.Get())
                {
                    var name = Convert.ToString(item["Name"]).Trim(); if (string.IsNullOrWhiteSpace(name)) continue;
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
            if (smi == null) { result.Warnings.Add("未找到 nvidia-smi，将按 CPU 推理评估。"); return; }
            try
            {
                var output = Run(smi, "--query-gpu=name,memory.total,driver_version --format=csv,noheader,nounits", 5000);
                var values = output.Trim().Split(',');
                if (values.Length >= 3)
                {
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

