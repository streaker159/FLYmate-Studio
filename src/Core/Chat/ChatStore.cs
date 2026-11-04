using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightStudio.Core.Chat;

/// <summary>Persists chat settings and commands (%APPDATA%\FLYmate Studio\chat.json).</summary>
public sealed class ChatStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private readonly object _lock = new();
    private ChatSettings _settings = new();

    public event EventHandler? Changed;

    public ChatStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.DataDirectory, "chat.json");
        Load();
    }

    /// <summary>Thread-safe settings access. Mutate on the UI thread, then Save().</summary>
    public ChatSettings Settings
    {
        get { lock (_lock) { return _settings; } }
    }

    public ChatCommand? FindCommand(string id)
    {
        lock (_lock) { return _settings.Commands.FirstOrDefault(c => c.Id == id); }
    }

    public void Save()
    {
        lock (_lock)
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_path, JsonSerializer.Serialize(_settings, JsonOptions));
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        lock (_lock)
        {
            if (File.Exists(_path))
            {
                try
                {
                    _settings = JsonSerializer.Deserialize<ChatSettings>(
                        File.ReadAllText(_path), JsonOptions) ?? new ChatSettings();
                }
                catch (JsonException)
                {
                    File.Copy(_path, _path + ".bak", overwrite: true);
                    _settings = new ChatSettings();
                }
            }
        }
    }
}
