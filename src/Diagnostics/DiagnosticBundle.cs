using LocalModelStudio.Domain;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
namespace LocalModelStudio.Diagnostics
{
    internal static class DiagnosticBundle
    {
        public static void Create(DeploymentProfile profile, EnvironmentSnapshot environment, string zipPath, string reportsRoot)
        {
            var parent = Path.GetDirectoryName(zipPath); if (!Directory.Exists(parent)) Directory.CreateDirectory(parent); if (File.Exists(zipPath)) throw new IOException("诊断包已存在，不会覆盖：" + zipPath);
            using (var file = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                AddText(zip, "manifest.txt", "LocalModel Studio diagnostics\r\nCreated: " + DateTime.Now.ToString("O") + "\r\nModel binaries are intentionally excluded.\r\n");
                AddText(zip, "instance.json", new JavaScriptSerializer().Serialize(profile)); AddText(zip, "environment.json", new JavaScriptSerializer().Serialize(environment));
                var logs = Path.Combine(profile.InstanceDirectory, "logs"); if (Directory.Exists(logs)) foreach (var p in Directory.GetFiles(logs, "server-*.log").OrderByDescending(File.GetLastWriteTime).Take(3)) AddFileShared(zip, p, "logs/" + Path.GetFileName(p));
                if (Directory.Exists(reportsRoot)) foreach (var p in Directory.GetFiles(reportsRoot, "*.json", SearchOption.AllDirectories).Concat(Directory.GetFiles(reportsRoot, "*.md", SearchOption.AllDirectories)).OrderByDescending(File.GetLastWriteTime).Take(12)) AddFileShared(zip, p, "reports/" + Path.GetFileName(Path.GetDirectoryName(p)) + "-" + Path.GetFileName(p));
            }
        }
        private static void AddText(ZipArchive z, string name, string value) { var e = z.CreateEntry(name, CompressionLevel.Optimal); using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(value); }
        private static void AddFileShared(ZipArchive z, string path, string name) { var e = z.CreateEntry(name, CompressionLevel.Optimal); using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var output = e.Open()) input.CopyTo(output); }
    }
}
