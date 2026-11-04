using FlightStudio.Core.Simulator;
using FlightStudio.Core.Telemetry;

namespace FlightStudio.SimConnectAdapter;

/// <summary>
/// Placeholder for the live MSFS 2024 SimConnect connection.
///
/// Honest status (spec rule 10 — never claim an SDK feature works without testing):
/// the MSFS 2024 SDK is NOT installed on this machine yet, so this client reports
/// <see cref="SimulatorConnectionState.Failed"/> with a clear reason instead of
/// pretending to connect. Once the SDK is installed, this class will host the
/// SimConnect session (or a bridge process if the managed wrapper proves
/// incompatible with .NET 10 — see docs/architecture.md).
/// </summary>
public sealed class SimConnectClient : ISimulatorClient
{
    public string Name => "MSFS 2024 (SimConnect)";

    public SimulatorConnectionState ConnectionState { get; private set; } = SimulatorConnectionState.Disconnected;

    public TelemetrySnapshot? Latest { get; private set; }

    public string? LastError { get; private set; }

    public event EventHandler<SimulatorConnectionState>? ConnectionStateChanged;

    // Raised once live SimConnect data flows (Phase 0 feasibility pending).
#pragma warning disable CS0067
    public event EventHandler<TelemetrySnapshot>? TelemetryReceived;
#pragma warning restore CS0067

    /// <summary>True when the SimConnect native library is present on this machine.</summary>
    public static bool IsSimConnectAvailable()
    {
        // The MSFS SDK installs SimConnect.dll; packaged apps may also ship it locally.
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "SimConnect.dll"),
            @"C:\MSFS 2024 SDK\SimConnect SDK\lib\SimConnect.dll",
        };
        return candidates.Any(File.Exists);
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!IsSimConnectAvailable())
        {
            LastError = "MSFS 2024 SDK (SimConnect.dll) not found. Install the SDK via "
                + "MSFS 2024 Developer Mode → Help → SDK Installer, then restart Flight Studio.";
            SetState(SimulatorConnectionState.Failed);
            return Task.CompletedTask;
        }

        // TODO(Phase 0 feasibility): establish the SimConnect session here once the SDK
        // is installed and the managed wrapper's .NET 10 compatibility is verified.
        LastError = "SimConnect integration not yet implemented (SDK compatibility test pending).";
        SetState(SimulatorConnectionState.Failed);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        SetState(SimulatorConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        SetState(SimulatorConnectionState.Disconnected);
        return ValueTask.CompletedTask;
    }

    private void SetState(SimulatorConnectionState state)
    {
        if (ConnectionState == state)
        {
            return;
        }

        ConnectionState = state;
        ConnectionStateChanged?.Invoke(this, state);
    }
}
