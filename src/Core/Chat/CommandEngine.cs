namespace FlightStudio.Core.Chat;

/// <summary>A matched command ready for execution.</summary>
public sealed record CommandMatch(ChatCommand Command, ChatMessage Message);

/// <summary>
/// Matches chat messages to commands and enforces the safety rules (spec §9):
/// master kill switch, per-category toggles, per-command enable and cooldowns.
/// Commands can never run arbitrary code — they only map to allow-listed actions.
/// </summary>
public sealed class CommandEngine(ChatStore store)
{
    private readonly Dictionary<string, DateTimeOffset> _lastRun = [];
    private readonly object _lock = new();

    /// <summary>
    /// Processes a message; returns the matched command when it should execute,
    /// or null (no match, disabled, or cooling down).
    /// </summary>
    public CommandMatch? Process(ChatMessage message, DateTimeOffset now)
    {
        var settings = store.Settings;

        if (!settings.CommandsEnabled)
        {
            return null;
        }

        var text = message.Text.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        var token = text.Split(' ', 2)[0];

        var command = settings.Commands.FirstOrDefault(c =>
            c.Enabled && string.Equals(c.Trigger, token, StringComparison.OrdinalIgnoreCase));

        if (command is null)
        {
            return null;
        }

        // Category toggles.
        if (command.ActionType == CommandActionType.PlaySoundPad && !settings.SoundCommandsEnabled)
        {
            return null;
        }

        if (command.ActionType == CommandActionType.CameraView && !settings.CameraCommandsEnabled)
        {
            return null;
        }

        lock (_lock)
        {
            if (_lastRun.TryGetValue(command.Id, out var last)
                && (now - last).TotalSeconds < command.CooldownSeconds)
            {
                return null;
            }

            _lastRun[command.Id] = now;
        }

        return new CommandMatch(command, message);
    }
}
