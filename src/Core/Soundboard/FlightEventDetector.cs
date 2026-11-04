using FlightStudio.Core.Telemetry;

namespace FlightStudio.Core.Soundboard;

/// <summary>
/// Watches telemetry transitions and emits flight events (seatbelt sign, gear,
/// engines, takeoff/touchdown, parking brake) used as automatic sound triggers.
/// Only emits when both the previous and current values are genuinely available —
/// no events are invented from missing data.
/// </summary>
public sealed class FlightEventDetector
{
    private TelemetrySnapshot? _previous;

    /// <summary>Feed the next snapshot; returns the events that occurred since the last one.</summary>
    public IReadOnlyList<FlightEventType> Update(TelemetrySnapshot current)
    {
        var events = new List<FlightEventType>();
        var prev = _previous;
        _previous = current;

        if (prev is null)
        {
            return events;
        }

        Transition(prev.SeatbeltSignOn, current.SeatbeltSignOn,
            FlightEventType.SeatbeltSignOn, FlightEventType.SeatbeltSignOff, events);

        Transition(prev.GearDown, current.GearDown,
            FlightEventType.GearDown, FlightEventType.GearUp, events);

        Transition(prev.AnyEngineRunning, current.AnyEngineRunning,
            FlightEventType.EngineStart, FlightEventType.EngineShutdown, events);

        Transition(prev.ParkingBrakeOn, current.ParkingBrakeOn,
            FlightEventType.ParkingBrakeSet, FlightEventType.ParkingBrakeReleased, events);

        // OnGround: true→false = takeoff, false→true = touchdown.
        Transition(prev.OnGround, current.OnGround,
            FlightEventType.Touchdown, FlightEventType.Takeoff, events);

        return events;
    }

    public void Reset() => _previous = null;

    private static void Transition(
        TelemetryValue<bool> before,
        TelemetryValue<bool> after,
        FlightEventType onRise,
        FlightEventType onFall,
        List<FlightEventType> events)
    {
        if (!before.HasValue || !after.HasValue || before.Value == after.Value)
        {
            return;
        }

        events.Add(after.Value ? onRise : onFall);
    }
}
