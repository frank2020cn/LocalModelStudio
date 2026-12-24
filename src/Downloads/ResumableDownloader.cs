using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace LocalModelStudio.Downloads
{
    internal sealed class DownloadRequest
    {
        public Uri Source { get; set; }
        public string Destination { get; set; }
        public string Sha256 { get; set; }
        public bool AllowUncheckedHash { get; set; }
        public int Segments { get; set; }
        public DownloadRequest() { Segments = 4; }
    }

    internal sealed class DownloadProgress
    {
        public long DownloadedBytes { get; set; }
        public long TotalBytes { get; set; }
        public double BytesPerSecond { get; set; }
        public int Percentage { get { return TotalBytes <= 0 ? 0 : (int)Math.Min(100, DownloadedBytes * 100L / TotalBytes); } }
    }

    internal sealed class ResumableDownloader : IDisposable
    {
        private readonly HttpClient _http;

        static ResumableDownloader()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)3072 | (SecurityProtocolType)12288; } catch { }
            if (ServicePointManager.DefaultConnectionLimit < 16) ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;
        }

        public ResumableDownloader()
        {
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(LocalModelStudio.App.AppInfo.UserAgent);
        }

        public async Task DownloadAsync(DownloadRequest request, IProgress<DownloadProgress> progress, CancellationToken cancellationToken)
        {
            Validate(request);
            var directory = Path.GetDirectoryName(Path.GetFullPath(request.Destination));
            Directory.CreateDirectory(directory);
            var hasSha = !string.IsNullOrWhiteSpace(request.Sha256);
            if (hasSha && File.Exists(request.Destination))
            {
                try
                {
                    await HashVerifier.VerifyAsync(request.Destination, request.Sha256, cancellationToken);
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    try { File.Delete(request.Destination); } catch { }
                }
            }

            var probe = await ProbeSourceAsync(request.Source, cancellationToken);
            var total = probe.Key;
            var ranges = probe.Value;
            if (total <= 0) throw new InvalidDataException("下载源未提供有效 Content-Length。");

            if (!hasSha && File.Exists(request.Destination))
            {
                try
                {
                    if (new FileInfo(request.Destination).Length == total) return;
                }
                catch { }
                try { File.Delete(request.Destination); } catch { }
            }

            var segments = ranges ? Math.Max(1, Math.Min(16, request.Segments)) : 1;
            var needSingleStreamFallback = false;
            try
            {
                await DownloadSegmentsAsync(request, total, segments, ranges, progress, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                if (segments <= 1) throw;
                DeletePartialFiles(request.Destination);
                needSingleStreamFallback = true;
            }
            if (needSingleStreamFallback)
            {
                await DownloadSegmentsAsync(request, total, 1, false, progress, cancellationToken);
            }
        }

        public async Task DownloadSignedInstallerAsync(
            Uri source,
            string destination,
            int segments,
            string expectedPublisherKeyword,
            IProgress<DownloadProgress> progress,
            CancellationToken cancellationToken)
        {
            var request = new DownloadRequest
            {
                Source = source,
                Destination = destination,
                AllowUncheckedHash = true,
                Segments = segments
            };
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await DownloadAsync(request, progress, cancellationToken).ConfigureAwait(false);
                try
                {
                    HashVerifier.VerifyAuthenticodePublisher(destination, expectedPublisherKeyword);
                    return;
                }
                catch
                {
                    try { if (File.Exists(destination)) File.Delete(destination); } catch { }
                    DeletePartialFiles(destination);
                    if (attempt == 1) throw;
                }
            }
        }

        private async Task<KeyValuePair<long, bool>> ProbeSourceAsync(Uri source, CancellationToken cancellationToken)
        {
            try
            {
                using (var head = new HttpRequestMessage(HttpMethod.Head, source))
                using (var response = await _http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    if (response.IsSuccessStatusCode && response.Content.Headers.ContentLength.HasValue && response.Content.Headers.ContentLength.Value > 0)
                    {
                        var accepts = response.Headers.AcceptRanges.Any(x => string.Equals(x, "bytes", StringComparison.OrdinalIgnoreCase));
                        return new KeyValuePair<long, bool>(response.Content.Headers.ContentLength.Value, accepts);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            using (var get = new HttpRequestMessage(HttpMethod.Get, source))
            {
                get.Headers.Range = new RangeHeaderValue(0, 0);
                using (var response = await _http.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange != null && response.Content.Headers.ContentRange.Length.HasValue)
                    {
                        return new KeyValuePair<long, bool>(response.Content.Headers.ContentRange.Length.Value, true);
                    }
                    var len = response.Content.Headers.ContentLength ?? -1;
                    return new KeyValuePair<long, bool>(len, false);
                }
            }
        }

        private async Task DownloadSegmentsAsync(DownloadRequest request, long total, int segments, bool ranges, IProgress<DownloadProgress> progress, CancellationToken cancellationToken)
        {
            var partPaths = new List<string>();
            var completed = new long[segments];
            long initialBytes = 0;
            for (var index = 0; index < segments; index++)
            {
                var part = request.Destination + ".part." + index.ToString("000");
                partPaths.Add(part);
                if (ranges && File.Exists(part))
                {
                    var expectedLen = (total * (index + 1) / segments - 1) - (total * index / segments) + 1;
                    var existingLen = new FileInfo(part).Length;
                    if (existingLen > expectedLen) { try { File.Delete(part); } catch { } }
                    else initialBytes += Math.Max(0, existingLen);
                }
            }
            var started = DateTime.UtcNow;
            var tasks = new List<Task>();
            for (var index = 0; index < segments; index++)
            {
                var part = partPaths[index];
                var start = total * index / segments;
                var end = total * (index + 1) / segments - 1;
                var captured = index;
                tasks.Add(DownloadPartWithRetryAsync(request.Source, part, start, end, ranges, delegate(long value)
                {
                    Interlocked.Exchange(ref completed[captured], value);
                    if (progress != null)
                    {
                        var current = completed.Sum();
                        var delta = Math.Max(0, current - initialBytes);
                        var seconds = Math.Max(0.001, (DateTime.UtcNow - started).TotalSeconds);
                        progress.Report(new DownloadProgress { DownloadedBytes = current, TotalBytes = total, BytesPerSecond = delta / seconds });
                    }
                }, cancellationToken));
            }
            await Task.WhenAll(tasks);

            var assembled = request.Destination + ".assembling";
            using (var output = new FileStream(assembled, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, true))
            {
                foreach (var part in partPaths)
                using (var input = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true))
                    await input.CopyToAsync(output, 1024 * 1024, cancellationToken);
            }
            if (new FileInfo(assembled).Length != total)
                throw new EndOfStreamException("合并后文件长度与预期不一致。");
            if (!string.IsNullOrWhiteSpace(request.Sha256))
                await HashVerifier.VerifyAsync(assembled, request.Sha256, cancellationToken);
            if (File.Exists(request.Destination)) File.Delete(request.Destination);
            File.Move(assembled, request.Destination);
            foreach (var part in partPaths) File.Delete(part);
        }

        private async Task DownloadPartWithRetryAsync(Uri source, string path, long start, long end, bool ranges, Action<long> update, CancellationToken token)
        {
            Exception last = null;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try { await DownloadPartAsync(source, path, start, end, ranges, update, token); return; }
                catch (OperationCanceledException) { throw; }
                catch (InvalidDataException) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                }
                if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), token);
            }
            throw new IOException("分片下载在 4 次尝试后仍失败。", last);
        }

        private async Task DownloadPartAsync(Uri source, string path, long start, long end, bool ranges, Action<long> update, CancellationToken token)
        {
            var expected = end - start + 1;
            var existing = File.Exists(path) ? new FileInfo(path).Length : 0;
            if ((!ranges && existing > 0) || existing > expected)
            {
                try { File.Delete(path); } catch { }
                existing = 0;
            }
            update(existing);
            if (existing == expected) return;
            using (var message = new HttpRequestMessage(HttpMethod.Get, source))
            {
                if (ranges) message.Headers.Range = new RangeHeaderValue(start + existing, end);
                using (var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token))
                {
                    if (ranges && response.StatusCode != HttpStatusCode.PartialContent)
                        throw new InvalidDataException("服务器声明支持 Range，但未返回 206 Partial Content。");
                    response.EnsureSuccessStatusCode();
                    using (var input = await response.Content.ReadAsStreamAsync())
                    using (var output = new FileStream(path, existing == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read, 1024 * 1024, true))
                    {
                        var buffer = new byte[1024 * 1024];
                        int read; var current = existing;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                        {
                            current += read;
                            if (current > expected)
                            {
                                output.Close();
                                try { File.Delete(path); } catch { }
                                throw new InvalidDataException("分片下载超出预期长度。");
                            }
                            await output.WriteAsync(buffer, 0, read, token);
                            update(current);
                        }
                    }
                }
            }
            if (new FileInfo(path).Length != expected) throw new EndOfStreamException("分片下载不完整：" + path);
        }

        private static void Validate(DownloadRequest request)
        {
            if (request == null || request.Source == null) throw new ArgumentNullException("request");
            if (request.Source.Scheme != Uri.UriSchemeHttp && request.Source.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("仅支持 HTTP/HTTPS 下载源。");
            if (string.IsNullOrWhiteSpace(request.Destination)) throw new ArgumentException("下载目标不能为空。");
            if (!request.AllowUncheckedHash && (string.IsNullOrWhiteSpace(request.Sha256) || request.Sha256.Length != 64)) throw new ArgumentException("必须提供 64 位 SHA-256。");
        }

        public static void DeletePartialFiles(string destination)
        {
            if (string.IsNullOrWhiteSpace(destination)) return;
            try
            {
                var full = Path.GetFullPath(destination);
                var dir = Path.GetDirectoryName(full);
                var name = Path.GetFileName(full);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                var assembling = full + ".assembling";
                if (File.Exists(assembling)) File.Delete(assembling);
                foreach (var file in Directory.GetFiles(dir, name + ".part.*"))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        public void Dispose() { _http.Dispose(); }
    }
}
