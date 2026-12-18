using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LocalModelStudio.Downloads
{
    internal static class HashVerifier
    {
        public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true))
            using (var hash = SHA256.Create())
            {
                var buffer = new byte[1024 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                    hash.TransformBlock(buffer, 0, read, buffer, 0);
                hash.TransformFinalBlock(new byte[0], 0, 0);
                var text = new StringBuilder(64);
                foreach (var value in hash.Hash) text.Append(value.ToString("x2"));
                return text.ToString();
            }
        }

        public static async Task VerifyAsync(string path, string expected, CancellationToken cancellationToken)
        {
            var actual = await ComputeSha256Async(path, cancellationToken);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 校验失败。期望 " + expected + "，实际 " + actual + "。");
        }
    }
}
