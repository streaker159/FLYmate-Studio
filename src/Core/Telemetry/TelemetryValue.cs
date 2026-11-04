namespace FlightStudio.Core.Telemetry;

/// <summary>
/// A single telemetry field value with its availability state and capture timestamp.
/// </summary>
public readonly record struct TelemetryValue<T>(
    T? Value,
    FieldAvailability Availability,
    DateTimeOffset Timestamp)
{
    public bool HasValue => Availability is FieldAvailability.Live
        or FieldAvailability.Calculated
        or FieldAvailability.Manual;

    public static TelemetryValue<T> Live(T value, DateTimeOffset timestamp) =>
        new(value, FieldAvailability.Live, timestamp);

    public static TelemetryValue<T> Calculated(T value, DateTimeOffset timestamp) =>
        new(value, FieldAvailability.Calculated, timestamp);

    public static TelemetryValue<T> Manual(T value, DateTimeOffset timestamp) =>
        new(value, FieldAvailability.Manual, timestamp);

    public static TelemetryValue<T> Unsupported() =>
        new(default, FieldAvailability.Unsupported, DateTimeOffset.MinValue);

    public static TelemetryValue<T> Disconnected() =>
        new(default, FieldAvailability.Disconnected, DateTimeOffset.MinValue);

    public override string ToString() =>
        HasValue ? $"{Value} ({Availability})" : Availability.ToString();
}
