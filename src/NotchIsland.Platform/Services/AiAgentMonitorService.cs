using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using NotchIsland.Core.Models;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Lightweight localhost webhook listener (`http://127.0.0.1:<port>/agent`) allowing local AI coding
/// agents (Antigravity, Claude Code, Codex, Cursor, scripts) to push live status pills & finish notices.
/// </summary>
public sealed class AiAgentMonitorService : IDisposable
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public AiAgentActivity? CurrentActivity { get; private set; }
    public event Action<AiAgentActivity>? ActivityUpdated;

    public void Start(int port)
    {
        Stop();
        try
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => LoopAsync(_cts.Token));
        }
        catch
        {
            _listener = null;
        }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is { IsListening: true })
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                        var body = await sr.ReadToEndAsync();
                        using var doc = JsonDocument.Parse(body);
                        var root = doc.RootElement;
                        var activity = new AiAgentActivity
                        {
                            AgentName = root.TryGetProperty("agent", out var a) ? (a.GetString() ?? "AI Agent") : "AI Agent",
                            Status = root.TryGetProperty("status", out var s) ? (s.GetString() ?? "finished") : "finished",
                            Message = root.TryGetProperty("message", out var m) ? (m.GetString() ?? "Task complete") : "Task complete",
                            UpdatedAt = DateTimeOffset.Now
                        };
                        CurrentActivity = activity;
                        ActivityUpdated?.Invoke(activity);

                        ctx.Response.StatusCode = 200;
                        var ok = Encoding.UTF8.GetBytes("{\"ok\":true}");
                        await ctx.Response.OutputStream.WriteAsync(ok);
                        ctx.Response.Close();
                    }
                    catch
                    {
                        try { ctx.Response.StatusCode = 400; ctx.Response.Close(); } catch { }
                    }
                }, ct);
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    public void SimulateAgentNotice(string agentName, string message)
    {
        var act = new AiAgentActivity
        {
            AgentName = agentName,
            Status = "finished",
            Message = message,
            UpdatedAt = DateTimeOffset.Now
        };
        CurrentActivity = act;
        ActivityUpdated?.Invoke(act);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
