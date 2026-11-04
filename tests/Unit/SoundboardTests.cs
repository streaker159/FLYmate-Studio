using FlightStudio.Audio;
using FlightStudio.Core.Soundboard;
using FlightStudio.Core.Telemetry;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class PadSequencerTests
{
    [Fact]
    public void SingleAlwaysPlaysFirst()
    {
        var seq = new PadSequencer(seed: 1);
        Assert.Equal([0], seq.Next("p", PlaybackMode.Single, 4));
        Assert.Equal([0], seq.Next("p", PlaybackMode.Single, 4));
    }

    [Fact]
    public void SequentialPlaysAllInOrder()
    {
        var seq = new PadSequencer(seed: 1);
        Assert.Equal([0, 1, 2], seq.Next("p", PlaybackMode.Sequential, 3));
    }

    [Fact]
    public void RotatingCyclesThroughAll()
    {
        var seq = new PadSequencer(seed: 1);
        Assert.Equal([0], seq.Next("p", PlaybackMode.Rotating, 3));
        Assert.Equal([1], seq.Next("p", PlaybackMode.Rotating, 3));
        Assert.Equal([2], seq.Next("p", PlaybackMode.Rotating, 3));
        Assert.Equal([0], seq.Next("p", PlaybackMode.Rotating, 3));
    }

    [Fact]
    public void RandomNeverImmediatelyRepeats()
    {
        var seq = new PadSequencer(seed: 42);
        int last = seq.Next("p", PlaybackMode.Random, 3)[0];

        for (int i = 0; i < 200; i++)
        {
            int next = seq.Next("p", PlaybackMode.Random, 3)[0];
            Assert.NotEqual(last, next);
            last = next;
        }
    }

    [Fact]
    public void ShuffleCoversAllBeforeRepeating()
    {
        var seq = new PadSequencer(seed: 7);
        var first = new HashSet<int>();
        for (int i = 0; i < 4; i++)
        {
            first.Add(seq.Next("p", PlaybackMode.Shuffle, 4)[0]);
        }

        Assert.Equal(4, first.Count);
    }

    [Fact]
    public void EmptyPadReturnsNothing()
    {
        var seq = new PadSequencer(seed: 1);
        Assert.Empty(seq.Next("p", PlaybackMode.Random, 0));
    }
}

public class FlightEventDetectorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static TelemetrySnapshot Snap(bool? seatbelt = null, bool? onGround = null, bool? engines = null)
    {
        return new TelemetrySnapshot
        {
            Timestamp = T0,
            SeatbeltSignOn = seatbelt is { } s ? TelemetryValue<bool>.Live(s, T0) : TelemetryValue<bool>.Disconnected(),
            OnGround = onGround is { } g ? TelemetryValue<bool>.Live(g, T0) : TelemetryValue<bool>.Disconnected(),
            AnyEngineRunning = engines is { } e ? TelemetryValue<bool>.Live(e, T0) : TelemetryValue<bool>.Disconnected(),
        };
    }

    [Fact]
    public void NoEventsOnFirstSnapshot()
    {
        var det = new FlightEventDetector();
        Assert.Empty(det.Update(Snap(seatbelt: true)));
    }

    [Fact]
    public void SeatbeltTransitionsEmitEvents()
    {
        var det = new FlightEventDetector();
        det.Update(Snap(seatbelt: false));
        Assert.Contains(FlightEventType.SeatbeltSignOn, det.Update(Snap(seatbelt: true)));
        Assert.Contains(FlightEventType.SeatbeltSignOff, det.Update(Snap(seatbelt: false)));
    }

    [Fact]
    public void TakeoffAndTouchdown()
    {
        var det = new FlightEventDetector();
        det.Update(Snap(onGround: true));
        Assert.Contains(FlightEventType.Takeoff, det.Update(Snap(onGround: false)));
        Assert.Contains(FlightEventType.Touchdown, det.Update(Snap(onGround: true)));
    }

    [Fact]
    public void NoEventsFromUnavailableData()
    {
        var det = new FlightEventDetector();
        det.Update(Snap());
        Assert.Empty(det.Update(Snap(seatbelt: true))); // prev was Disconnected
    }

    [Fact]
    public void NoEventWithoutChange()
    {
        var det = new FlightEventDetector();
        det.Update(Snap(seatbelt: true, engines: true));
        Assert.Empty(det.Update(Snap(seatbelt: true, engines: true)));
    }
}

public class SoundboardStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), $"flightstudio-sb-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    [Fact]
    public void RoundTripsSoundsAndPads()
    {
        var store = new SoundboardStore(_path);
        var sound = new SoundItem { Name = "Crash", FilePath = @"C:\x\crash.mp3", DurationSeconds = 2.5 };
        store.AddSound(sound);
        store.AddPad(new SoundPad
        {
            Name = "Crash!",
            SoundIds = [sound.Id],
            Mode = PlaybackMode.Random,
            Hotkey = "Ctrl+Alt+F5",
            Triggers = [FlightEventType.Touchdown],
        });
        store.MasterVolume = 0.8;
        store.Save();

        var reloaded = new SoundboardStore(_path);
        Assert.Equal(0.8, reloaded.MasterVolume);
        var pad = Assert.Single(reloaded.Pads);
        Assert.Equal("Crash!", pad.Name);
        Assert.Equal(PlaybackMode.Random, pad.Mode);
        Assert.Equal("Ctrl+Alt+F5", pad.Hotkey);
        Assert.Equal([FlightEventType.Touchdown], pad.Triggers);
        Assert.Equal([sound.Id], pad.SoundIds);
    }

    [Fact]
    public void RemovingSoundDetachesItFromPads()
    {
        var store = new SoundboardStore(_path);
        var sound = new SoundItem { Name = "Horn" };
        store.AddSound(sound);
        var pad = new SoundPad { SoundIds = [sound.Id] };
        store.AddPad(pad);

        store.RemoveSound(sound.Id);

        Assert.Empty(store.FindPad(pad.Id)!.SoundIds);
        Assert.Null(store.FindSound(sound.Id));
    }
}
