using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FlightStudio.Core.FlightPhases;
using FlightStudio.Core.Overlays;
using FlightStudio.LocalServer;
using FlightStudio.SimConnectAdapter;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class OverlayServerTests
{
    // Use a non-default port so tests never clash with a running Flight Studio.
    private const int TestPort = 18787;

    private static OverlayConfigStore NewStore() => new(
        Path.Combine(Path.GetTempPath(), $"flightstudio-servertest-{Guid.NewGuid():N}.json"));

    [Fact]
    public async Task ServesDiagnosticsConfigsAndPushesTelemetryOverWebSocket()
    {
        var store = NewStore();
        await using var server = new OverlayServer(store);
        await server.StartAsync(TestPort);

        try
        {
            Assert.True(server.IsRunning);

            using var http = new HttpClient();

            // 1. Diagnostics endpoint responds and lists overlays.
            var diag = await http.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{TestPort}/diagnostics");
            Assert.Equal("running", diag.GetProperty("status").GetString());
            Assert.Equal(1, diag.GetProperty("overlays").GetArrayLength());

            // 2. Overlay pages are served for default and per-id URLs.
            var html = await http.GetStringAsync($"http://127.0.0.1:{TestPort}/overlay");
            Assert.Contains("FLYmate Studio Overlay", html);

            var overlayId = store.Overlays[0].Id;
            var htmlById = await http.GetStringAsync($"http://127.0.0.1:{TestPort}/overlay/{overlayId}");
            Assert.Contains("FLYmate Studio Overlay", htmlById);

            // 3. Config API returns the overlay with resolved field definitions.
            var config = await http.GetFromJsonAsync<JsonElement>(
                $"http://127.0.0.1:{TestPort}/api/overlays/default");
            Assert.Equal(overlayId, config.GetProperty("id").GetString());
            var firstPanelFields = config.GetProperty("panels")[0].GetProperty("fields");
            Assert.True(firstPanelFields.GetArrayLength() > 0);
            Assert.Equal("Altitude", firstPanelFields[0].GetProperty("label").GetString());

            // Unknown id → 404.
            var notFound = await http.GetAsync($"http://127.0.0.1:{TestPort}/api/overlays/doesnotexist");
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

            // 4. WebSocket client receives published telemetry with envelope type.
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{TestPort}/ws/telemetry"), CancellationToken.None);

            // Drain the initial state frame sent on connect.
            await ReceiveTextAsync(ws);

            var snapshot = MockSimulatorClient.BuildSnapshot(300, DateTimeOffset.UtcNow); // cruise
            server.Publish(snapshot, FlightPhase.Cruise, "test");

            var json = await ReceiveTextAsync(ws);
            using var payload = JsonDocument.Parse(json);
            Assert.Equal("telemetry", payload.RootElement.GetProperty("type").GetString());
            Assert.Equal("Cruise", payload.RootElement.GetProperty("flightPhase").GetString());

            var alt = payload.RootElement.GetProperty("fields")
                .GetProperty("indicatedAltitudeFeet").GetProperty("value").GetDouble();
            Assert.Equal(30430, alt, 3);

            // 5. Config change broadcast reaches the client.
            server.NotifyConfigsChanged();
            var configMsg = await ReceiveTextAsync(ws);
            using var configDoc = JsonDocument.Parse(configMsg);
            Assert.Equal("config", configDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal(overlayId, configDoc.RootElement.GetProperty("overlay").GetProperty("id").GetString());
        }
        finally
        {
            await server.StopAsync();
            File.Delete(store.FilePath);
        }

        Assert.False(server.IsRunning);
    }

    private static async Task<string> ReceiveTextAsync(ClientWebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        var sb = new StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        while (true)
        {
            var result = await ws.ReceiveAsync(buffer, cts.Token);
            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (result.EndOfMessage)
            {
                return sb.ToString();
            }
        }
    }
}
