# Flight Studio — Architecture Overview

## Design principles

- **Modular:** each feature area is a separate project with a clear interface.
- **Simulator-independent:** every telemetry consumer works against `ISimulatorClient`;
  a mock implementation provides realistic flight data when MSFS is unavailable.
- **Non-blocking:** simulator I/O, audio, chat and the overlay server never block the UI.
- **Configurable:** no hard-coded user names, paths, aircraft or commands.
- **Safe:** viewer-triggered actions are opt-in, rate-limited, phase-restricted, and have a
  global kill switch.

## Projects

| Project | Role |
|---|---|
| `src/Core` | Domain models: telemetry snapshot, field availability states, flight-phase engine, profile models. No UI, no I/O. |
| `src/SimConnectAdapter` | `ISimulatorClient` interface, mock client (always available), SimConnect client (requires MSFS SDK; isolated so the rest of the app never references SimConnect types directly). |
| `src/LocalServer` | ASP.NET Core server bound to `127.0.0.1` only. Serves transparent overlay HTML and pushes telemetry over WebSocket. |
| `src/Desktop` | WPF application: dashboard, navigation shell, settings. Hosts the other services via dependency injection. |
| `tests/Unit` | xUnit tests for Core and adapters. |

## Data flow

```
MSFS 2024 ──SimConnect──▶ SimConnectClient ─┐
                                            ├─▶ TelemetryHub ──▶ FlightPhaseEngine
MockTelemetrySource ────────────────────────┘        │
                                                     ├─▶ WPF Dashboard (UI thread marshalled)
                                                     └─▶ Overlay WebSocket clients (OBS browser sources)
```

- Telemetry snapshots are immutable records, timestamped at capture.
- Every field carries an availability state: `Live`, `Calculated`, `Manual`,
  `Unsupported`, `Disconnected`.
- The flight-phase engine applies hysteresis/smoothing to avoid phase flapping.

## Security

- Overlay server binds to loopback only.
- Overlay URLs are read-only; control endpoints (future) require a local session token.
- OAuth tokens (future) are stored via Windows DPAPI, never in plain text.
- Chat commands can never execute arbitrary code or shell commands.

## SimConnect compatibility note

The official managed wrapper targets .NET Framework. Compatibility with .NET 10 will be
tested once the MSFS SDK is installed. If it fails, `SimConnectAdapter` will be split into a
small .NET Framework bridge process communicating with the main app via named-pipe IPC.
The `ISimulatorClient` interface is designed so this swap is invisible to the rest of the app.
