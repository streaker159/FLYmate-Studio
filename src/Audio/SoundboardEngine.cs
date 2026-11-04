using FlightStudio.Core.Diagnostics;
using FlightStudio.Core.Soundboard;
using NAudio.Wave;

namespace FlightStudio.Audio;

/// <summary>
/// Soundboard playback engine (NAudio). Plays pads according to their mode,
/// chains sequential playlists, mixes master × pad × file volume, and provides
/// the panic Stop All (spec §10). The soundboard works with or without the
/// simulator running.
/// </summary>
public sealed class SoundboardEngine : IDisposable
{
    private readonly SoundboardStore _store;
    private readonly PadSequencer _sequencer = new();
    private readonly List<ActivePlayback> _active = [];
    private readonly object _lock = new();

    public SoundboardEngine(SoundboardStore store)
    {
        _store = store;
    }

    /// <summary>Number of sounds currently playing.</summary>
    public int ActiveCount
    {
        get { lock (_lock) { return _active.Count; } }
    }

    public event EventHandler? PlaybackChanged;

    /// <summary>Plays a pad by id. Returns false when the pad or its files are missing.</summary>
    public bool PlayPad(string padId)
    {
        var pad = _store.FindPad(padId);
        if (pad is null || pad.SoundIds.Count == 0)
        {
            return false;
        }

        var sounds = pad.SoundIds
            .Select(_store.FindSound)
            .Where(s => s is not null && File.Exists(s.FilePath))
            .Cast<SoundItem>()
            .ToList();

        if (sounds.Count == 0)
        {
            Log.Warn("Soundboard", $"Pad '{pad.Name}' has no playable files.");
            return false;
        }

        var indices = _sequencer.Next(pad.Id, pad.Mode, sounds.Count);
        var queue = new Queue<SoundItem>(indices.Select(i => sounds[i]));
        PlayNextInQueue(queue, pad);
        return true;
    }

    /// <summary>Preview a single library sound.</summary>
    public bool PlaySound(string soundId)
    {
        var sound = _store.FindSound(soundId);
        if (sound is null || !File.Exists(sound.FilePath))
        {
            return false;
        }

        StartPlayback(sound, padVolume: 1.0, onFinished: null);
        return true;
    }

    /// <summary>Panic button: immediately stop every playing sound.</summary>
    public void StopAll()
    {
        ActivePlayback[] playing;
        lock (_lock)
        {
            playing = [.. _active];
        }

        foreach (var p in playing)
        {
            p.Stop();
        }
    }

    public void Dispose() => StopAll();

    private void PlayNextInQueue(Queue<SoundItem> queue, SoundPad pad)
    {
        if (queue.Count == 0)
        {
            return;
        }

        var sound = queue.Dequeue();
        StartPlayback(sound, pad.Volume,
            onFinished: queue.Count > 0 ? () => PlayNextInQueue(queue, pad) : null);
    }

    private void StartPlayback(SoundItem sound, double padVolume, Action? onFinished)
    {
        try
        {
            var reader = new AudioFileReader(sound.FilePath)
            {
                Volume = (float)Math.Clamp(_store.MasterVolume * padVolume * sound.Volume, 0, 1),
            };
            var output = new WaveOutEvent();
            var playback = new ActivePlayback(output, reader, OnStopped);

            output.Init(reader);

            lock (_lock)
            {
                _active.Add(playback);
            }

            output.Play();
            PlaybackChanged?.Invoke(this, EventArgs.Empty);

            void OnStopped(ActivePlayback p)
            {
                lock (_lock)
                {
                    _active.Remove(p);
                }

                PlaybackChanged?.Invoke(this, EventArgs.Empty);
                onFinished?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Soundboard", $"Failed to play '{sound.Name}': {ex.Message}");
        }
    }

    private sealed class ActivePlayback
    {
        private readonly WaveOutEvent _output;
        private readonly AudioFileReader _reader;
        private int _finished;

        public ActivePlayback(WaveOutEvent output, AudioFileReader reader, Action<ActivePlayback> onStopped)
        {
            _output = output;
            _reader = reader;
            _output.PlaybackStopped += (_, _) =>
            {
                if (Interlocked.Exchange(ref _finished, 1) == 0)
                {
                    _output.Dispose();
                    _reader.Dispose();
                    onStopped(this);
                }
            };
        }

        public void Stop()
        {
            try
            {
                _output.Stop();
            }
            catch (Exception)
            {
                // Already stopped/disposed.
            }
        }
    }

    /// <summary>Reads a file's duration for the library display; 0 when unreadable.</summary>
    public static double GetDurationSeconds(string filePath)
    {
        try
        {
            using var reader = new AudioFileReader(filePath);
            return reader.TotalTime.TotalSeconds;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
