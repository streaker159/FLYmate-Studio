using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FlightStudio.Core.FlightPhases;
using FlightStudio.LocalServer;
using FlightStudio.SimConnectAdapter;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class OverlayServerTests
{
    // Use a non-default port so tests never clash with a running Flight Studio.
    private const int TestPort = 18787;

    [Fact]
    public async Task ServesDiagnosticsAndPushesTelemetryOverWebSocket()
    {
        await using var server = new OverlayServer();
        await server.StartAsync(TestPort);

        try
        {
            Assert.True(server.IsRunning);

            // 1. Diagnostics endpoint responds.
            using var http = new HttpClient();
            var diag = await http.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{TestPort}/diagnostics");
            Assert.Equal("running", diag.GetProperty("status").GetString());

            // 2. Overlay page is served.
            var html = await http.GetStringAsync($"http://127.0.0.1:{TestPort}/overlay");
            Assert.Contains("Flight Studio Overlay", html);

            // 3. WebSocket client receives published telemetry.
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{TestPort}/ws/telemetry"), CancellationToken.None);

            // Drain the initial state frame sent on connect.
            await ReceiveTextAsync(ws);

            var snapshot = MockSimulatorClient.BuildSnapshot(300, DateTimeOffset.UtcNow); // cruise
            server.Publish(snapshot, FlightPhase.Cruise, "test");

            var json = await ReceiveTextAsync(ws);
            using var payload = JsonDocument.Parse(json);
            Assert.Equal("Cruise", payload.RootElement.GetProperty("flightPhase").GetString());

            var alt = payload.RootElement.GetProperty("fields")
                .GetProperty("indicatedAltitudeFeet").GetProperty("value").GetDouble();
            Assert.Equal(30430, alt, 3);
        }
        finally
        {
            await server.StopAsync();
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
