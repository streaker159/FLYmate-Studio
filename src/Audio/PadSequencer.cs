using FlightStudio.Core.Soundboard;

namespace FlightStudio.Audio;

/// <summary>
/// Pure selection logic for pad playback modes — which linked sounds play, in
/// which order, on each activation. Kept free of audio I/O so it is testable.
/// </summary>
public sealed class PadSequencer
{
    private readonly Dictionary<string, int> _rotatingIndex = [];
    private readonly Dictionary<string, int> _lastRandom = [];
    private readonly Dictionary<string, Queue<int>> _shuffleQueues = [];
    private readonly Random _random;

    public PadSequencer(int? seed = null)
    {
        _random = seed is { } s ? new Random(s) : new Random();
    }

    /// <summary>Returns the indices (into the pad's sound list) to play, in order.</summary>
    public int[] Next(string padId, PlaybackMode mode, int soundCount)
    {
        if (soundCount <= 0)
        {
            return [];
        }

        switch (mode)
        {
            case PlaybackMode.Single:
                return [0];

            case PlaybackMode.Sequential:
                return [.. Enumerable.Range(0, soundCount)];

            case PlaybackMode.Rotating:
            {
                int index = _rotatingIndex.GetValueOrDefault(padId, 0) % soundCount;
                _rotatingIndex[padId] = (index + 1) % soundCount;
                return [index];
            }

            case PlaybackMode.Random:
            {
                int pick = _random.Next(soundCount);

                // No immediate repeats when there is a choice (spec §10).
                if (soundCount > 1 && _lastRandom.TryGetValue(padId, out int last) && pick == last)
                {
                    pick = (pick + 1 + _random.Next(soundCount - 1)) % soundCount;
                }

                _lastRandom[padId] = pick;
                return [pick];
            }

            case PlaybackMode.Shuffle:
            {
                if (!_shuffleQueues.TryGetValue(padId, out var queue) || queue.Count == 0)
                {
                    var order = Enumerable.Range(0, soundCount).OrderBy(_ => _random.Next()).ToArray();
                    queue = new Queue<int>(order);
                    _shuffleQueues[padId] = queue;
                }

                int next = queue.Dequeue();
                return next < soundCount ? [next] : Next(padId, mode, soundCount);
            }

            default:
                return [0];
        }
    }
}
