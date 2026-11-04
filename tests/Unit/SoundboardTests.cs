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
        store.AddPad(new SoundPad
        {
            Name = "Crash!",
            Sources =
            [
                new SoundSource { Type = SoundSourceType.File, Path = @"C:\x\crash.mp3" },
                new SoundSource { Type = SoundSourceType.Folder, Path = @"C:\x\music" },
            ],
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
        Assert.Equal(2, pad.Sources.Count);
        Assert.Equal(SoundSourceType.Folder, pad.Sources[1].Type);
        Assert.Equal(@"C:\x\music", pad.Sources[1].Path);
    }

    [Fact]
    public void MigratesLegacyLibraryLinkedPadsToFileSources()
    {
        // Old-format config: pad references a library sound by id.
        File.WriteAllText(_path, """
            {
              "sounds": [ { "id": "s1", "name": "Horn", "filePath": "C:\\x\\horn.mp3", "durationSeconds": 1.0, "category": "", "volume": 1.0 } ],
              "pads": [ { "id": "p1", "name": "Horn pad", "soundIds": ["s1"], "mode": "single", "volume": 1.0, "triggers": [] } ],
              "masterVolume": 1.0
            }
            """);

        var store = new SoundboardStore(_path);
        var pad = Assert.Single(store.Pads);
        var source = Assert.Single(pad.Sources);
        Assert.Equal(SoundSourceType.File, source.Type);
        Assert.Equal(@"C:\x\horn.mp3", source.Path);
        Assert.Empty(pad.SoundIds);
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

public class SoundSourceExpansionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"flystudio-exp-{Guid.NewGuid():N}");

    public SoundSourceExpansionTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private string Touch(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, [0]);
        return path;
    }

    [Fact]
    public void ExpandsFolderToSupportedAudioFilesSorted()
    {
        Touch("b.mp3");
        Touch("a.wav");
        Touch("notes.txt");    // unsupported — ignored
        Touch("c.m4a");

        var pad = new SoundPad
        {
            Sources = [new SoundSource { Type = SoundSourceType.Folder, Path = _dir }],
        };

        var files = SoundboardEngine.ExpandSources(pad);
        Assert.Equal(3, files.Count);
        Assert.EndsWith("a.wav", files[0]);
        Assert.EndsWith("b.mp3", files[1]);
        Assert.EndsWith("c.m4a", files[2]);
    }

    [Fact]
    public void MixesFilesAndFoldersInOrderAndSkipsMissing()
    {
        var file = Touch("single.mp3");
        Touch("folder1.mp3");

        var pad = new SoundPad
        {
            Sources =
            [
                new SoundSource { Type = SoundSourceType.File, Path = file },
                new SoundSource { Type = SoundSourceType.File, Path = Path.Combine(_dir, "missing.mp3") },
                new SoundSource { Type = SoundSourceType.Folder, Path = _dir },
            ],
        };

        var files = SoundboardEngine.ExpandSources(pad);

        // single.mp3 (direct), then folder contents (folder1.mp3 + single.mp3).
        Assert.Equal(3, files.Count);
        Assert.EndsWith("single.mp3", files[0]);
    }

    [Fact]
    public void EmptySourcesExpandToNothing()
    {
        Assert.Empty(SoundboardEngine.ExpandSources(new SoundPad()));
    }
}
