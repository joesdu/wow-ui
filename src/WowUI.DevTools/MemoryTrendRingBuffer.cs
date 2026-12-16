using WowUI.DevTools.Protocol;

namespace WowUI.DevTools;

/// <summary>Zero-allocation time-series memory, GC, NodeArena, and GPU texture sample.</summary>
public readonly record struct MemorySample(
    DateTimeOffset TimestampUtc,
    long ManagedHeapBytes,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    int ArenaActiveNodes,
    long GpuTextureMemoryBytes,
    long EstimatedGpuMemoryBytes);

/// <summary>
/// Fixed-size thread-safe ring buffer recording <see cref="MemorySample"/> history with zero heap allocation on <see cref="Push"/>.
/// </summary>
public sealed class MemoryTrendRingBuffer
{
    private readonly MemorySample[] _buffer;
    private readonly Lock _lock = new();
    private int _writeIndex;
    private int _count;

    /// <summary>Creates a bounded memory trend ring buffer with the specified <paramref name="capacity"/> (at least 1).</summary>
    public MemoryTrendRingBuffer(int capacity = 120)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _buffer = new MemorySample[capacity];
    }

    /// <summary>Maximum number of samples retained before overwriting the oldest entry.</summary>
    public int Capacity => _buffer.Length;

    /// <summary>Current number of stored samples (at most <see cref="Capacity"/>).</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    /// <summary>Appends a sample in O(1) time with zero managed heap allocation.</summary>
    public void Push(in MemorySample sample)
    {
        lock (_lock)
        {
            _buffer[_writeIndex] = sample;
            _writeIndex = (_writeIndex + 1) % _buffer.Length;
            if (_count < _buffer.Length)
            {
                _count++;
            }
        }
    }

    /// <summary>Clears all recorded samples without reallocating the backing buffer.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _writeIndex = 0;
            _count = 0;
        }
    }

    /// <summary>Attempts to read the most recently pushed sample with zero allocation.</summary>
    public bool TryGetLatest(out MemorySample sample)
    {
        lock (_lock)
        {
            if (_count == 0)
            {
                sample = default;
                return false;
            }

            var lastIndex = _writeIndex == 0 ? _buffer.Length - 1 : _writeIndex - 1;
            sample = _buffer[lastIndex];
            return true;
        }
    }

    /// <summary>Returns an oldest-to-newest snapshot array of recorded <see cref="MemorySample"/> entries.</summary>
    public MemorySample[] Snapshot()
    {
        lock (_lock)
        {
            if (_count == 0)
            {
                return [];
            }

            var result = new MemorySample[_count];
            var start = _count < _buffer.Length ? 0 : _writeIndex;
            for (var i = 0; i < _count; i++)
            {
                result[i] = _buffer[(start + i) % _buffer.Length];
            }
            return result;
        }
    }

    /// <summary>Returns an oldest-to-newest array of serializable <see cref="MemorySampleDto"/> records.</summary>
    public MemorySampleDto[] SnapshotDtos()
    {
        lock (_lock)
        {
            if (_count == 0)
            {
                return [];
            }

            var result = new MemorySampleDto[_count];
            var start = _count < _buffer.Length ? 0 : _writeIndex;
            for (var i = 0; i < _count; i++)
            {
                var s = _buffer[(start + i) % _buffer.Length];
                result[i] = new MemorySampleDto(
                    s.TimestampUtc,
                    s.ManagedHeapBytes,
                    s.Gen0Collections,
                    s.Gen1Collections,
                    s.Gen2Collections,
                    s.ArenaActiveNodes,
                    s.GpuTextureMemoryBytes,
                    s.EstimatedGpuMemoryBytes);
            }
            return result;
        }
    }
}
