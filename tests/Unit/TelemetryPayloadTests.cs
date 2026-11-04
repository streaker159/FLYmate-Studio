using FlightStudio.Core.Telemetry;
using FlightStudio.LocalServer;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class TelemetryPayloadFormattingTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 10, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(7, "7m")]
    [InlineData(0, "0m")]
    [InlineData(59.6, "1h 00m")]
    [InlineData(83, "1h 23m")]
    [InlineData(125, "2h 05m")]
    public void FormatsDurations(double minutes, string expected)
    {
        var v = TelemetryPayload.ToDurationText(TelemetryValue<double>.Calculated(minutes, Now));
        Assert.Equal(expected, v.Value);
        Assert.Equal(FieldAvailability.Calculated, v.Availability);
    }

    [Fact]
    public void FormatsEtaAsUtcTime()
    {
        var v = TelemetryPayload.ToTimeText(TelemetryValue<DateTimeOffset>.Calculated(Now, Now));
        Assert.Equal("10:30Z", v.Value);
    }

    [Fact]
    public void PreservesUnavailability()
    {
        var duration = TelemetryPayload.ToDurationText(TelemetryValue<double>.Disconnected());
        Assert.False(duration.HasValue);
        Assert.Equal(FieldAvailability.Disconnected, duration.Availability);

        var time = TelemetryPayload.ToTimeText(TelemetryValue<DateTimeOffset>.Unsupported());
        Assert.False(time.HasValue);
    }
}
