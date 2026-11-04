# FLYmate Studio

Commercial Windows desktop application for Microsoft Flight Simulator 2024 content creators.

FLYmate Studio combines simulator telemetry, configurable streaming overlays, interactive live
chat commands, an audio soundboard, cabin announcements, camera control, optional viewer
challenges, and custom in-simulator EFB tablet applications — all in one app.

## Platform

- **OS:** Windows 11
- **Simulator:** Microsoft Flight Simulator 2024 (Microsoft Store and Steam)
- **Desktop runtime:** .NET 10 (WPF)
- **Overlay renderer:** TypeScript / HTML / CSS served by a local ASP.NET Core server
- **EFB app:** Official MSFS 2024 EFB SDK (TypeScript/JSX)

## Repository layout

```
FlightStudio/
├── README.md
├── PROJECT_STATUS.md       Live development status, blockers, SDK limitations
├── docs/                   Architecture and user documentation
├── src/
│   ├── Desktop/            WPF desktop application (dashboard, studios)
│   ├── Core/               Domain models, telemetry catalogue, flight-phase engine
│   ├── SimConnectAdapter/  Simulator connection service (SimConnect + mock source)
│   └── LocalServer/        Local overlay HTTP/WebSocket server
├── web/
│   ├── overlay-renderer/   Transparent browser-source overlay pages
│   └── overlay-editor/     Visual overlay editor (future)
├── efb/
│   └── flightstudio-efb/   In-simulator EFB tablet app (future)
├── tests/
│   ├── Unit/               Automated unit tests
│   └── Integration/        Integration tests and manual test plan
├── installer/              Installer scripts (future)
├── scripts/                Development helper scripts
└── assets/                 Shared assets
```

## Development prerequisites (developers only — not customers)

- .NET 10 SDK
- Node.js LTS
- Git
- MSFS 2024 SDK (for live SimConnect telemetry and the EFB package)

## Building

```powershell
dotnet build FlightStudio.slnx
dotnet test FlightStudio.slnx
```

## Running

```powershell
dotnet run --project src\Desktop
```

The app starts in **mock telemetry mode** when the simulator or the MSFS SDK is unavailable,
so every feature can be previewed without MSFS running.

See [PROJECT_STATUS.md](./PROJECT_STATUS.md) for current progress.
