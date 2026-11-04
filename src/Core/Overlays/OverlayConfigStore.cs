using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlightStudio.Core.Overlays;

/// <summary>
/// Persists overlay configurations as JSON in the user's AppData folder
/// (no manual config-file editing required — the UI manages everything, spec §19).
/// Thread-safe: the UI thread writes while the overlay server reads.
/// </summary>
public sealed class OverlayConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private readonly object _lock = new();
    private List<OverlayConfig> _overlays = [];

    public event EventHandler? Changed;

    public OverlayConfigStore(string? path = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _path = path ?? Path.Combine(appData, "FLYmate Studio", "overlays.json");

        // One-time migration from the pre-rename settings folder.
        if (path is null && !File.Exists(_path))
        {
            var legacy = Path.Combine(appData, "FlightStudio", "overlays.json");
            if (File.Exists(legacy))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.Copy(legacy, _path);
            }
        }

        Load();
    }

    public string FilePath => _path;

    public IReadOnlyList<OverlayConfig> Overlays
    {
        get
        {
            lock (_lock)
            {
                return [.. _overlays];
            }
        }
    }

    public OverlayConfig? Find(string id)
    {
        lock (_lock)
        {
            return _overlays.FirstOrDefault(o => o.Id == id);
        }
    }

    public void Add(OverlayConfig overlay)
    {
        lock (_lock)
        {
            _overlays.Add(overlay);
        }

        Save();
    }

    public bool Remove(string id)
    {
        bool removed;
        lock (_lock)
        {
            removed = _overlays.RemoveAll(o => o.Id == id) > 0;
        }

        if (removed)
        {
            Save();
        }

        return removed;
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

            File.WriteAllText(_path, JsonSerializer.Serialize(_overlays, JsonOptions));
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
                    _overlays = JsonSerializer.Deserialize<List<OverlayConfig>>(
                        File.ReadAllText(_path), JsonOptions) ?? [];
                }
                catch (JsonException)
                {
                    // Corrupt file: keep a backup rather than destroying user data.
                    File.Copy(_path, _path + ".bak", overwrite: true);
                    _overlays = [];
                }
            }
        }

        if (_overlays.Count == 0)
        {
            lock (_lock)
            {
                _overlays = [CreateDefault()];
            }

            Save();
        }
    }

    /// <summary>The starter overlay new users see: a bottom telemetry bar and a route card.</summary>
    public static OverlayConfig CreateDefault() => new()
    {
        Name = "Main overlay",
        Width = 1920,
        Height = 1080,
        Panels =
        [
            new PanelConfig
            {
                Name = "Flight data bar",
                Anchor = PanelAnchor.BottomCenter,
                OffsetY = 28,
                Fields =
                [
                    "indicatedAltitudeFeet",
                    "indicatedAirspeedKnots",
                    "groundSpeedKnots",
                    "verticalSpeedFpm",
                    "magneticHeadingDegrees",
                    "fuelPercent",
                ],
            },
            new PanelConfig
            {
                Name = "Route card",
                Anchor = PanelAnchor.TopRight,
                OffsetX = 28,
                OffsetY = 24,
                Orientation = PanelOrientation.Vertical,
                Fields = ["airlineName", "flightNumber", "route", "flightPhase", "eta"],
            },
            new PanelConfig
            {
                Name = "Progress bar",
                Anchor = PanelAnchor.BottomCenter,
                OffsetY = 110,
                BackgroundOpacity = 0,
                ShowLabels = false,
                Fields = ["flightProgressBar"],
            },
        ],
    };
}
