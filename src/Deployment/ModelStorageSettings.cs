using System;
using System.IO;
using System.Text;

namespace LocalModelStudio.Deployment
{
    internal static class ModelStorageSettings
    {
        private static readonly string SettingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalModelStudio");
        private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "model-library.txt");

        public static bool IsExplicitlyConfigured()
        {
            return File.Exists(SettingsPath);
        }

        public static string LoadRawWithoutFallback()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var value = File.ReadAllText(SettingsPath, Encoding.UTF8).Trim();
                    return string.IsNullOrWhiteSpace(value) ? "" : Path.GetFullPath(value);
                }
            }
            catch { }
            return "";
        }

        public static string Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var value = File.ReadAllText(SettingsPath, Encoding.UTF8).Trim();
                    if (string.IsNullOrWhiteSpace(value)) return "";
                    return Path.GetFullPath(value);
                }
            }
            catch { }
            return DeploymentPaths.Models;
        }

        public static void Save(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                Clear();
                return;
            }
            var fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(SettingsDirectory);
            File.WriteAllText(SettingsPath, fullPath, new UTF8Encoding(false));
        }

        public static void Clear()
        {
            Directory.CreateDirectory(SettingsDirectory);
            File.WriteAllText(SettingsPath, "", new UTF8Encoding(false));
        }
    }
}
