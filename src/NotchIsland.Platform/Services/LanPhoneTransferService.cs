using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using NotchIsland.Core.Models;
using QRCoder;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Self-contained local Wi-Fi HTTP server + QR code generator powering Shelf -> "Send to phone"
/// and the Phone tab (two-way file download & mobile upload over LAN, no cloud account needed).
/// </summary>
public sealed class LanPhoneTransferService : IDisposable
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly Func<IReadOnlyList<ShelfFileItem>> _shelfProvider;
    private readonly Action<string> _onFileReceived;
    private readonly Action<string> _onTextReceived;
    private readonly string _incomingDir;
    private readonly string _token;
    private bool _disposed;

    public string? ActiveUrl { get; private set; }
    public byte[]? QrPngBytes { get; private set; }
    public bool IsRunning => _listener is { IsListening: true };
    public string StatusText { get; private set; } = "Ready to pair over local Wi-Fi";

    public event Action? StateChanged;

    public LanPhoneTransferService(
        Func<IReadOnlyList<ShelfFileItem>> shelfProvider,
        Action<string> onFileReceived,
        Action<string> onTextReceived)
    {
        _shelfProvider = shelfProvider;
        _onFileReceived = onFileReceived;
        _onTextReceived = onTextReceived;
        _token = Guid.NewGuid().ToString("N")[..8];
        _incomingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads",
            "MacIsland");
        Directory.CreateDirectory(_incomingDir);
    }

    public bool Start()
    {
        if (IsRunning) return true;

        string ip = GetLocalLanIpAddress();
        int port = FindAvailablePort();

        try
        {
            _listener = new HttpListener();
            // Bind to localhost + LAN IP; if non-elevated blocks wildcard/LAN IP, gracefully fall back to localhost
            try
            {
                _listener.Prefixes.Add($"http://{ip}:{port}/");
                _listener.Start();
                ActiveUrl = $"http://{ip}:{port}/{_token}";
            }
            catch
            {
                _listener.Close();
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{port}/");
                _listener.Start();
                ActiveUrl = $"http://localhost:{port}/{_token}";
            }

            QrPngBytes = GenerateQrPng(ActiveUrl);
            StatusText = $"Listening on {ActiveUrl}";
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
            StateChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            StatusText = $"Transfer unavailable: {ex.Message}";
            StateChanged?.Invoke();
            return false;
        }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
        ActiveUrl = null;
        QrPngBytes = null;
        StatusText = "Stopped";
        StateChanged?.Invoke();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is { IsListening: true })
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleRequestAsync(ctx), ct);
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            if (!path.StartsWith($"/{_token}", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            var sub = path[(_token.Length + 1)..];
            if (ctx.Request.HttpMethod == "GET" && (sub == "" || sub == "/"))
            {
                var html = BuildMobilePageHtml();
                var bytes = Encoding.UTF8.GetBytes(html);
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && sub.StartsWith("/download/"))
            {
                var id = sub["/download/".Length..];
                var item = _shelfProvider().FirstOrDefault(f => f.Id == id);
                if (item is null || !File.Exists(item.FullPath))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }

                ctx.Response.ContentType = "application/octet-stream";
                ctx.Response.AddHeader("Content-Disposition", $"attachment; filename=\"{Uri.EscapeDataString(item.FileName)}\"");
                await using var fs = File.OpenRead(item.FullPath);
                ctx.Response.ContentLength64 = fs.Length;
                await fs.CopyToAsync(ctx.Response.OutputStream);
                ctx.Response.Close();
                return;
            }

            if (ctx.Request.HttpMethod == "POST" && sub == "/upload")
            {
                var fileName = ctx.Request.Headers["X-File-Name"];
                if (string.IsNullOrWhiteSpace(fileName))
                    fileName = $"phone_{DateTime.Now:yyyyMMdd_HHmmss}.bin";
                fileName = Path.GetFileName(Uri.UnescapeDataString(fileName));

                var dest = Path.Combine(_incomingDir, fileName);
                await using (var fs = File.Create(dest))
                {
                    await ctx.Request.InputStream.CopyToAsync(fs);
                }

                _onFileReceived(dest);
                StatusText = $"Received {fileName}";
                StateChanged?.Invoke();

                var ok = Encoding.UTF8.GetBytes("OK");
                ctx.Response.StatusCode = 200;
                await ctx.Response.OutputStream.WriteAsync(ok);
                ctx.Response.Close();
                return;
            }

            if (ctx.Request.HttpMethod == "POST" && sub == "/text")
            {
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var text = await sr.ReadToEndAsync();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _onTextReceived(text);
                    StatusText = "Received snippet from phone";
                    StateChanged?.Invoke();
                }
                ctx.Response.StatusCode = 200;
                ctx.Response.Close();
                return;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
        }
    }

    private string BuildMobilePageHtml()
    {
        var files = _shelfProvider();
        var sb = new StringBuilder();
        sb.Append("""
        <!doctype html><html><head><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Mac Island Transfer</title>
        <style>
        body{background:#0b0b0d;color:#f5f5f7;font-family:system-ui,sans-serif;padding:20px;max-width:520px;margin:auto}
        .card{background:#18181b;border:1px solid #2e2e32;border-radius:16px;padding:16px;margin-bottom:14px}
        a.file{display:flex;justify-content:space-between;color:#fff;text-decoration:none;padding:10px 12px;background:#222226;border-radius:10px;margin-top:8px}
        button{background:#f2f2f2;color:#111;border:none;border-radius:999px;padding:10px 18px;font-weight:600;cursor:pointer;margin-top:8px}
        textarea,input[type=file]{width:100%;color:#fff;background:#121214;border:1px solid #333;border-radius:10px;padding:10px;box-sizing:border-box}
        </style></head><body><h2>Mac Island Shelf</h2>
        <div class="card"><h3>Download from PC</h3>
        """);

        if (files.Count == 0)
        {
            sb.Append("<p style='color:#9a9aa0'>No files on the PC Shelf yet.</p>");
        }
        else
        {
            foreach (var f in files)
            {
                sb.Append($"<a class='file' href='/{_token}/download/{f.Id}'><span>{WebUtility.HtmlEncode(f.FileName)}</span><span>{f.FormattedSize}</span></a>");
            }
        }

        sb.Append($$"""
        </div>
        <div class="card"><h3>Send file to PC Shelf</h3>
        <input id="f" type="file"><button onclick="uploadFile()">Send file</button>
        <p id="st" style="color:#34d399"></p></div>
        <div class="card"><h3>Send text to PC Clipboard</h3>
        <textarea id="t" rows="3" placeholder="Paste link or note..."></textarea>
        <button onclick="sendText()">Send text</button></div>
        <script>
        async function uploadFile(){
          const inp=document.getElementById('f'); if(!inp.files.length) return;
          const file=inp.files[0];
          const res=await fetch('/{{_token}}/upload',{method:'POST',headers:{'X-File-Name':encodeURIComponent(file.name)},body:file});
          document.getElementById('st').innerText=res.ok?'Sent '+file.name:'Failed';
        }
        async function sendText(){
          const v=document.getElementById('t').value; if(!v) return;
          await fetch('/{{_token}}/text',{method:'POST',body:v});
          document.getElementById('t').value='';
          document.getElementById('st').innerText='Sent text to clipboard';
        }
        </script></body></html>
        """);
        return sb.ToString();
    }

    private static byte[] GenerateQrPng(string payload)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return png.GetGraphic(8, [245, 245, 247, 255], [14, 14, 17, 255]);
    }

    private static string GetLocalLanIpAddress()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return ua.Address.ToString();
                }
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private static int FindAvailablePort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return port;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
