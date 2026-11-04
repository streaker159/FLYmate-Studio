namespace FlightStudio.Core.Chat;

/// <summary>A chat message from any connected platform, normalised (spec §8).</summary>
public sealed record ChatMessage(
    string Platform,
    string Channel,
    string User,
    string Text);

/// <summary>What a chat command does when triggered.</summary>
public enum CommandActionType
{
    None,
    PlaySoundPad,
    CameraView,
}

/// <summary>A viewer chat command, e.g. "!crash" (spec §9).</summary>
public sealed class ChatCommand
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>The text viewers type, e.g. "!crash".</summary>
    public string Trigger { get; set; } = "!command";

    public bool Enabled { get; set; } = true;

    public CommandActionType ActionType { get; set; } = CommandActionType.None;

    /// <summary>Soundboard pad to play when ActionType is PlaySoundPad.</summary>
    public string? SoundPadId { get; set; }

    /// <summary>Camera view 1–5 when ActionType is CameraView.</summary>
    public int CameraView { get; set; } = 1;

    /// <summary>Seconds between activations (global per command).</summary>
    public int CooldownSeconds { get; set; } = 10;
}

/// <summary>Persisted chat/commands configuration.</summary>
public sealed class ChatSettings
{
    public string TwitchChannel { get; set; } = string.Empty;

    public bool AutoConnectTwitch { get; set; }

    /// <summary>The creator's own YouTube Data API key (free, read-only).</summary>
    public string YouTubeApiKey { get; set; } = string.Empty;

    /// <summary>The live video URL (or id) to read chat from.</summary>
    public string YouTubeVideoUrl { get; set; } = string.Empty;

    /// <summary>Master kill switch: disables every viewer-triggered command (spec §9).</summary>
    public bool CommandsEnabled { get; set; } = true;

    public bool SoundCommandsEnabled { get; set; } = true;

    public bool CameraCommandsEnabled { get; set; } = true;

    public List<ChatCommand> Commands { get; set; } = [];
}
