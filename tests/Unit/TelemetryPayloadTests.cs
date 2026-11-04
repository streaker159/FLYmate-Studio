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

    [Theory]
    [InlineData(0, "", "00:00")]
    [InlineData(37800, "", "10:30")]
    [InlineData(37800, "Z", "10:30Z")]
    [InlineData(86399, "", "23:59")]
    [InlineData(90000, "", "01:00")] // wraps past midnight
    public void FormatsClockTimes(double seconds, string suffix, string expected)
    {
        var v = TelemetryPayload.ToClockText(TelemetryValue<double>.Live(seconds, Now), suffix);
        Assert.Equal(expected, v.Value);
    }

    [Fact]
    public void ComputesLocalArrivalTimeFromSimClockOffset()
    {
        // ETA 10:30 UTC with sim local = UTC+10 (e.g. Brisbane) → 20:30 local.
        var s = new TelemetrySnapshot
        {
            Timestamp = Now,
            EtaUtc = TelemetryValue<DateTimeOffset>.Calculated(Now, Now),
            SimZuluTimeSeconds = TelemetryValue<double>.Live(37800, Now),          // 10:30Z
            SimLocalTimeSeconds = TelemetryValue<double>.Live(37800 + 36000, Now), // 20:30 local
        };

        var v = TelemetryPayload.ToLocalEtaText(s);
        Assert.Equal("20:30", v.Value);
        Assert.Equal(FieldAvailability.Calculated, v.Availability);
    }

    [Fact]
    public void ComputesLocalArrivalAcrossMidnightWrap()
    {
        // Sim local clock has wrapped past midnight: local 00:30, zulu 14:30 → offset +10 h.
        var s = new TelemetrySnapshot
        {
            Timestamp = Now,
            EtaUtc = TelemetryValue<DateTimeOffset>.Calculated(new DateTimeOffset(2026, 1, 1, 14, 30, 0, TimeSpan.Zero), Now),
            SimZuluTimeSeconds = TelemetryValue<double>.Live(14.5 * 3600, Now),
            SimLocalTimeSeconds = TelemetryValue<double>.Live(0.5 * 3600, Now),
        };

        var v = TelemetryPayload.ToLocalEtaText(s);
        Assert.Equal("00:30", v.Value);
    }

    [Fact]
    public void LocalEtaUnsupportedWithoutClockData()
    {
        var s = new TelemetrySnapshot
        {
            Timestamp = Now,
            EtaUtc = TelemetryValue<DateTimeOffset>.Calculated(Now, Now),
        };

        Assert.False(TelemetryPayload.ToLocalEtaText(s).HasValue);
    }
}
