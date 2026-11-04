using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightStudio.Core.Soundboard;

/// <summary>
/// Persists the soundboard as JSON in %APPDATA%\FLYmate Studio\soundboard.json.
/// Thread-safe reads for the trigger paths (hotkeys, HTTP, flight events).
/// </summary>
public sealed class SoundboardStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private readonly object _lock = new();
    private SoundboardConfig _config = new();

    public event EventHandler? Changed;

    public SoundboardStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.DataDirectory, "soundboard.json");
        Load();
    }

    public string FilePath => _path;

    public double MasterVolume
    {
        get { lock (_lock) { return _config.MasterVolume; } }
        set { lock (_lock) { _config.MasterVolume = value; } }
    }

    public IReadOnlyList<SoundItem> Sounds
    {
        get { lock (_lock) { return [.. _config.Sounds]; } }
    }

    public IReadOnlyList<SoundPad> Pads
    {
        get { lock (_lock) { return [.. _config.Pads]; } }
    }

    public SoundItem? FindSound(string id)
    {
        lock (_lock) { return _config.Sounds.FirstOrDefault(s => s.Id == id); }
    }

    public SoundPad? FindPad(string id)
    {
        lock (_lock) { return _config.Pads.FirstOrDefault(p => p.Id == id); }
    }

    public void AddSound(SoundItem sound)
    {
        lock (_lock) { _config.Sounds.Add(sound); }
        Save();
    }

    public void RemoveSound(string id)
    {
        lock (_lock)
        {
            _config.Sounds.RemoveAll(s => s.Id == id);
            foreach (var pad in _config.Pads)
            {
                pad.SoundIds.Remove(id);
            }
        }

        Save();
    }

    public void AddPad(SoundPad pad)
    {
        lock (_lock) { _config.Pads.Add(pad); }
        Save();
    }

    public void RemovePad(string id)
    {
        lock (_lock) { _config.Pads.RemoveAll(p => p.Id == id); }
        Save();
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

            File.WriteAllText(_path, JsonSerializer.Serialize(_config, JsonOptions));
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
                    _config = JsonSerializer.Deserialize<SoundboardConfig>(
                        File.ReadAllText(_path), JsonOptions) ?? new SoundboardConfig();
                }
                catch (JsonException)
                {
                    File.Copy(_path, _path + ".bak", overwrite: true);
                    _config = new SoundboardConfig();
                }
            }

            // Migrate legacy library-linked pads to in-place file sources.
            foreach (var pad in _config.Pads.Where(p => p.Sources.Count == 0 && p.SoundIds.Count > 0))
            {
                foreach (var soundId in pad.SoundIds)
                {
                    var sound = _config.Sounds.FirstOrDefault(s => s.Id == soundId);
                    if (sound is not null && !string.IsNullOrEmpty(sound.FilePath))
                    {
                        pad.Sources.Add(new SoundSource { Type = SoundSourceType.File, Path = sound.FilePath });
                    }
                }

                pad.SoundIds.Clear();
            }
        }
    }
}
