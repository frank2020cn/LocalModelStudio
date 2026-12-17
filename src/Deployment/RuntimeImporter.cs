using System;
using System.IO;

namespace LocalModelStudio.Deployment
{
    internal sealed class RuntimeImporter
    {
        public string ImportDirectory(string sourceDirectory, string runtimeId)
        {
            ValidateId(runtimeId);
            var source = Path.GetFullPath(sourceDirectory);
            var server = Path.Combine(source, "llama-server.exe");
            if (!File.Exists(server)) throw new FileNotFoundException("运行时目录中找不到 llama-server.exe。", server);
            Directory.CreateDirectory(DeploymentPaths.Runtimes);
            var target = Path.Combine(DeploymentPaths.Runtimes, runtimeId);
            if (Directory.Exists(target))
            {
                if (!File.Exists(Path.Combine(target, "llama-server.exe"))) throw new InvalidDataException("目标运行时目录不完整：" + target);
                return target;
            }
            var staging = target + ".staging-" + Guid.NewGuid().ToString("N");
            try
            {
                CopyDirectory(source, staging);
                if (!File.Exists(Path.Combine(staging, "llama-server.exe"))) throw new InvalidDataException("导入后未找到 llama-server.exe。");
                Directory.Move(staging, target);
            }
            catch
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
                throw;
            }
            return target;
        }

        private static void CopyDirectory(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), false);
            foreach (var directory in Directory.GetDirectories(source))
            {
                var info = new DirectoryInfo(directory);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("运行时不得包含目录链接：" + directory);
                CopyDirectory(directory, Path.Combine(target, info.Name));
            }
        }

        internal static void ValidateId(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.Contains(".."))
                throw new ArgumentException("实例/运行时 ID 无效。");
        }
    }
}
