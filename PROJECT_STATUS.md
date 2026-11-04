# PROJECT_STATUS

_Last updated: 2026-11-04_

## Completed

- Development environment inspected (Windows 11, winget, MSFS 2024 Microsoft Store edition detected).
- Developer tooling installed via winget: .NET SDK 10.0.403, Git 2.56, Node.js 26.13 LTS.
- Repository initialised (Git, `.gitignore`, `.editorconfig`, docs).
- **Phase 1 — Desktop foundation (verified working):**
  - Solution `FlightStudio.slnx` with Core / SimConnectAdapter / LocalServer / Desktop / Tests projects.
  - Core telemetry model with per-field availability states (Live/Calculated/Manual/Unsupported/Disconnected).
  - Flight-phase engine with hysteresis and manual override.
  - Mock telemetry source simulating a full 10-minute flight cycle (simulator-independent test mode).
  - WPF dark-mode dashboard: simulator status, aircraft, phase, live telemetry, viewer-controls kill switch.
  - Loopback-only overlay server (HTTP + WebSocket) with auto-start, diagnostics endpoint, copyable OBS URL.
  - Transparent overlay page with auto-reconnect and stale-data indicator.

## In development

- Phase 0 feasibility items that require the MSFS 2024 SDK (SDK not yet installed).

## Tested

- `dotnet build` clean: 0 warnings, 0 errors.
- `dotnet test`: **25/25 passing** — phase-engine classification + hysteresis + manual override,
  telemetry availability semantics, mock flight profile, overlay server end-to-end
  (HTTP diagnostics, page serving, WebSocket telemetry push).
- Manual verification: app launched, mock flight streamed, overlay rendered live data
  in a real browser (screenshot-verified: route panel, phase indicator, telemetry bar).

## Remaining (high level)

- Phase 0 feasibility items that require the MSFS 2024 SDK:
  - Live SimConnect telemetry (SDK not yet installed on this machine).
  - EFB template prototype.
  - Saved camera view investigation.
- Phase 2 — Overlay Studio visual editor, OBS WebSocket integration.
- Phase 3 — Soundboard, YouTube/Twitch chat, command engine, announcements.
- Phase 4 — Camera studio, viewer challenges, aircraft profiles.
- Phase 5 — EFB & Tablet Studio.
- Phase 6 — Licensing, installer, auto-updates, commercial hardening.

## Current blockers

- **MSFS 2024 SDK not installed.** Required for live SimConnect data and the EFB package.
  Workaround in place: all telemetry consumers run against a mock telemetry source.
  To install: start MSFS 2024 → Options → General → Developers → Developer Mode ON →
  Help menu → SDK Installer, or download from the official flightsimulator.com SDK page.

## Known SDK limitations (recorded, to verify)

- The managed SimConnect wrapper (`Microsoft.FlightSimulator.SimConnect`) targets
  .NET Framework; compatibility with .NET 10 must be verified. If incompatible, a small
  bridge process with local IPC will isolate SimConnect (per spec §3).
- The SimConnect Camera API is beta and drives a dedicated add-on camera, not necessarily
  the user's saved camera slots (spec §12). Camera switching is not promised until validated.
- EFB embedded browser environment must not be assumed to have unrestricted filesystem or
  localhost HTTP access (spec §14).

## Recommended next steps

1. Finish Phase 1 foundation and verify `dotnet build` + `dotnet test` pass.
2. Verify the transparent overlay renders in OBS as a Browser Source.
3. Install the MSFS 2024 SDK and run the first live SimConnect telemetry test.
4. Begin the EFB feasibility prototype from the official template.
