namespace FlightStudio.Core.Soundboard;

/// <summary>How a pad picks among its linked sounds (spec §10).</summary>
public enum PlaybackMode
{
    /// <summary>Always play the first linked file.</summary>
    Single,

    /// <summary>Randomly pick one file (no immediate repeats).</summary>
    Random,

    /// <summary>Play every linked file in order, back to back.</summary>
    Sequential,

    /// <summary>Play the next file each activation, wrapping around.</summary>
    Rotating,

    /// <summary>Random order covering every file before repeating.</summary>
    Shuffle,
}

/// <summary>Automatic flight events that can trigger sounds (spec §10 trigger sources).</summary>
public enum FlightEventType
{
    SeatbeltSignOn,
    SeatbeltSignOff,
    GearDown,
    GearUp,
    EngineStart,
    EngineShutdown,
    ParkingBrakeSet,
    ParkingBrakeReleased,
    Takeoff,
    Touchdown,
}

/// <summary>One imported audio file in the media library.</summary>
public sealed class SoundItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    public string Name { get; set; } = "New sound";

    /// <summary>Absolute path of the imported copy inside the app media folder.</summary>
    public string FilePath { get; set; } = string.Empty;

    public double DurationSeconds { get; set; }

    public string Category { get; set; } = string.Empty;

    /// <summary>Per-file volume 0–1.</summary>
    public double Volume { get; set; } = 1.0;
}

/// <summary>Where a pad gets its audio from: a single file or a whole folder.</summary>
public enum SoundSourceType
{
    File,
    Folder,
}

/// <summary>A file or folder reference played in place — nothing is copied or imported.</summary>
public sealed class SoundSource
{
    public SoundSourceType Type { get; set; } = SoundSourceType.File;

    public string Path { get; set; } = string.Empty;
}

/// <summary>
/// A soundboard pad: one trigger playing one or more linked sounds.
/// Triggered by button, global hotkey (Stream Deck compatible), flight events,
/// or the local HTTP API.
/// </summary>
public sealed class SoundPad
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    public string Name { get; set; } = "New pad";

    /// <summary>Files and folders this pad plays, in order. Folders expand at play time.</summary>
    public List<SoundSource> Sources { get; set; } = [];

    /// <summary>Legacy library links (pre-sources format); migrated to <see cref="Sources"/> on load.</summary>
    public List<string> SoundIds { get; set; } = [];

    public PlaybackMode Mode { get; set; } = PlaybackMode.Single;

    /// <summary>Pad volume 0–1 (multiplied with per-file and master volume).</summary>
    public double Volume { get; set; } = 1.0;

    /// <summary>Global hotkey, e.g. "Ctrl+Alt+F5". Stream Deck "Hotkey" actions use these.</summary>
    public string? Hotkey { get; set; }

    /// <summary>Flight events that trigger this pad automatically.</summary>
    public List<FlightEventType> Triggers { get; set; } = [];
}

/// <summary>Root persisted soundboard configuration.</summary>
public sealed class SoundboardConfig
{
    public List<SoundItem> Sounds { get; set; } = [];

    public List<SoundPad> Pads { get; set; } = [];

    /// <summary>Master volume 0–1.</summary>
    public double MasterVolume { get; set; } = 1.0;
}
