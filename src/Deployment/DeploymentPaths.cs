using System;
using System.IO;
using System.Reflection;

namespace LocalModelStudio.Deployment
{
    internal static class DeploymentPaths
    {
        private static readonly string _projectRoot = ResolveProjectRoot();

        public static string ProjectRoot { get { return _projectRoot; } }
        public static string Runtimes { get { return Path.Combine(ProjectRoot, "runtimes"); } }
        public static string Tools { get { return Path.Combine(ProjectRoot, "tools"); } }
        public static string Models { get { return Path.Combine(ProjectRoot, "models"); } }
        public static string Managed { get { return Path.Combine(ProjectRoot, "managed"); } }
        public static string WebUiZh { get { return Path.Combine(ProjectRoot, "assets", "webui-zh"); } }
        public static string InstancesState { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalModelStudio", "instances"); } }
        public static string AppDataCache { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalModelStudio"); } }

        public static string EnsureWebUiZhDirectory()
        {
            var localDir = WebUiZh;
            var localIndex = Path.Combine(localDir, "index.html");
            if (File.Exists(localIndex)) return localDir;

            var extractedDir = Path.Combine(AppDataCache, "assets", "webui-zh");
            var extractedIndex = Path.Combine(extractedDir, "index.html");
            if (EnsureEmbeddedResourceFile("LocalModelStudio.assets.webui_zh.index.html", extractedIndex))
                return extractedDir;

            return localDir;
        }

        public static string EnsureControlledTemplatePath(string fileName)
        {
            var localPath = Path.Combine(ProjectRoot, "templates", fileName);
            if (File.Exists(localPath)) return localPath;

            if (string.Equals(fileName, "peg-claude-compatible.jinja", StringComparison.OrdinalIgnoreCase))
            {
                var extractedPath = Path.Combine(AppDataCache, "templates", "peg-claude-compatible.jinja");
                if (EnsureEmbeddedResourceFile("LocalModelStudio.templates.peg_claude_compatible.jinja", extractedPath))
                    return extractedPath;
            }

            return localPath;
        }

        private static bool EnsureEmbeddedResourceFile(string resourceName, string targetPath)
        {
            try
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return File.Exists(targetPath);
                    var dir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    if (File.Exists(targetPath) && new FileInfo(targetPath).Length == stream.Length)
                        return true;
                    using (var output = File.Create(targetPath))
                    {
                        stream.CopyTo(output);
                    }
                    return File.Exists(targetPath);
                }
            }
            catch
            {
                return File.Exists(targetPath);
            }
        }

        private static string ResolveProjectRoot()
        {
            var assemblyLocation = typeof(DeploymentPaths).Assembly.Location;
            var rootPath = !string.IsNullOrEmpty(assemblyLocation) ? Path.GetDirectoryName(assemblyLocation) : AppDomain.CurrentDomain.BaseDirectory;
            var baseDirectory = new DirectoryInfo(Path.GetFullPath(rootPath));
            if ((string.Equals(baseDirectory.Name, "artifacts", StringComparison.OrdinalIgnoreCase) || string.Equals(baseDirectory.Name, "bin", StringComparison.OrdinalIgnoreCase)) && baseDirectory.Parent != null) return baseDirectory.Parent.FullName;
            return baseDirectory.FullName;
        }
    }
}
