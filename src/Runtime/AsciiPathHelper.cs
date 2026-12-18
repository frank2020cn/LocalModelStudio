using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LocalModelStudio.Runtime
{
    internal static class AsciiPathHelper
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathNameW(string lpszLongPath, StringBuilder lpszShortPath, uint cchBuffer);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        public static bool IsPureAscii(string value)
        {
            if (string.IsNullOrEmpty(value)) return true;
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] > 127) return false;
            }
            return true;
        }

        public static string ToAsciiSlug(string input, string fallback)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(input))
            {
                var prevDash = false;
                for (var i = 0; i < input.Length && sb.Length < 40; i++)
                {
                    var c = char.ToLowerInvariant(input[i]);
                    if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                    {
                        sb.Append(c);
                        prevDash = false;
                    }
                    else if (!prevDash && sb.Length > 0)
                    {
                        sb.Append('-');
                        prevDash = true;
                    }
                }
            }
            var slug = sb.ToString().Trim('-');
            return string.IsNullOrEmpty(slug) ? fallback : slug;
        }

        public static string ResolveReadableFile(string filePath, string category)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return filePath;
            var full = Path.GetFullPath(filePath.Trim());
            if (IsPureAscii(full)) return full;

            var shortPath = TryGetShortPath(full);
            if (!string.IsNullOrEmpty(shortPath) && IsPureAscii(shortPath) && File.Exists(shortPath))
                return shortPath;

            var ext = Path.GetExtension(full);
            if (!IsPureAscii(ext)) ext = ".bin";
            var linkName = ToAsciiSlug(Path.GetFileNameWithoutExtension(full), "file") + "-" + ShortHash(full) + ext;

            // 优先在原文件所在磁盘根目录建立零占用 NTFS 硬链接，绕过 llama.cpp Windows 命令行非 ASCII 编码问题
            var driveRoot = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(driveRoot) && IsPureAscii(driveRoot))
            {
                var linkDir = Path.Combine(driveRoot, ".lms_ascii", ToAsciiSlug(category, "files"));
                var linkPath = Path.Combine(linkDir, linkName);
                try
                {
                    Directory.CreateDirectory(linkDir);
                    if (File.Exists(linkPath))
                    {
                        var srcInfo = new FileInfo(full);
                        var lnkInfo = new FileInfo(linkPath);
                        if (lnkInfo.Length == srcInfo.Length && lnkInfo.LastWriteTimeUtc == srcInfo.LastWriteTimeUtc)
                            return linkPath;
                        File.Delete(linkPath);
                    }
                    if (CreateHardLinkW(linkPath, full, IntPtr.Zero) && File.Exists(linkPath))
                        return linkPath;
                }
                catch { }
            }

            // 对小文件（如 Chat Template）在系统不支持硬链接时回退为只读 ASCII 副本
            try
            {
                var info = new FileInfo(full);
                if (info.Exists && info.Length <= 32L * 1024L * 1024L)
                {
                    var cacheDir = Path.Combine(GetAsciiPublicBase(), ToAsciiSlug(category, "files"));
                    Directory.CreateDirectory(cacheDir);
                    var copyPath = Path.Combine(cacheDir, linkName);
                    File.Copy(full, copyPath, true);
                    return copyPath;
                }
            }
            catch { }

            return full;
        }

        public static string ResolveReadableDirectory(string directoryPath, string category)
        {
            if (string.IsNullOrWhiteSpace(directoryPath)) return directoryPath;
            var full = Path.GetFullPath(directoryPath.Trim());
            if (IsPureAscii(full)) return full;

            var shortPath = TryGetShortPath(full);
            if (!string.IsNullOrEmpty(shortPath) && IsPureAscii(shortPath) && Directory.Exists(shortPath))
                return shortPath;

            try
            {
                var target = Path.Combine(GetAsciiPublicBase(), ToAsciiSlug(category, "dir") + "-" + ShortHash(full));
                Directory.CreateDirectory(target);
                foreach (var srcFile in Directory.GetFiles(full))
                {
                    var fileName = Path.GetFileName(srcFile);
                    if (!IsPureAscii(fileName)) continue;
                    File.Copy(srcFile, Path.Combine(target, fileName), true);
                }
                return target;
            }
            catch
            {
                return full;
            }
        }

        public static string ResolveWritableLogPath(string preferredLogPath, string instanceId)
        {
            if (string.IsNullOrWhiteSpace(preferredLogPath)) return preferredLogPath;
            var full = Path.GetFullPath(preferredLogPath.Trim());
            if (IsPureAscii(full)) return full;

            var safeId = ToAsciiSlug(instanceId, "inst") + "-" + ShortHash(full);
            var fileName = Path.GetFileName(full);
            if (!IsPureAscii(fileName)) fileName = "server.log";
            var fallbackDir = Path.Combine(GetAsciiPublicBase(), "logs", safeId);
            Directory.CreateDirectory(fallbackDir);
            return Path.Combine(fallbackDir, fileName);
        }

        private static string GetAsciiPublicBase()
        {
            var pub = Environment.GetEnvironmentVariable("PUBLIC");
            if (!string.IsNullOrWhiteSpace(pub) && IsPureAscii(pub) && Directory.Exists(pub))
                return Path.Combine(pub, "LocalModelStudio");
            return @"C:\Users\Public\LocalModelStudio";
        }

        private static string TryGetShortPath(string path)
        {
            try
            {
                var len = GetShortPathNameW(path, null, 0);
                if (len == 0) return null;
                var sb = new StringBuilder((int)len + 2);
                if (GetShortPathNameW(path, sb, (uint)sb.Capacity) == 0) return null;
                return sb.ToString();
            }
            catch { return null; }
        }

        private static string ShortHash(string text)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes((text ?? "").ToLowerInvariant()));
                var sb = new StringBuilder(12);
                for (var i = 0; i < 6; i++) sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
