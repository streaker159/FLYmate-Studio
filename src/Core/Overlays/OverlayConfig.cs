namespace FlightStudio.Core.Overlays;

public enum PanelAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    MiddleCenter,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

public enum PanelOrientation
{
    Horizontal,
    Vertical,
}

public enum PanelKind
{
    /// <summary>A group of telemetry fields.</summary>
    Fields,

    /// <summary>A logo or image imported by the creator.</summary>
    Image,
}

/// <summary>
/// One overlay (one OBS Browser Source). A creator may have any number of
/// overlays, each with its own URL and its own set of panels (spec §6).
/// </summary>
public sealed class OverlayConfig
{
    public string Id { get; set; } = NewId();

    public string Name { get; set; } = "New overlay";

    public int Width { get; set; } = 1920;

    public int Height { get; set; } = 1080;

    public bool UseManualRoute { get; set; }
    public bool ShowRouteCities { get; set; }
    public string DepartureCode { get; set; } = "";
    public string DestinationCode { get; set; } = "";
    public string DepartureCity { get; set; } = "";
    public string DestinationCity { get; set; } = "";

    public List<PanelConfig> Panels { get; set; } = [];

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    public OverlayConfig Clone() => new()
    {
        Id = NewId(),
        Name = Name,
        Width = Width,
        Height = Height,
        UseManualRoute = UseManualRoute,
        ShowRouteCities = ShowRouteCities,
        DepartureCode = DepartureCode,
        DestinationCode = DestinationCode,
        DepartureCity = DepartureCity,
        DestinationCity = DestinationCity,
        Panels = [.. Panels.Select(p => p.Clone())],
    };
}

/// <summary>A positioned group of telemetry fields inside an overlay.</summary>
public sealed class PanelConfig
{
    public string Id { get; set; } = OverlayConfig.NewId();

    public string Name { get; set; } = "New panel";

    public PanelAnchor Anchor { get; set; } = PanelAnchor.BottomCenter;

    /// <summary>Horizontal offset in pixels from the anchor position.</summary>
    public int OffsetX { get; set; }

    /// <summary>Vertical offset in pixels from the anchor position.</summary>
    public int OffsetY { get; set; } = 28;

    public PanelOrientation Orientation { get; set; } = PanelOrientation.Horizontal;

    /// <summary>Size multiplier for the whole panel (0.5–2.0).</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>Background opacity 0–1. 0 = fully transparent background.</summary>
    public double BackgroundOpacity { get; set; } = 0.78;

    public bool ShowLabels { get; set; } = true;

    /// <summary>Show the panel border line.</summary>
    public bool ShowBorder { get; set; } = true;

    /// <summary>Corner radius in pixels.</summary>
    public int CornerRadius { get; set; } = 12;

    // ----- Colours (hex, e.g. "#EAF1FF") -----
    public string TextColor { get; set; } = "#EAF1FF";
    public string LabelColor { get; set; } = "#8FA8CC";
    public string BackgroundColor { get; set; } = "#0C1018";
    public string BorderColor { get; set; } = "#78AAFF";

    /// <summary>Accent colour used for the progress bar fill and highlights.</summary>
    public string AccentColor { get; set; } = "#4F8DF7";

    // ----- Flight progress bar options (used when the panel shows flightProgressBar) -----

    /// <summary>Bar length in design pixels.</summary>
    public int ProgressBarWidthPx { get; set; } = 320;

    /// <summary>Bar thickness in design pixels.</summary>
    public int ProgressBarHeightPx { get; set; } = 8;

    /// <summary>Show the plane icon travelling along the bar.</summary>
    public bool ProgressShowPlane { get; set; } = true;

    /// <summary>Show the percentage label next to the bar.</summary>
    public bool ProgressShowPercent { get; set; } = true;

    /// <summary>Show departure/destination codes at the ends of the bar.</summary>
    public bool ProgressShowEndpoints { get; set; }

    /// <summary>Colour of the unfilled track.</summary>
    public string ProgressTrackColor { get; set; } = "#8FA8CC";

    public PanelKind Kind { get; set; } = PanelKind.Fields;

    /// <summary>Stored media filename for image panels (served from /media/images/).</summary>
    public string? ImageFile { get; set; }

    /// <summary>Image display width in design pixels; height follows the aspect ratio.</summary>
    public int ImageWidthPx { get; set; } = 300;

    /// <summary>Image opacity 0–1.</summary>
    public double ImageOpacity { get; set; } = 1.0;

    /// <summary>Telemetry field keys to display, in catalogue order.</summary>
    public List<string> Fields { get; set; } = [];

    public PanelConfig Clone() => new()
    {
        Id = OverlayConfig.NewId(),
        Name = Name,
        Anchor = Anchor,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        Orientation = Orientation,
        Scale = Scale,
        BackgroundOpacity = BackgroundOpacity,
        ShowLabels = ShowLabels,
        ShowBorder = ShowBorder,
        CornerRadius = CornerRadius,
        TextColor = TextColor,
        LabelColor = LabelColor,
        BackgroundColor = BackgroundColor,
        BorderColor = BorderColor,
        AccentColor = AccentColor,
        ProgressBarWidthPx = ProgressBarWidthPx,
        ProgressBarHeightPx = ProgressBarHeightPx,
        ProgressShowPlane = ProgressShowPlane,
        ProgressShowPercent = ProgressShowPercent,
        ProgressShowEndpoints = ProgressShowEndpoints,
        ProgressTrackColor = ProgressTrackColor,
        Kind = Kind,
        ImageFile = ImageFile,
        ImageWidthPx = ImageWidthPx,
        ImageOpacity = ImageOpacity,
        Fields = [.. Fields],
    };
}
