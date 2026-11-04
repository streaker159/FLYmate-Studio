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

- **Phase 2 (started) — Overlay Studio (verified working):**
  - Multiple overlays, each with its own OBS Browser Source URL (`/overlay/{id}`); add/duplicate/delete.
  - Canvas size presets (1080p/1440p/4K/custom).
  - Per-overlay panels: field selection from a 28-field catalogue (incl. ETE, ETA, distance
    remaining, elapsed time, flight progress % and a flight progress bar element).
  - Panel styling: position anchor + pixel offsets, horizontal/vertical layout, size scale,
    background opacity, border toggle, corner radius, and full colour customisation
    (text / labels / background / border / accent) with palette swatches + hex input.
  - Configs persist to `%APPDATA%\FlightStudio\overlays.json`; edits broadcast live over
    WebSocket to connected overlays without reloading browser sources.

- **Phase 3 (started) — Soundboard Studio (verified working):**
  - Media library: MP3/WAV import (copied into app media folder), durations, missing-file flags.
  - Sound pads with playback modes: Single, Random (no immediate repeats), Sequential (chained),
    Rotating, Shuffle (full-cycle coverage).
  - Master × pad × file volume mixing; panic Stop All button.
  - Triggers: pad click, global hotkeys (Stream Deck "Hotkey" action compatible),
    local HTTP API (`/api/soundboard/play/{id}` — Stream Deck Companion / web-request plugins),
    and automatic flight events (seatbelt sign on/off, gear, engines, parking brake,
    takeoff, touchdown) via a transition detector that never fires on missing data.
  - Soundboard works with or without the simulator (spec §10).

- **Phase 6 (started) — Beta distribution (verified working):**
  - Velopack-based installer: `scripts\build-installer.ps1` → `out\releases\FLYmateStudio-win-Setup.exe`.
  - Self-contained win-x64 publish — testers need nothing installed (no .NET, no SDKs).
  - Installer verified: silent install, Start Menu/Desktop shortcuts, app runs from
    `%LOCALAPPDATA%\FLYmateStudio`.
  - One-click updates built in (UpdateService + header button + silent startup check);
    update feed URL pending a hosting decision (GitHub Releases recommended) — set
    `update-source.txt` or `UpdateService.DefaultUpdateUrl`.

- **Phase 3/4 (continued) — Chat & Commands + cameras (verified working):**
  - Twitch chat connection via official anonymous read-only IRC (channel name only, no login);
    auto-reconnect, PING keepalive. Replies/YouTube arrive with OAuth account linking later.
  - Command engine: unlimited custom commands (trigger/enable/cooldown), actions mapped to
    an allow-list only (play sound pad, camera view 1–5); master kill switch (green
    ENABLED / red DISABLED header button) + per-category sound/camera toggles.
  - Camera views via settable CAMERA STATE through a cross-thread SimConnect action queue
    (experimental; pilot always keeps manual control).
  - FM Studio logo as application icon (exe, shortcuts, installer).
  - Performance: preview uses static sample data + suspends its browser on other tabs;
    measured ~0.7% CPU while serving overlays.
  - **v0.2.0 released; one-click auto-update from v0.1.0 verified end-to-end on a real install.**

## In development

- Phase 0 feasibility items that require the MSFS 2024 SDK (SDK not yet installed).

## Tested

- `dotnet build` clean: 0 warnings, 0 errors.
- `dotnet test`: **38/38 passing** — phase-engine classification + hysteresis + manual override,
  telemetry availability semantics, mock flight profile + progress data, overlay config store
  round-trip, payload duration/ETA formatting, overlay server end-to-end
  (HTTP diagnostics, config API, page serving, WebSocket telemetry + config push).
- Manual verification: mock flight streamed into OBS (user's real scene); Overlay Studio
  field toggles and progress bar verified live in a browser (screenshot-verified).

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

- None. The MSFS 2024 SDK is installed (`C:\MSFS 2024 SDK`, v1.7.3) and live SimConnect
  telemetry is verified working end-to-end (sim → desktop → OBS overlay).

## Known SDK limitations (recorded, to verify)

- ~~The managed SimConnect wrapper targets .NET Framework; compatibility with .NET 10 must
  be verified.~~ **VERIFIED 2026-11-04: the MSFS 2024 SDK 1.7.3 managed wrapper
  (v12.2.0.0, x64) works directly under .NET 10 — live telemetry confirmed with a real
  C172SP session. No bridge process needed.** Note: the wrapper must be referenced
  directly by the executable project so it appears in the host `deps.json`
  (transitively copied raw references are not resolvable and crash at first use).
- The SimConnect Camera API is beta and drives a dedicated add-on camera, not necessarily
  the user's saved camera slots (spec §12). Camera switching is not promised until validated.
- EFB embedded browser environment must not be assumed to have unrestricted filesystem or
  localhost HTTP access (spec §14).

## Recommended next steps

1. Finish Phase 1 foundation and verify `dotnet build` + `dotnet test` pass.
2. Verify the transparent overlay renders in OBS as a Browser Source.
3. Install the MSFS 2024 SDK and run the first live SimConnect telemetry test.
4. Begin the EFB feasibility prototype from the official template.
