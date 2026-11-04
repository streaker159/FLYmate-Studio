using FlightStudio.Core.Overlays;

namespace FlightStudio.LocalServer;

/// <summary>
/// Overlay configuration as sent to browser clients: field keys are resolved
/// against the catalogue so the renderer knows labels, units and formats.
/// </summary>
public sealed record OverlayClientDto(
    string Id,
    string Name,
    int Width,
    int Height,
    bool UseManualRoute,
    bool ShowRouteCities,
    string DepartureCode,
    string DestinationCode,
    string DepartureCity,
    string DestinationCity,
    List<PanelClientDto> Panels)
{
    public static OverlayClientDto From(OverlayConfig o) => new(
        o.Id,
        o.Name,
        o.Width,
        o.Height,
        o.UseManualRoute,
        o.ShowRouteCities,
        o.DepartureCode,
        o.DestinationCode,
        o.DepartureCity,
        o.DestinationCity,
        [.. o.Panels.Select(PanelClientDto.From)]);
}

public sealed record PanelClientDto(
    string Id,
    string Name,
    string Anchor,
    int OffsetX,
    int OffsetY,
    string Orientation,
    double Scale,
    double BackgroundOpacity,
    bool ShowLabels,
    bool ShowBorder,
    int CornerRadius,
    string TextColor,
    string LabelColor,
    string BackgroundColor,
    string BorderColor,
    string AccentColor,
    int ProgressBarWidthPx,
    int ProgressBarHeightPx,
    bool ProgressShowPlane,
    bool ProgressShowPercent,
    bool ProgressShowEndpoints,
    string ProgressTrackColor,
    string Kind,
    string? ImageUrl,
    int ImageWidthPx,
    double ImageOpacity,
    List<FieldClientDto> Fields)
{
    public static PanelClientDto From(PanelConfig p) => new(
        p.Id,
        p.Name,
        p.Anchor.ToString(),
        p.OffsetX,
        p.OffsetY,
        p.Orientation.ToString(),
        p.Scale,
        p.BackgroundOpacity,
        p.ShowLabels,
        p.ShowBorder,
        p.CornerRadius,
        p.TextColor,
        p.LabelColor,
        p.BackgroundColor,
        p.BorderColor,
        p.AccentColor,
        p.ProgressBarWidthPx,
        p.ProgressBarHeightPx,
        p.ProgressShowPlane,
        p.ProgressShowPercent,
        p.ProgressShowEndpoints,
        p.ProgressTrackColor,
        p.Kind.ToString(),
        string.IsNullOrEmpty(p.ImageFile) ? null : $"/media/images/{p.ImageFile}",
        p.ImageWidthPx,
        p.ImageOpacity,
        [.. p.Fields
            .Select(TelemetryFieldCatalogue.Find)
            .Where(d => d is not null)
            .Select(d => FieldClientDto.From(d!))]);
}

public sealed record FieldClientDto(string Key, string Label, string Unit, int Decimals, bool IsText)
{
    public static FieldClientDto From(TelemetryFieldDefinition d) =>
        new(d.Key, d.Label, d.Unit, d.Decimals, d.IsText);
}
