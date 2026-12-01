using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OddSnap.Services;

/// <summary>One-use loopback page submits the user-selected crop directly to Google in the default browser.
/// No public hosting, browser credentials, or persistent screenshot file are used.</summary>
internal static class GoogleLensBrowserHandoff
{
    internal static bool TryOpen(Bitmap image)
    {
        TcpListener? listener = null;
        try
        {
            using var png = new MemoryStream();
            image.Save(png, ImageFormat.Png);
            if (png.Length > 20 * 1024 * 1024) return false;
            var html = BuildPage(Convert.ToBase64String(png.ToArray()));
            var token = Guid.NewGuid().ToString("N");
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(4);
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Process.Start(new ProcessStartInfo($"http://127.0.0.1:{port}/{token}") { UseShellExecute = true });
            _ = ServeOnceAsync(listener, token, html);
            return true;
        }
        catch (Exception ex)
        {
            listener?.Stop();
            AppDiagnostics.LogWarning("capture.lens-handoff", ex.Message, ex);
            return false;
        }
    }

    internal static string BuildPage(string pngBase64) => """
        <!doctype html><html lang="en"><meta charset="utf-8">
        <meta name="referrer" content="no-referrer">
        <title>OddSnap — Google Lens</title>
        <p>Opening Google Lens… If it fails, open Google Lens and paste the copied image.</p>
        <form id="upload" method="POST" enctype="multipart/form-data" action="https://www.google.com/searchbyimage/upload">
        <input type="file" id="image" name="encoded_image" accept="image/png"><button type="submit">Search image</button>
        </form>
        <p><a href="https://lens.google.com/">Open Google Lens manually</a></p>
        <script>
        try {
            const bytes = Uint8Array.from(atob('
        """ + pngBase64 + """
        '), c => c.charCodeAt(0));
            const dt = new DataTransfer();
            dt.items.add(new File([bytes], 'screenshot.png', {type:'image/png'}));
            document.getElementById('image').files = dt.files;
            document.getElementById('upload').submit();
        } catch(e) { console.error(e); }
        </script></html>
        """;

    private static async Task ServeOnceAsync(TcpListener listener, string token, string html)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            while (!cts.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                string? request = await reader.ReadLineAsync(cts.Token);
                bool match = request == $"GET /{token} HTTP/1.1" || request == $"GET /{token} HTTP/1.0";
                // Drain headers before responding, but do not serve any other path.
                for (int i = 0; i < 100; i++)
                {
                    if (string.IsNullOrEmpty(await reader.ReadLineAsync(cts.Token))) break;
                }
                var body = Encoding.UTF8.GetBytes(match ? html : "Not found");
                var status = match ? "200 OK" : "404 Not Found";
                var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; form-action https://www.google.com https://lens.google.com; base-uri 'none'\r\n\r\n");
                await stream.WriteAsync(header, cts.Token);
                await stream.WriteAsync(body, cts.Token);
                if (match) return;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppDiagnostics.LogWarning("capture.lens-loopback", ex.Message, ex); }
        finally { listener.Stop(); }
    }
}
