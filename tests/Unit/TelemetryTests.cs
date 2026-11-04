using FlightStudio.Core.Telemetry;
using FlightStudio.SimConnectAdapter;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class TelemetryValueTests
{
    [Fact]
    public void LiveValueHasValue()
    {
        var v = TelemetryValue<double>.Live(123.4, DateTimeOffset.UtcNow);
        Assert.True(v.HasValue);
        Assert.Equal(FieldAvailability.Live, v.Availability);
        Assert.Equal(123.4, v.Value);
    }

    [Fact]
    public void DisconnectedValueHasNoValue()
    {
        var v = TelemetryValue<double>.Disconnected();
        Assert.False(v.HasValue);
        Assert.Equal(FieldAvailability.Disconnected, v.Availability);
    }

    [Fact]
    public void UnsupportedValueHasNoValue()
    {
        var v = TelemetryValue<string>.Unsupported();
        Assert.False(v.HasValue);
    }

    [Fact]
    public void ManualValueHasValue()
    {
        var v = TelemetryValue<string>.Manual("FS001", DateTimeOffset.UtcNow);
        Assert.True(v.HasValue);
        Assert.Equal(FieldAvailability.Manual, v.Availability);
    }
}

public class MockSimulatorClientTests
{
    [Fact]
    public async Task StartStreamsTelemetryAndStopDisconnects()
    {
        await using var client = new MockSimulatorClient { UpdateInterval = TimeSpan.FromMilliseconds(20) };

        var received = new TaskCompletionSource<TelemetrySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TelemetryReceived += (_, s) => received.TrySetResult(s);

        await client.StartAsync();
        Assert.Equal(Core.Simulator.SimulatorConnectionState.Connected, client.ConnectionState);

        var snapshot = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(snapshot.OnGround.HasValue);
        Assert.Equal(FieldAvailability.Live, snapshot.IndicatedAltitudeFeet.Availability);

        await client.StopAsync();
        Assert.Equal(Core.Simulator.SimulatorConnectionState.Disconnected, client.ConnectionState);
    }

    [Theory]
    [InlineData(10, true)]    // parked
    [InlineData(60, true)]    // taxi
    [InlineData(100, true)]   // takeoff roll
    [InlineData(150, false)]  // initial climb
    [InlineData(300, false)]  // cruise
    [InlineData(420, false)]  // descent
    [InlineData(570, true)]   // taxi in
    public void MockFlightProfileMatchesExpectedGroundState(double t, bool expectedOnGround)
    {
        var snapshot = MockSimulatorClient.BuildSnapshot(t, DateTimeOffset.UtcNow);
        Assert.True(snapshot.OnGround.HasValue);
        Assert.Equal(expectedOnGround, snapshot.OnGround.Value);
    }

    [Fact]
    public void MockCruiseHasRealisticValues()
    {
        var s = MockSimulatorClient.BuildSnapshot(300, DateTimeOffset.UtcNow);
        Assert.Equal(30000, s.HeightAboveGroundFeet.Value, 3);
        Assert.True(s.GroundSpeedKnots.Value > 300);
        Assert.False(s.GearDown.Value);
    }

    [Fact]
    public void MockFlightProgressIsMonotonicAndBounded()
    {
        var before = MockSimulatorClient.BuildSnapshot(10, DateTimeOffset.UtcNow);
        var mid = MockSimulatorClient.BuildSnapshot(300, DateTimeOffset.UtcNow);
        var after = MockSimulatorClient.BuildSnapshot(580, DateTimeOffset.UtcNow);

        Assert.Equal(0, before.FlightProgressPercent.Value);
        Assert.InRange(mid.FlightProgressPercent.Value, 1, 99);
        Assert.Equal(100, after.FlightProgressPercent.Value);

        Assert.Equal(FieldAvailability.Calculated, mid.FlightProgressPercent.Availability);
        Assert.True(mid.DistanceRemainingNm.Value > 0);
        Assert.True(mid.EteMinutes.Value > 0);
        Assert.Equal(0, after.EteMinutes.Value);
    }
}
