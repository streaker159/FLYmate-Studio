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

    /// <summary>Audio formats playable by the engine (folder expansion filter).</summary>
    public static readonly string[] SupportedExtensions =
        [".mp3", ".wav", ".aiff", ".aif", ".wma", ".m4a", ".mp4"];

    /// <summary>
    /// Expands a pad's sources into playable file paths: files as-is, folders as
    /// every supported audio file inside (sorted by name). Evaluated at play time,
    /// so files added to a folder later are picked up automatically.
    /// </summary>
    internal static List<string> ExpandSources(SoundPad pad)
    {
        var files = new List<string>();

        foreach (var source in pad.Sources)
        {
            if (source.Type == SoundSourceType.File)
            {
                if (File.Exists(source.Path))
                {
                    files.Add(source.Path);
                }
            }
            else if (Directory.Exists(source.Path))
            {
                files.AddRange(Directory.EnumerateFiles(source.Path)
                    .Where(f => SupportedExtensions.Contains(
                        Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
        }

        return files;
    }

    /// <summary>Plays a pad by id. Returns false when the pad or its files are missing.</summary>
    public bool PlayPad(string padId)
    {
        var pad = _store.FindPad(padId);
        if (pad is null)
        {
            return false;
        }

        var files = ExpandSources(pad);
        if (files.Count == 0)
        {
            Log.Warn("Soundboard", $"Pad '{pad.Name}' has no playable files.");
            return false;
        }

        var indices = _sequencer.Next(pad.Id, pad.Mode, files.Count);
        var queue = new Queue<string>(indices.Select(i => files[i]));
        PlayNextInQueue(queue, pad);
        return true;
    }

    /// <summary>Preview a single file in place.</summary>
    public bool PlayFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return false;
        }

        StartPlayback(filePath, padVolume: 1.0, onFinished: null);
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

    private void PlayNextInQueue(Queue<string> queue, SoundPad pad)
    {
        if (queue.Count == 0)
        {
            return;
        }

        var file = queue.Dequeue();
        StartPlayback(file, pad.Volume,
            onFinished: queue.Count > 0 ? () => PlayNextInQueue(queue, pad) : null);
    }

    private void StartPlayback(string filePath, double padVolume, Action? onFinished)
    {
        try
        {
            var reader = new AudioFileReader(filePath)
            {
                Volume = (float)Math.Clamp(_store.MasterVolume * padVolume, 0, 1),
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
            Log.Error("Soundboard", $"Failed to play '{Path.GetFileName(filePath)}': {ex.Message}");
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
