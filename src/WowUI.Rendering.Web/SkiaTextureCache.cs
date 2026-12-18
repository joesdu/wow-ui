using SkiaSharp;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Web;

/// <summary>
/// O(1) LRU <see cref="SKImage"/> texture cache keyed by <see cref="ImageKey"/> + <see cref="DecodedImage.ContentId"/>,
/// matching <c>ImpellerTextureCache</c>'s exact byte-budget and eviction semantics for <see cref="SkiaWasmRenderBackend"/>.
/// </summary>
public sealed class SkiaTextureCache : IDisposable
{
    /// <summary>Default 64 MiB uncompressed RGBA8888 texture budget.</summary>
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    private sealed class Entry
    {
        public ImageKey Key;
        public long ContentId;
        public uint Version;
        public int Width;
        public int Height;
        public long ByteSize;
        public SKImage? Image;
        public Entry? Prev;
        public Entry? Next;
    }

    private readonly Dictionary<ImageKey, Entry> _map = new();
    private Entry? _head; // Most recently used
    private Entry? _tail; // Least recently used
    private long _maxBytes;
    private long _currentBytes;
    private long _hits;
    private long _misses;
    private long _evictions;
    private long _uploads;

    /// <summary>Creates a new LRU Skia image texture cache with the specified byte budget.</summary>
    public SkiaTextureCache(long maxBytes = DefaultMaxBytes)
    {
        _maxBytes = Math.Max(0L, maxBytes);
    }

    /// <summary>Number of cached <see cref="SKImage"/> entries.</summary>
    public int Count => _map.Count;

    /// <summary>Exact uncompressed RGBA8888 byte footprint currently owned by the cache.</summary>
    public long CurrentBytes => _currentBytes;

    /// <summary>Configured maximum byte budget.</summary>
    public long MaxBytes => _maxBytes;

    /// <summary>Total LRU cache hits.</summary>
    public long Hits => _hits;

    /// <summary>Total LRU cache misses.</summary>
    public long Misses => _misses;

    /// <summary>Total entries evicted to respect <see cref="MaxBytes"/>.</summary>
    public long Evictions => _evictions;

    /// <summary>Total <see cref="SKImage"/> uploads performed.</summary>
    public long Uploads => _uploads;

    /// <summary>Updates the byte budget and evicts least-recently-used entries until within budget.</summary>
    public void SetMaxBytes(long maxBytes)
    {
        _maxBytes = Math.Max(0L, maxBytes);
        EvictToFit(0L);
    }

    /// <summary>
    /// Looks up a cached <see cref="SKImage"/> for <paramref name="key"/> + <paramref name="image"/>,
    /// or uploads <paramref name="image"/> into Skia while enforcing <see cref="MaxBytes"/>.
    /// If the image exceeds <see cref="MaxBytes"/>, returns a transient <see cref="SKImage"/> with
    /// <paramref name="isTransient"/> set so the caller disposes it immediately after drawing.
    /// </summary>
    public SKImage? GetOrUpload(
        ImageKey key,
        uint version,
        DecodedImage image,
        out bool isTransient)
    {
        ArgumentNullException.ThrowIfNull(image);
        isTransient = false;

        if (!key.IsNone && _map.TryGetValue(key, out var existing))
        {
            if (existing.ContentId == image.ContentId
                && existing.Version == version
                && existing.Width == image.Width
                && existing.Height == image.Height
                && existing.Image is not null)
            {
                _hits++;
                MoveToHead(existing);
                return existing.Image;
            }

            RemoveEntry(existing, countAsEviction: false);
        }

        _misses++;
        var byteSize = image.ByteSize;

        if (_maxBytes == 0L || byteSize > _maxBytes)
        {
            if (_maxBytes == 0L)
            {
                EvictToFit(0L);
            }

            var transient = CreateSkImage(image);
            if (transient is not null)
            {
                _uploads++;
                isTransient = true;
            }
            return transient;
        }

        if (!key.IsNone)
        {
            EvictToFit(byteSize);
        }

        var uploaded = CreateSkImage(image);
        if (uploaded is null)
        {
            return null;
        }

        _uploads++;
        if (key.IsNone)
        {
            isTransient = true;
            return uploaded;
        }

        var entry = new Entry
        {
            Key = key,
            ContentId = image.ContentId,
            Version = version,
            Width = image.Width,
            Height = image.Height,
            ByteSize = byteSize,
            Image = uploaded
        };

        _map[key] = entry;
        InsertAtHead(entry);
        _currentBytes += byteSize;
        return uploaded;
    }

    /// <summary>Returns true if <paramref name="key"/> is currently cached (without altering LRU order).</summary>
    public bool ContainsKey(ImageKey key) => !key.IsNone && _map.ContainsKey(key);

    /// <summary>Explicitly removes and disposes a cached texture by <paramref name="key"/>.</summary>
    public bool Remove(ImageKey key)
    {
        if (key.IsNone || !_map.TryGetValue(key, out var entry)) return false;
        RemoveEntry(entry, countAsEviction: false);
        return true;
    }

    /// <summary>Disposes all cached <see cref="SKImage"/> instances and resets occupancy.</summary>
    public void Clear()
    {
        var cur = _head;
        while (cur is not null)
        {
            cur.Image?.Dispose();
            cur.Image = null;
            var next = cur.Next;
            cur.Prev = null;
            cur.Next = null;
            cur = next;
        }

        _map.Clear();
        _head = null;
        _tail = null;
        _currentBytes = 0L;
    }

    /// <summary>Disposes all cached <see cref="SKImage"/> handles.</summary>
    public void Dispose() => Clear();

    private void EvictToFit(long incomingBytes)
    {
        while (_tail is not null && (_currentBytes + incomingBytes > _maxBytes))
        {
            RemoveEntry(_tail, countAsEviction: true);
        }
    }

    private void RemoveEntry(Entry entry, bool countAsEviction)
    {
        Unlink(entry);
        _map.Remove(entry.Key);
        _currentBytes = Math.Max(0L, _currentBytes - entry.ByteSize);
        entry.Image?.Dispose();
        entry.Image = null;
        if (countAsEviction)
        {
            _evictions++;
        }
    }

    private void InsertAtHead(Entry entry)
    {
        entry.Prev = null;
        entry.Next = _head;
        if (_head is not null)
        {
            _head.Prev = entry;
        }
        else
        {
            _tail = entry;
        }
        _head = entry;
    }

    private void MoveToHead(Entry entry)
    {
        if (ReferenceEquals(_head, entry)) return;
        Unlink(entry);
        InsertAtHead(entry);
    }

    private void Unlink(Entry entry)
    {
        if (entry.Prev is not null)
        {
            entry.Prev.Next = entry.Next;
        }
        else if (ReferenceEquals(_head, entry))
        {
            _head = entry.Next;
        }

        if (entry.Next is not null)
        {
            entry.Next.Prev = entry.Prev;
        }
        else if (ReferenceEquals(_tail, entry))
        {
            _tail = entry.Prev;
        }

        entry.Prev = null;
        entry.Next = null;
    }

    private static SKImage? CreateSkImage(DecodedImage image)
    {
        if (image.Width <= 0 || image.Height <= 0) return null;
        var premul = image.IsPremultiplied ? image : image.ToPremultiplied();
        var info = new SKImageInfo(premul.Width, premul.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var data = SKData.CreateCopy(premul.PixelSpan);
        return SKImage.FromPixels(info, data, premul.Width * 4);
    }
}
