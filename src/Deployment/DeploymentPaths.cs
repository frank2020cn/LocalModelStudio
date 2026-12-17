using System;
using System.IO;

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
