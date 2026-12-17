using System;
using System.Globalization;
using System.IO;
using System.Net;

internal static class RangeTestServer
{
    private static void Main(string[] args)
    {
        if (args.Length != 2) throw new ArgumentException("Usage: RangeTestServer <prefix> <file>");
        var data = File.ReadAllBytes(args[1]);
        using (var listener = new HttpListener())
        {
            listener.Prefixes.Add(args[0]); listener.Start();
            Console.WriteLine("READY " + data.Length);
            while (true)
            {
                var context = listener.GetContext();
                try
                {
                    var request = context.Request; var response = context.Response;
                    response.AddHeader("Accept-Ranges", "bytes"); response.ContentType = "application/octet-stream";
                    long start = 0; long end = data.Length - 1;
                    var range = request.Headers["Range"];
                    if (!string.IsNullOrEmpty(range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                    {
                        var pieces = range.Substring(6).Split('-');
                        start = long.Parse(pieces[0], CultureInfo.InvariantCulture);
                        if (pieces.Length > 1 && pieces[1].Length > 0) end = long.Parse(pieces[1], CultureInfo.InvariantCulture);
                        response.StatusCode = 206;
                        response.AddHeader("Content-Range", "bytes " + start + "-" + end + "/" + data.Length);
                    }
                    var length = end - start + 1; response.ContentLength64 = length;
                    Console.WriteLine(request.HttpMethod + " " + (range ?? "full"));
                    if (!string.Equals(request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                        response.OutputStream.Write(data, (int)start, (int)length);
                    response.Close();
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); try { context.Response.Abort(); } catch { } }
            }
        }
    }
}
