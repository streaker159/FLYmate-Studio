using FlightStudio.Core.Telemetry;

namespace FlightStudio.Core.Simulator;

public enum SimulatorConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
    Failed,
}

/// <summary>
/// Stable interface between the simulator and the rest of Flight Studio (spec §3).
/// Implementations: MockSimulatorClient (always available) and SimConnectClient
/// (requires the MSFS 2024 SDK). Consumers never reference SimConnect types.
/// </summary>
public interface ISimulatorClient : IAsyncDisposable
{
    /// <summary>Human-readable source name, e.g. "MSFS 2024 (SimConnect)" or "Mock flight data".</summary>
    string Name { get; }

    SimulatorConnectionState ConnectionState { get; }

    /// <summary>Latest telemetry snapshot, or null before the first update.</summary>
    TelemetrySnapshot? Latest { get; }

    /// <summary>
    /// Requests a camera view change (1–5 → cockpit/external/drone/fixed/environment).
    /// Returns false when unsupported or not connected. Experimental (spec §12):
    /// the simulator operator always retains manual camera control.
    /// </summary>
    bool TrySetCameraView(int view);

    event EventHandler<SimulatorConnectionState>? ConnectionStateChanged;

    event EventHandler<TelemetrySnapshot>? TelemetryReceived;

    /// <summary>Begin connecting and streaming telemetry. Non-blocking.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stop streaming and disconnect.</summary>
    Task StopAsync();
}
