using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LocalModelStudio.Runtime
{
    internal static class SharedLogReader
    {
        public static string ReadAllText(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true)) return reader.ReadToEnd();
        }

        public static string ReadTail(string path, int maximumLines)
        {
            var lines = new Queue<string>();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Enqueue(line); while (lines.Count > maximumLines) lines.Dequeue();
                }
            }
            return string.Join(Environment.NewLine, lines.ToArray());
        }
    }
}
