using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Raster-thread-owned O(1) LRU GPU texture cache uploading premultiplied RGBA8888 <see cref="DecodedImage"/> payloads
/// into <see cref="IGpuDeviceBackend"/> textures under a configurable byte budget (default <c>32 MiB</c>).
/// Mirrors identical LRU eviction and byte-accounting semantics in headless mode.
/// </summary>
internal sealed class GpuTextureCache(long maxBytes = GpuTextureCache.DefaultMaxBytes)
{
    /// <summary>Default GPU texture cache budget (32 MiB).</summary>
    public const long DefaultMaxBytes = 32L * 1024L * 1024L;

    private sealed class Entry
    {
        public ImageKey Key;
        public long ContentId;
        public uint Version;
        public int Width;
        public int Height;
        public long ByteSize;
        public ulong Handle;
        public ulong LastUsedFrameId;
        public Entry? Prev;
        public Entry? Next;
    }

    private readonly Dictionary<ImageKey, Entry> _map = [];
    private Entry? _head;
    private Entry? _tail;
    private ulong _nextFrameId;
    private ulong _activeFrameId;

    public int Count => _map.Count;
    public long CurrentBytes { get; private set; }
    public long MaxBytes { get; private set; } = Math.Max(0L, maxBytes);
    public long Hits { get; private set; }
    public long Misses { get; private set; }
    public long Evictions { get; private set; }
    public long Uploads { get; private set; }

    /// <summary>
    /// Marks the start of a frame compilation pass so textures referenced by earlier batches in the same frame
    /// are pinned against mid-frame LRU eviction before <see cref="IGpuDeviceBackend.RenderAndPresent"/> executes.
    /// </summary>
    public void BeginFrame()
    {
        if (++_nextFrameId == 0UL)
        {
            _nextFrameId = 1UL;
        }
        _activeFrameId = _nextFrameId;
    }

    /// <summary>Ends the active frame compilation pass, releasing same-frame eviction pins for subsequent maintenance calls.</summary>
    public void EndFrame() => _activeFrameId = 0UL;

    /// <summary>Updates the byte budget and immediately evicts least-recently-used textures until occupancy fits within budget.</summary>
    public void SetMaxBytes(IGpuDeviceBackend? device, long maxBytes)
    {
        MaxBytes = Math.Max(0L, maxBytes);
        EvictToFit(device, 0L);
    }

    /// <summary>
    /// Looks up a cached texture handle for <paramref name="key"/> + <paramref name="version"/>, or uploads <paramref name="image"/>
    /// into <paramref name="device"/> (when non-null), evicting LRU entries as needed to stay within <see cref="MaxBytes"/>.
    /// If the image itself exceeds <see cref="MaxBytes"/>, returns a transient texture handle with <paramref name="isTransient"/> set
    /// so the caller releases it after frame presentation completes.
    /// </summary>
    public ulong GetOrUpload(
        IGpuDeviceBackend? device,
        ImageKey key,
        uint version,
        DecodedImage image,
        out bool isTransient)
    {
        isTransient = false;
        var requiresLiveHandle = device is { IsLiveHardware: true };

        if (!key.IsNone && _map.TryGetValue(key, out var existing))
        {
            if (existing.ContentId == image.ContentId
                && existing.Version == version
                && existing.Width == image.Width
                && existing.Height == image.Height
                && (!requiresLiveHandle || existing.Handle != 0UL))
            {
                Hits++;
                if (_activeFrameId != 0UL)
                {
                    existing.LastUsedFrameId = _activeFrameId;
                }
                MoveToHead(existing);
                return existing.Handle;
            }

            if (_activeFrameId != 0UL && existing.LastUsedFrameId == _activeFrameId && existing.Handle != 0UL)
            {
                // Preserve the in-flight GPU texture handle already referenced earlier in this frame; upload replacement transiently.
                var replacement = device is not null ? UploadToDevice(device, image) : 0UL;
                if (replacement != 0UL)
                {
                    Uploads++;
                    isTransient = true;
                }
                return replacement;
            }

            if (existing.Width == image.Width && existing.Height == image.Height)
            {
                // Same dimensions and not pinned earlier in this frame: update GPU texture pixels in-place
                // (glTexSubImage2D / ID3D11DeviceContext::UpdateSubresource / MTLTexture::replaceRegion) with zero allocations.
                var updatedHandle = device is not null
                    ? device.UploadTexture(existing.Handle, image.Width, image.Height, image.PixelSpan)
                    : existing.Handle;
                if (!requiresLiveHandle || updatedHandle != 0UL)
                {
                    Uploads++;
                    existing.Handle = updatedHandle;
                    existing.ContentId = image.ContentId;
                    existing.Version = version;
                    if (_activeFrameId != 0UL)
                    {
                        existing.LastUsedFrameId = _activeFrameId;
                    }
                    MoveToHead(existing);
                    return updatedHandle;
                }
            }

            RemoveEntry(device, existing, countAsEviction: false);
        }

        Misses++;
        var byteSize = image.ByteSize;

        if (MaxBytes == 0L || byteSize > MaxBytes)
        {
            if (MaxBytes == 0L)
            {
                EvictToFit(device, 0L);
            }
            if (device is null)
            {
                return 0UL;
            }

            var transient = UploadToDevice(device, image);
            if (transient != 0UL)
            {
                Uploads++;
                isTransient = true;
            }
            return transient;
        }

        if (!key.IsNone)
        {
            EvictToFit(device, byteSize);
            if (CurrentBytes + byteSize > MaxBytes)
            {
                // Remaining resident entries are all pinned by earlier batches in the current frame;
                // upload overflow texture transiently so earlier batches stay valid through RenderAndPresent.
                if (device is null)
                {
                    return 0UL;
                }

                var overflow = UploadToDevice(device, image);
                if (overflow != 0UL)
                {
                    Uploads++;
                    isTransient = true;
                }
                return overflow;
            }
        }

        var handle = 0UL;
        if (device is not null)
        {
            handle = UploadToDevice(device, image);
            if (requiresLiveHandle && handle == 0UL)
            {
                return 0UL;
            }
        }

        Uploads++;
        var entry = new Entry
        {
            Key = key,
            ContentId = image.ContentId,
            Version = version,
            Width = image.Width,
            Height = image.Height,
            ByteSize = byteSize,
            Handle = handle,
            LastUsedFrameId = _activeFrameId
        };

        if (!key.IsNone)
        {
            _map[key] = entry;
            InsertAtHead(entry);
            CurrentBytes += byteSize;
        }
        else if (handle != 0UL)
        {
            isTransient = true;
        }

        return handle;
    }

    /// <summary>
    /// Looks up or uploads a procedurally rasterized premultiplied RGBA8888 texture (e.g. an oversized vector chart mask)
    /// keyed by a deterministic synthetic <see cref="ImageKey"/> without constructing a temporary <see cref="DecodedImage"/> on cache hits.
    /// </summary>
    public bool TryGetResident(ImageKey key, bool requireLiveHandle, out ulong textureHandle, out int width, out int height)
    {
        if (!key.IsNone
            && _map.TryGetValue(key, out var existing)
            && existing.Width > 0
            && existing.Height > 0
            && (!requireLiveHandle || existing.Handle != 0UL))
        {
            Hits++;
            if (_activeFrameId != 0UL)
            {
                existing.LastUsedFrameId = _activeFrameId;
            }
            MoveToHead(existing);
            textureHandle = existing.Handle;
            width = existing.Width;
            height = existing.Height;
            return true;
        }

        textureHandle = 0UL;
        width = 0;
        height = 0;
        return false;
    }

    /// <summary>Inserts an already-premultiplied RGBA8888 buffer under a synthetic <paramref name="key"/> with LRU budgeting.</summary>
    public ulong UploadRawPremultiplied(
        IGpuDeviceBackend? device,
        ImageKey key,
        int width,
        int height,
        ReadOnlySpan<byte> premultipliedRgba8888,
        out bool isTransient)
    {
        isTransient = false;
        if (width <= 0 || height <= 0 || premultipliedRgba8888.Length < width * height * 4)
        {
            return 0UL;
        }

        if (!key.IsNone && _map.TryGetValue(key, out var existing))
        {
            if (_activeFrameId != 0UL && existing.LastUsedFrameId == _activeFrameId && existing.Handle != 0UL)
            {
                var replacement = device?.UploadTexture(0UL, width, height, premultipliedRgba8888) ?? 0UL;
                if (replacement != 0UL)
                {
                    Uploads++;
                    isTransient = true;
                }
                return replacement;
            }

            RemoveEntry(device, existing, countAsEviction: false);
        }

        Misses++;
        var byteSize = (long)width * height * 4L;
        var requiresLiveHandle = device is { IsLiveHardware: true };

        if (MaxBytes == 0L || byteSize > MaxBytes)
        {
            if (MaxBytes == 0L)
            {
                EvictToFit(device, 0L);
            }
            if (device is null)
            {
                return 0UL;
            }

            var transient = device.UploadTexture(0UL, width, height, premultipliedRgba8888);
            if (transient != 0UL)
            {
                Uploads++;
                isTransient = true;
            }
            return transient;
        }

        if (!key.IsNone)
        {
            EvictToFit(device, byteSize);
            if (CurrentBytes + byteSize > MaxBytes)
            {
                if (device is null)
                {
                    return 0UL;
                }

                var overflow = device.UploadTexture(0UL, width, height, premultipliedRgba8888);
                if (overflow != 0UL)
                {
                    Uploads++;
                    isTransient = true;
                }
                return overflow;
            }
        }

        var handle = 0UL;
        if (device is not null)
        {
            handle = device.UploadTexture(0UL, width, height, premultipliedRgba8888);
            if (requiresLiveHandle && handle == 0UL)
            {
                return 0UL;
            }
        }

        Uploads++;
        if (!key.IsNone)
        {
            var entry = new Entry
            {
                Key = key,
                ContentId = -1L,
                Version = 1u,
                Width = width,
                Height = height,
                ByteSize = byteSize,
                Handle = handle,
                LastUsedFrameId = _activeFrameId
            };
            _map[key] = entry;
            InsertAtHead(entry);
            CurrentBytes += byteSize;
        }
        else if (handle != 0UL)
        {
            isTransient = true;
        }

        return handle;
    }

    public bool ContainsKey(ImageKey key) => !key.IsNone && _map.ContainsKey(key);

    public bool Remove(IGpuDeviceBackend? device, ImageKey key)
    {
        if (key.IsNone || !_map.TryGetValue(key, out var entry)) return false;
        RemoveEntry(device, entry, countAsEviction: false);
        return true;
    }

    /// <summary>Releases all live GPU texture handles on <paramref name="device"/> and resets LRU occupancy.</summary>
    public void Clear(IGpuDeviceBackend? device)
    {
        var cur = _head;
        while (cur is not null)
        {
            if (cur.Handle != 0UL)
            {
                device?.ReleaseTexture(cur.Handle);
                cur.Handle = 0UL;
            }
            var next = cur.Next;
            cur.Prev = null;
            cur.Next = null;
            cur = next;
        }

        _map.Clear();
        _head = null;
        _tail = null;
        CurrentBytes = 0L;
    }

    private void EvictToFit(IGpuDeviceBackend? device, long incomingBytes)
    {
        var cur = _tail;
        while (cur is not null && (CurrentBytes + incomingBytes > MaxBytes))
        {
            var prev = cur.Prev;
            if (_activeFrameId == 0UL || cur.LastUsedFrameId != _activeFrameId)
            {
                RemoveEntry(device, cur, countAsEviction: true);
            }
            cur = prev;
        }
    }

    private void RemoveEntry(IGpuDeviceBackend? device, Entry entry, bool countAsEviction)
    {
        Unlink(entry);
        _map.Remove(entry.Key);
        CurrentBytes = Math.Max(0L, CurrentBytes - entry.ByteSize);
        if (entry.Handle != 0UL)
        {
            device?.ReleaseTexture(entry.Handle);
            entry.Handle = 0UL;
        }
        if (countAsEviction)
        {
            Evictions++;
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

    private static ulong UploadToDevice(IGpuDeviceBackend device, DecodedImage image)
    {
        var premul = image.IsPremultiplied ? image : image.ToPremultiplied();
        return device.UploadTexture(0UL, premul.Width, premul.Height, premul.PixelSpan);
    }
}
