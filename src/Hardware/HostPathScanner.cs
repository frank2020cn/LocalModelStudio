using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalModelStudio.Hardware
{
    internal static class HostPathScanner
    {
        private const int FindExInfoBasic = 1;
        private const int FindExSearchNameMatch = 0;
        private const int FindFirstExLargeFetch = 2;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATAW
        {
            public FileAttributes dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileExW(
            string lpFileName,
            int fInfoLevelId,
            out WIN32_FIND_DATAW lpFindFileData,
            int fSearchOp,
            IntPtr lpSearchFilter,
            int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindClose(IntPtr hFindFile);

        private static readonly HashSet<string> SkipDirectoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "windows", "$recycle.bin", "system volume information", "programdata", "recovery", "perflogs",
            "$winreagent", "msocache", "config.msi", "winsxs", "windowsapps", "onedrivetemp",
            "windowsimagebackup", "program files", "program files (x86)", "steamlibrary", "steam", "epic games",
            ".git", ".vs", ".venv", "venv", "node_modules", "__pycache__", "site-packages",
            ".gradle", ".nuget", ".cargo", ".m2", "appdata", "temp", "tmp", "backups"
        };

        private static readonly HashSet<string> SystemDriveRootSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "windows", "$recycle.bin", "system volume information", "programdata", "recovery", "perflogs",
            "$winreagent", "msocache", "config.msi", "intel", "amd", "nvidia", "program files (x86)", "program files"
        };

        public static void DiscoverHostPaths(IEnumerable<string> extraHints, out List<string> runtimeDirs, out List<string> modelDirs)
        {
            var seenDirs = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            var rtBag = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            var modelBag = new ConcurrentDictionary<string, ModelDirStat>(StringComparer.OrdinalIgnoreCase);

            Action<string> recordRuntimeDir = delegate(string dir)
            {
                var norm = NormalizeDir(dir);
                if (!string.IsNullOrEmpty(norm) && File.Exists(Path.Combine(norm, "llama-server.exe")))
                    rtBag.TryAdd(norm, 0);
            };

            Action<string, long> recordModelDir = delegate(string dir, long totalSizeBytes)
            {
                var norm = NormalizeDir(dir);
                if (string.IsNullOrEmpty(norm)) return;
                modelBag.AddOrUpdate(
                    norm,
                    delegate { return new ModelDirStat { Directory = norm, Count = 1, TotalBytes = totalSizeBytes }; },
                    delegate(string key, ModelDirStat existing)
                    {
                        if (totalSizeBytes > existing.TotalBytes) existing.TotalBytes = totalSizeBytes;
                        return existing;
                    });
            };

            // 1. 优先即时检查已知路径（程序目录、managed 实例、AppData、模型库与提示目录）
            InspectPriorityPaths(extraHints, seenDirs, recordRuntimeDir, modelBag);

            // 2. 并行全盘高速扫描所有固定分区（含非系统分区无目录名限制）
            var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var driveTasks = new List<Task>();
            foreach (var root in SafeFixedDriveRoots(sysRoot))
            {
                var capturedRoot = root;
                var isSystemDrive = string.Equals(capturedRoot, sysRoot, StringComparison.OrdinalIgnoreCase);
                driveTasks.Add(Task.Run(delegate
                {
                    ScanFixedDrive(capturedRoot, isSystemDrive, seenDirs, recordRuntimeDir, modelBag);
                }));
            }
            try { Task.WaitAll(driveTasks.ToArray(), 5000); } catch { }

            runtimeDirs = new List<string>(rtBag.Keys);
            runtimeDirs.Sort(StringComparer.OrdinalIgnoreCase);

            var sortedModels = new List<ModelDirStat>(modelBag.Values);
            sortedModels.Sort(delegate(ModelDirStat a, ModelDirStat b)
            {
                var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
                if (cmp != 0) return cmp;
                return b.Count.CompareTo(a.Count);
            });
            modelDirs = new List<string>();
            foreach (var item in sortedModels) modelDirs.Add(item.Directory);
        }

        public static List<string> DiscoverRuntimeDirectories(IEnumerable<string> extraHints = null)
        {
            List<string> runtimes;
            List<string> models;
            DiscoverHostPaths(extraHints, out runtimes, out models);
            return runtimes;
        }

        public static List<string> DiscoverModelDirectories(IEnumerable<string> extraHints = null)
        {
            List<string> runtimes;
            List<string> models;
            DiscoverHostPaths(extraHints, out runtimes, out models);
            return models;
        }

        private static void InspectPriorityPaths(
            IEnumerable<string> extraHints,
            ConcurrentDictionary<string, byte> seenDirs,
            Action<string> recordRuntimeDir,
            ConcurrentDictionary<string, ModelDirStat> modelBag)
        {
            Action<string> checkDirShallow = delegate(string dir)
            {
                var norm = NormalizeDir(dir);
                if (string.IsNullOrEmpty(norm) || !Directory.Exists(norm)) return;
                ScanSingleDirectoryNative(norm, seenDirs, recordRuntimeDir, modelBag);
            };

            Action<string> checkContainer = delegate(string container)
            {
                if (string.IsNullOrWhiteSpace(container) || !Directory.Exists(container)) return;
                checkDirShallow(container);
                foreach (var sub in SafeGetSubdirs(container))
                {
                    checkDirShallow(sub);
                    checkDirShallow(Path.Combine(sub, "bin"));
                }
            };

            checkContainer(DeploymentPaths.Runtimes);
            checkContainer(Path.Combine(DeploymentPaths.ProjectRoot, "deployment"));
            checkContainer(Path.Combine(DeploymentPaths.ProjectRoot, "runtime"));
            checkDirShallow(DeploymentPaths.Models);
            CheckManagedInstances(DeploymentPaths.Managed, recordRuntimeDir);

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                checkContainer(Path.Combine(localAppData, "LocalModelStudio", "runtimes"));
                checkContainer(Path.Combine(localAppData, "Programs", "LocalModelStudio", "runtimes"));
                checkDirShallow(Path.Combine(localAppData, "LocalModelStudio", "models"));
                CheckManagedInstances(Path.Combine(localAppData, "LocalModelStudio", "managed"), recordRuntimeDir);
            }

            var savedLib = ModelStorageSettings.LoadRawWithoutFallback();
            if (!string.IsNullOrWhiteSpace(savedLib))
            {
                checkDirShallow(savedLib);
                var parent = Path.GetDirectoryName(savedLib);
                if (!string.IsNullOrEmpty(parent))
                {
                    checkContainer(Path.Combine(parent, "runtimes"));
                    checkContainer(Path.Combine(parent, "deployment"));
                }
            }

            if (extraHints != null)
            {
                foreach (var hint in extraHints)
                {
                    if (string.IsNullOrWhiteSpace(hint)) continue;
                    checkContainer(hint);
                    var parent = Path.GetDirectoryName(hint.Trim());
                    if (!string.IsNullOrEmpty(parent))
                    {
                        checkContainer(Path.Combine(parent, "runtimes"));
                        checkContainer(Path.Combine(parent, "deployment"));
                    }
                }
            }
        }

        private static void CheckManagedInstances(string managedRoot, Action<string> recordRuntimeDir)
        {
            if (string.IsNullOrWhiteSpace(managedRoot) || !Directory.Exists(managedRoot)) return;
            var serializer = new JavaScriptSerializer();
            foreach (var dir in SafeGetSubdirs(managedRoot))
            {
                try
                {
                    var cfg = Path.Combine(dir, "instance.json");
                    if (!File.Exists(cfg)) continue;
                    var profile = serializer.Deserialize<DeploymentProfile>(File.ReadAllText(cfg, Encoding.UTF8));
                    if (profile != null && !string.IsNullOrWhiteSpace(profile.RuntimeDirectory))
                        recordRuntimeDir(profile.RuntimeDirectory);
                }
                catch { }
            }
        }

        private static void ScanFixedDrive(
            string driveRoot,
            bool isSystemDrive,
            ConcurrentDictionary<string, byte> seenDirs,
            Action<string> recordRuntimeDir,
            ConcurrentDictionary<string, ModelDirStat> modelBag)
        {
            var watch = Stopwatch.StartNew();
            var timeBudgetMs = isSystemDrive ? 2200 : 4200;
            var maxDepth = isSystemDrive ? 3 : 6;

            if (!isSystemDrive)
            {
                BfsScanDirectory(driveRoot, maxDepth, timeBudgetMs, watch, seenDirs, recordRuntimeDir, modelBag, false);
                return;
            }

            // 系统盘：扫描用户常用目录（下载/桌面/文档）与根目录下的自定义工程目录（跳过系统文件夹）
            var sysProfileRoot = Path.Combine(driveRoot, "Users");
            if (Directory.Exists(sysProfileRoot))
            {
                foreach (var userDir in SafeGetSubdirs(sysProfileRoot))
                {
                    if (watch.ElapsedMilliseconds > timeBudgetMs) break;
                    foreach (var folder in new[] { "Downloads", "Desktop", "Documents", "models", "LocalModelStudio" })
                    {
                        var target = Path.Combine(userDir, folder);
                        if (Directory.Exists(target))
                            BfsScanDirectory(target, 4, timeBudgetMs, watch, seenDirs, recordRuntimeDir, modelBag, false);
                    }
                }
            }
            BfsScanDirectory(driveRoot, 3, timeBudgetMs, watch, seenDirs, recordRuntimeDir, modelBag, true);
        }

        private static void BfsScanDirectory(
            string startDir,
            int maxDepth,
            int timeBudgetMs,
            Stopwatch watch,
            ConcurrentDictionary<string, byte> seenDirs,
            Action<string> recordRuntimeDir,
            ConcurrentDictionary<string, ModelDirStat> modelBag,
            bool applySystemRootFilter)
        {
            var queue = new Queue<DirWorkItem>();
            var startNorm = NormalizeDir(startDir);
            if (string.IsNullOrEmpty(startNorm)) return;
            queue.Enqueue(new DirWorkItem { Path = startNorm, Depth = 0 });

            while (queue.Count > 0)
            {
                if (watch.ElapsedMilliseconds > timeBudgetMs) break;
                var current = queue.Dequeue();

                List<string> childDirs;
                ScanSingleDirectoryNative(current.Path, current.Depth < maxDepth, seenDirs, recordRuntimeDir, modelBag, out childDirs);
                if (current.Depth >= maxDepth || childDirs.Count == 0) continue;

                for (var i = 0; i < childDirs.Count; i++)
                {
                    var childPath = childDirs[i];
                    var name = Path.GetFileName(childPath) ?? "";
                    if (ShouldSkipFolder(name, current.Depth == 0 && applySystemRootFilter)) continue;
                    queue.Enqueue(new DirWorkItem { Path = childPath, Depth = current.Depth + 1 });
                }
            }
        }

        private static void ScanSingleDirectoryNative(
            string directory,
            ConcurrentDictionary<string, byte> seenDirs,
            Action<string> recordRuntimeDir,
            ConcurrentDictionary<string, ModelDirStat> modelBag)
        {
            List<string> unused;
            ScanSingleDirectoryNative(directory, false, seenDirs, recordRuntimeDir, modelBag, out unused);
        }

        private static void ScanSingleDirectoryNative(
            string directory,
            bool collectChildDirs,
            ConcurrentDictionary<string, byte> seenDirs,
            Action<string> recordRuntimeDir,
            ConcurrentDictionary<string, ModelDirStat> modelBag,
            out List<string> childDirs)
        {
            childDirs = collectChildDirs ? new List<string>() : EmptyDirList;
            var alreadyScanned = seenDirs != null && !seenDirs.TryAdd(directory, 0);
            if (alreadyScanned && !collectChildDirs) return;

            WIN32_FIND_DATAW findData;
            var pattern = Path.Combine(directory, "*");
            var handle = FindFirstFileExW(pattern, FindExInfoBasic, out findData, FindExSearchNameMatch, IntPtr.Zero, FindFirstExLargeFetch);
            if (handle == InvalidHandle) return;

            var modelCount = 0;
            long totalGgufBytes = 0;
            try
            {
                do
                {
                    var name = findData.cFileName;
                    if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;
                    var attrs = findData.dwFileAttributes;
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;

                    if ((attrs & FileAttributes.Directory) != 0)
                    {
                        if (!collectChildDirs) continue;
                        if ((attrs & FileAttributes.System) != 0) continue;
                        childDirs.Add(Path.Combine(directory, name));
                        continue;
                    }

                    if (alreadyScanned) continue;
                    if (string.Equals(name, "llama-server.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        recordRuntimeDir(directory);
                    }
                    else if (name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && name.IndexOf(".part.", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        var fileSize = ((long)findData.nFileSizeHigh << 32) | findData.nFileSizeLow;
                        if (fileSize > 1024L * 1024L)
                        {
                            modelCount++;
                            totalGgufBytes += fileSize;
                        }
                    }
                }
                while (FindNextFileW(handle, out findData));
            }
            finally
            {
                FindClose(handle);
            }
            if (!alreadyScanned && modelCount > 0)
            {
                modelBag.TryAdd(directory, new ModelDirStat { Directory = directory, Count = modelCount, TotalBytes = totalGgufBytes });
            }
        }

        private static bool ShouldSkipFolder(string name, bool isSystemRootLevel)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            if (name.StartsWith(".", StringComparison.Ordinal) || name.StartsWith("$", StringComparison.Ordinal)) return true;
            if (SkipDirectoryNames.Contains(name)) return true;
            if (isSystemRootLevel && SystemDriveRootSkip.Contains(name)) return true;
            return false;
        }

        private static List<string> SafeFixedDriveRoots(string sysRoot)
        {
            var roots = new List<string>();
            var normSys = NormalizeDir(sysRoot);
            try
            {
                var nonSystem = new List<string>();
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                        var root = NormalizeDir(d.RootDirectory.FullName);
                        if (string.Equals(root, normSys, StringComparison.OrdinalIgnoreCase)) continue;
                        nonSystem.Add(root);
                    }
                    catch { }
                }
                roots.AddRange(nonSystem);
                roots.Add(normSys);
            }
            catch
            {
                roots.Add(normSys);
            }
            return roots;
        }

        private static string[] SafeGetSubdirs(string path)
        {
            try { return Directory.GetDirectories(path); } catch { return new string[0]; }
        }

        private static string NormalizeDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "";
            try
            {
                var trimmed = dir.Trim();
                if (trimmed.Length == 2 && trimmed[1] == ':') trimmed += "\\";
                var full = Path.GetFullPath(trimmed);
                if (full.Length == 3 && full[1] == ':' && full[2] == '\\') return full;
                return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch { return ""; }
        }

        private static readonly List<string> EmptyDirList = new List<string>(0);

        private sealed class DirWorkItem
        {
            public string Path;
            public int Depth;
        }

        private sealed class ModelDirStat
        {
            public string Directory;
            public int Count;
            public long TotalBytes;
        }
    }
}
