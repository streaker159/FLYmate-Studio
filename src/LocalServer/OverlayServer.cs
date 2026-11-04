using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FlightStudio.Core.FlightPhases;
using FlightStudio.Core.Overlays;
using FlightStudio.Core.Simulator;
using FlightStudio.Core.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace FlightStudio.LocalServer;

/// <summary>
/// Loopback-only HTTP + WebSocket server that serves transparent browser-source
/// overlays and pushes telemetry to connected clients (spec §7).
/// Rendering is fully decoupled from simulator communication: a slow browser
/// client can never block telemetry collection — sends are fire-and-forget per
/// client with per-client send serialisation.
/// </summary>
public sealed class OverlayServer : IAsyncDisposable
{
    public const int DefaultPort = 8787;

    private readonly OverlayConfigStore _configStore;
    private WebApplication? _app;
    private readonly List<ClientConnection> _clients = [];
    private readonly object _clientsLock = new();
    private string _latestJson = "{}";

    public OverlayServer(OverlayConfigStore configStore)
    {
        _configStore = configStore;
    }

    public int Port { get; private set; } = DefaultPort;

    public bool IsRunning => _app is not null;

    public string FullOverlayUrl => $"http://127.0.0.1:{Port}/overlay";

    public string OverlayUrl(string overlayId) => $"http://127.0.0.1:{Port}/overlay/{overlayId}";

    public string DiagnosticsUrl => $"http://127.0.0.1:{Port}/diagnostics";

    public int ConnectedClientCount
    {
        get { lock (_clientsLock) { return _clients.Count; } }
    }

    public event EventHandler? StateChanged;

    // ----- Soundboard trigger API (wired by the desktop app) -----

    /// <summary>Plays a pad by id; returns false when unknown. Loopback-only access.</summary>
    public Func<string, bool>? PlaySoundPad { get; set; }

    /// <summary>Stops all soundboard playback.</summary>
    public Action? StopAllSounds { get; set; }

    /// <summary>Lists pads for integrations (id, name, hotkey).</summary>
    public Func<IEnumerable<object>>? ListSoundPads { get; set; }

    public async Task StartAsync(int port = DefaultPort, CancellationToken cancellationToken = default)
    {
        if (_app is not null)
        {
            return;
        }

        Port = port;

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();

        // Security: bind to loopback only (spec §7).
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");

        var app = builder.Build();

        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });

        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (Directory.Exists(webRoot))
        {
            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(webRoot),
            });
        }

        // Creator media (logos/images) served to overlay clients.
        Directory.CreateDirectory(Core.AppPaths.MediaDirectory);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Core.AppPaths.MediaDirectory),
            RequestPath = "/media",
        });

        app.MapGet("/overlay", () => Results.File(
            Path.Combine(webRoot, "overlay.html"), "text/html"));

        app.MapGet("/overlay/{id}", (string id) => Results.File(
            Path.Combine(webRoot, "overlay.html"), "text/html"));

        app.MapGet("/api/overlays", () => Results.Json(
            _configStore.Overlays.Select(OverlayClientDto.From), TelemetryJson.Options));

        app.MapGet("/api/overlays/{id}", (string id) =>
        {
            var config = id == "default"
                ? _configStore.Overlays.FirstOrDefault()
                : _configStore.Find(id);
            return config is null
                ? Results.NotFound()
                : Results.Json(OverlayClientDto.From(config), TelemetryJson.Options);
        });

        app.MapGet("/diagnostics", () => Results.Json(new
        {
            status = "running",
            port = Port,
            connectedClients = ConnectedClientCount,
            overlayUrl = FullOverlayUrl,
            overlays = _configStore.Overlays.Select(o => new { o.Id, o.Name, url = OverlayUrl(o.Id) }),
            utcTime = DateTimeOffset.UtcNow,
        }));

        app.Map("/ws/telemetry", HandleWebSocketAsync);

        // Soundboard trigger API for Stream Deck (Companion / web-request plugins)
        // and other local integrations. Loopback-only (server binds 127.0.0.1).
        app.MapGet("/api/soundboard", () => Results.Json(
            ListSoundPads?.Invoke() ?? [], TelemetryJson.Options));

        app.MapMethods("/api/soundboard/play/{id}", ["GET", "POST"], (string id) =>
            PlaySoundPad?.Invoke(id) == true
                ? Results.Json(new { ok = true, id })
                : Results.NotFound(new { ok = false, id }));

        app.MapMethods("/api/soundboard/stop", ["GET", "POST"], () =>
        {
            StopAllSounds?.Invoke();
            return Results.Json(new { ok = true });
        });

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        _app = app;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task StopAsync()
    {
        var app = _app;
        if (app is null)
        {
            return;
        }

        _app = null;

        lock (_clientsLock)
        {
            _clients.Clear();
        }

        await app.StopAsync().ConfigureAwait(false);
        await app.DisposeAsync().ConfigureAwait(false);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    /// <summary>
    /// Publish a telemetry snapshot (plus the detected flight phase) to all clients.
    /// Never blocks the caller on slow clients.
    /// </summary>
    public void Publish(TelemetrySnapshot snapshot, FlightPhase phase, string sourceName)
    {
        var payload = TelemetryPayload.From(snapshot, phase, sourceName);
        _latestJson = JsonSerializer.Serialize(payload, TelemetryJson.Options);

        ClientConnection[] clients;
        lock (_clientsLock)
        {
            clients = [.. _clients];
        }

        foreach (var client in clients)
        {
            client.TrySend(_latestJson);
        }
    }

    /// <summary>
    /// Push updated overlay configurations to all connected clients so edits
    /// in Overlay Studio apply live without reloading browser sources.
    /// </summary>
    public void NotifyConfigsChanged()
    {
        ClientConnection[] clients;
        lock (_clientsLock)
        {
            clients = [.. _clients];
        }

        foreach (var overlay in _configStore.Overlays)
        {
            var message = JsonSerializer.Serialize(
                new { type = "config", overlay = OverlayClientDto.From(overlay) },
                TelemetryJson.Options);

            foreach (var client in clients)
            {
                client.TrySend(message);
            }
        }
    }

    private async Task HandleWebSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        var client = new ClientConnection(socket);

        lock (_clientsLock)
        {
            _clients.Add(client);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);

        try
        {
            // Send the latest state immediately so new overlays render at once.
            client.TrySend(_latestJson);

            // Keep the connection open; we only push, but must drain client frames.
            var buffer = new byte[1024];
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, context.RequestAborted).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        }
        catch (Exception)
        {
            // Client disconnected abruptly — normal for browser sources.
        }
        finally
        {
            lock (_clientsLock)
            {
                _clients.Remove(client);
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class ClientConnection(WebSocket socket)
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public void TrySend(string json)
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }

            _ = SendAsync(json);
        }

        private async Task SendAsync(string json)
        {
            if (!await _sendLock.WaitAsync(0).ConfigureAwait(false))
            {
                // A send is already in flight; drop this frame for the slow client
                // rather than queueing unboundedly.
                return;
            }

            try
            {
                var bytes = Encoding.UTF8.GetBytes(json);
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Socket failed; the receive loop will clean up.
            }
            finally
            {
                _sendLock.Release();
            }
        }
    }
}
