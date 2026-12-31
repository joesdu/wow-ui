using System.Buffers.Binary;
using System.IO.Compression;

namespace WowUI.Rendering.Abstractions;

/// <summary>
/// Triple-buffered, tear-free, steady-state zero-allocation RGBA8888 video frame buffer feeding
/// <see cref="ImageSourceRegistry"/> and hardware GPU texture caches via in-place texture uploads.
/// Designed for 30–60 fps live camera viewfinders and procedural real-time textures under <c>DualThreadPipelined</c> rendering.
/// </summary>
public sealed class VideoFrameBuffer
{
    private const ulong DynamicVideoKeyNamespace = 0xFFFE_0000_0000_0000UL;
    private static ulong s_nextStreamId;

    private readonly Lock _sync = new();
    private readonly DecodedImage?[] _slots = new DecodedImage?[3];
    private int _committedIndex = -1;
    private int _inFlightReadIndex = -1;
    private int _activeWriteIndex = -1;
    private long _frameSequence;
    private long _lastSyncedSequence;

    /// <summary>Creates a new triple-buffered video frame buffer with a unique, collision-free <see cref="ImageKey"/>.</summary>
    public VideoFrameBuffer(ImageKey? explicitKey = null)
    {
        if (explicitKey is { IsNone: false } key)
        {
            Key = key;
        }
        else
        {
            var id = Interlocked.Increment(ref s_nextStreamId);
            Key = new ImageKey(DynamicVideoKeyNamespace | (id & 0x0000_FFFF_FFFF_FFFFUL));
        }
    }

    /// <summary>Stable <see cref="ImageKey"/> identifying this video stream across <see cref="ImageSourceRegistry"/> and GPU caches.</summary>
    public ImageKey Key { get; }

    /// <summary>Monotonic 1-based counter of frames committed to this buffer (<c>0</c> before the first frame).</summary>
    public long FrameSequence => Volatile.Read(ref _frameSequence);

    /// <summary>Pixel width of the most recently committed frame (<c>0</c> before the first frame).</summary>
    public int Width { get; private set; }

    /// <summary>Pixel height of the most recently committed frame (<c>0</c> before the first frame).</summary>
    public int Height { get; private set; }

    /// <summary>True once at least one video frame has been committed.</summary>
    public bool HasFrame => FrameSequence > 0L;

    /// <summary>
    /// Acquires a writable premultiplied RGBA8888 pixel span (<c>width * height * 4</c> bytes) from an idle back-buffer slot
    /// that is neither the latest committed frame nor the most recently synced raster slot.
    /// Must be paired with <see cref="CommitWrite"/> or <see cref="CancelWrite"/>.
    /// Allocates zero managed bytes in steady state once the 3 slots match <paramref name="width"/> x <paramref name="height"/>.
    /// </summary>
    public Span<byte> AcquireWriteSpan(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        DecodedImage slotImage;
        lock (_sync)
        {
            if (_activeWriteIndex >= 0)
            {
                throw new InvalidOperationException("A video frame write is already in progress on this VideoFrameBuffer.");
            }

            var candidate = SelectWriteSlotLocked();
            var existing = _slots[candidate];
            if (existing is null || existing.Width != width || existing.Height != height)
            {
                var buf = new byte[checked(width * height * 4)];
                existing = DecodedImage.CreateFromOwnedBuffer(width, height, buf, isPremultiplied: true);
                _slots[candidate] = existing;
            }

            _activeWriteIndex = candidate;
            slotImage = existing;
        }

        return slotImage.MutableVideoSlotPixels;
    }

    /// <summary>Publishes the active back-buffer write slot as the newest committed frame and returns the new <see cref="FrameSequence"/>.</summary>
    public long CommitWrite()
    {
        lock (_sync)
        {
            var idx = _activeWriteIndex;
            if (idx < 0 || _slots[idx] is not { } slot)
            {
                throw new InvalidOperationException("CommitWrite called without an active AcquireWriteSpan.");
            }

            _activeWriteIndex = -1;
            _ = slot.AdvanceVideoSlotContentId();
            _committedIndex = idx;
            Width = slot.Width;
            Height = slot.Height;
            return Interlocked.Increment(ref _frameSequence);
        }
    }

    /// <summary>Aborts an active write started with <see cref="AcquireWriteSpan"/> without publishing a frame.</summary>
    public void CancelWrite()
    {
        lock (_sync)
        {
            _activeWriteIndex = -1;
        }
    }

    /// <summary>Copies an already-premultiplied RGBA8888 frame into the back-buffer slot and commits it with zero steady-state allocations.</summary>
    public long PublishPremultipliedRgba(int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
    {
        var expected = checked(width * height * 4);
        if (premultipliedRgba8888.Length < expected)
        {
            throw new ArgumentException($"Expected at least {expected} bytes for {width}x{height} RGBA8888 frame.", nameof(premultipliedRgba8888));
        }

        var dst = AcquireWriteSpan(width, height);
        try
        {
            premultipliedRgba8888[..expected].CopyTo(dst);
            return CommitWrite();
        }
        catch
        {
            CancelWrite();
            throw;
        }
    }

    /// <summary>
    /// Converts a <c>BGRA8888</c> hardware pixel buffer (such as iOS <c>CVPixelBuffer</c> <c>kCVPixelFormatType_32BGRA</c>)
    /// with arbitrary <paramref name="srcRowStrideBytes"/> and optional horizontal front-camera mirroring directly into the back-buffer slot.
    /// </summary>
    public long PublishBgra8888(
        int width,
        int height,
        ReadOnlySpan<byte> bgra8888,
        int srcRowStrideBytes,
        bool mirrorHorizontal = false,
        bool isSourcePremultiplied = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var minStride = width * 4;
        ArgumentOutOfRangeException.ThrowIfLessThan(srcRowStrideBytes, minStride);
        if (bgra8888.Length < ((height - 1) * srcRowStrideBytes) + minStride)
        {
            throw new ArgumentException("Source BGRA buffer is smaller than height * stride.", nameof(bgra8888));
        }

        var dst = AcquireWriteSpan(width, height);
        try
        {
            for (var y = 0; y < height; y++)
            {
                var srcRow = bgra8888.Slice(y * srcRowStrideBytes, minStride);
                var dstRow = dst.Slice(y * minStride, minStride);

                if (!mirrorHorizontal)
                {
                    for (var x = 0; x < minStride; x += 4)
                    {
                        var b = srcRow[x];
                        var g = srcRow[x + 1];
                        var r = srcRow[x + 2];
                        var a = srcRow[x + 3];
                        if (!isSourcePremultiplied && a < 255)
                        {
                            r = (byte)(((r * a) + 127) / 255);
                            g = (byte)(((g * a) + 127) / 255);
                            b = (byte)(((b * a) + 127) / 255);
                        }
                        dstRow[x] = r;
                        dstRow[x + 1] = g;
                        dstRow[x + 2] = b;
                        dstRow[x + 3] = a;
                    }
                }
                else
                {
                    for (var px = 0; px < width; px++)
                    {
                        var sIdx = (width - 1 - px) * 4;
                        var dIdx = px * 4;
                        var b = srcRow[sIdx];
                        var g = srcRow[sIdx + 1];
                        var r = srcRow[sIdx + 2];
                        var a = srcRow[sIdx + 3];
                        if (!isSourcePremultiplied && a < 255)
                        {
                            r = (byte)(((r * a) + 127) / 255);
                            g = (byte)(((g * a) + 127) / 255);
                            b = (byte)(((b * a) + 127) / 255);
                        }
                        dstRow[dIdx] = r;
                        dstRow[dIdx + 1] = g;
                        dstRow[dIdx + 2] = b;
                        dstRow[dIdx + 3] = a;
                    }
                }
            }

            return CommitWrite();
        }
        catch
        {
            CancelWrite();
            throw;
        }
    }

    /// <summary>
    /// Converts an Android <c>YUV_420_888</c> 3-plane camera frame (arbitrary <c>rowStride</c>, <c>uvPixelStride</c> 1 or 2,
    /// <c>0/90/180/270</c> sensor rotation, and optional front-camera horizontal mirror) directly into upright premultiplied RGBA8888
    /// in a single zero-allocation pass.
    /// </summary>
    public long PublishYuv420(
        int srcWidth,
        int srcHeight,
        ReadOnlySpan<byte> yPlane,
        int yRowStride,
        ReadOnlySpan<byte> uPlane,
        int uRowStride,
        int uvPixelStride,
        ReadOnlySpan<byte> vPlane,
        int vRowStride,
        int rotationDegrees = 0,
        bool mirrorHorizontal = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(uvPixelStride);

        var normRot = ((rotationDegrees % 360) + 360) % 360;
        var swapAxes = normRot is 90 or 270;
        var outWidth = swapAxes ? srcHeight : srcWidth;
        var outHeight = swapAxes ? srcWidth : srcHeight;

        var dst = AcquireWriteSpan(outWidth, outHeight);
        try
        {
            ConvertYuv420ToRgbaCore(
                srcWidth,
                srcHeight,
                yPlane,
                yRowStride,
                uPlane,
                uRowStride,
                uvPixelStride,
                vPlane,
                vRowStride,
                normRot,
                mirrorHorizontal,
                dst,
                outWidth,
                outHeight);
            return CommitWrite();
        }
        catch
        {
            CancelWrite();
            throw;
        }
    }

    /// <summary>
    /// Peeks the latest committed frame's read-only RGBA8888 span without copying, invoking <paramref name="reader"/> under a short lock.
    /// Returns <see langword="false"/> if no frame has been committed yet.
    /// </summary>
    public bool TryInspectLatestFrame<TState>(TState state, Action<TState, int, int, ReadOnlySpan<byte>> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        DecodedImage? latest;
        lock (_sync)
        {
            latest = _committedIndex >= 0 ? _slots[_committedIndex] : null;
        }

        if (latest is null)
        {
            return false;
        }

        reader(state, latest.Width, latest.Height, latest.Rgba8888Pixels);
        return true;
    }

    /// <summary>
    /// Registers the latest committed frame into <paramref name="registry"/> under <see cref="Key"/> if a newer frame
    /// has arrived since the last sync. Steady-state cost: zero heap allocations.
    /// </summary>
    public bool SyncToRegistry(ImageSourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        DecodedImage? toRegister;
        long seq;
        lock (_sync)
        {
            seq = Volatile.Read(ref _frameSequence);
            if (seq == 0L || _committedIndex < 0)
            {
                return false;
            }

            var alreadyRegistered = registry.TryPeek(Key, out _, out _);
            if (seq == _lastSyncedSequence && alreadyRegistered)
            {
                return false;
            }

            _inFlightReadIndex = _committedIndex;
            _lastSyncedSequence = seq;
            toRegister = _slots[_committedIndex];
        }

        if (toRegister is null)
        {
            return false;
        }

        _ = registry.Register(Key, toRegister);
        return true;
    }

    /// <summary>Creates an independent, immutable snapshot copy of the most recently committed frame (or <see langword="null"/> if none).</summary>
    public DecodedImage? CloneLatestSnapshot()
    {
        lock (_sync)
        {
            if (_committedIndex < 0 || _slots[_committedIndex] is not { } latest)
            {
                return null;
            }

            return new DecodedImage(latest.Width, latest.Height, latest.Rgba8888Pixels, isPremultiplied: latest.IsPremultiplied);
        }
    }

    /// <summary>Removes <see cref="Key"/> from <paramref name="registry"/> when unmounting a video preview node.</summary>
    public void DetachFromRegistry(ImageSourceRegistry? registry)
    {
        _ = registry?.Unregister(Key);
        lock (_sync)
        {
            _inFlightReadIndex = -1;
            _lastSyncedSequence = 0L;
        }
    }

    private int SelectWriteSlotLocked()
    {
        for (var i = 0; i < 3; i++)
        {
            if (i != _committedIndex && i != _inFlightReadIndex)
            {
                return i;
            }
        }

        for (var i = 0; i < 3; i++)
        {
            if (i != _committedIndex)
            {
                return i;
            }
        }

        return 0;
    }

    private static void ConvertYuv420ToRgbaCore(
        int srcW,
        int srcH,
        ReadOnlySpan<byte> yPlane,
        int yStride,
        ReadOnlySpan<byte> uPlane,
        int uStride,
        int uvPixelStride,
        ReadOnlySpan<byte> vPlane,
        int vStride,
        int rotationDegrees,
        bool mirrorHorizontal,
        Span<byte> dstRgba,
        int outW,
        int outH)
    {
        var dstIdx = 0;
        for (var oy = 0; oy < outH; oy++)
        {
            for (var ox = 0; ox < outW; ox++)
            {
                var mx = mirrorHorizontal ? (outW - 1 - ox) : ox;
                int sx;
                int sy;
                switch (rotationDegrees)
                {
                    case 90:
                        sx = oy;
                        sy = srcH - 1 - mx;
                        break;
                    case 180:
                        sx = srcW - 1 - mx;
                        sy = srcH - 1 - oy;
                        break;
                    case 270:
                        sx = srcW - 1 - oy;
                        sy = mx;
                        break;
                    default:
                        sx = mx;
                        sy = oy;
                        break;
                }

                var yOffset = (sy * yStride) + sx;
                var uvOffsetU = ((sy >> 1) * uStride) + ((sx >> 1) * uvPixelStride);
                var uvOffsetV = ((sy >> 1) * vStride) + ((sx >> 1) * uvPixelStride);

                var yVal = yOffset < yPlane.Length ? yPlane[yOffset] : 16;
                var uVal = uvOffsetU < uPlane.Length ? uPlane[uvOffsetU] : 128;
                var vVal = uvOffsetV < vPlane.Length ? vPlane[uvOffsetV] : 128;

                // ITU-R BT.601 full/video integer approximation
                var c = yVal - 16;
                if (c < 0) c = 0;
                var d = uVal - 128;
                var e = vVal - 128;

                var r = ((298 * c) + (409 * e) + 128) >> 8;
                var g = ((298 * c) - (100 * d) - (208 * e) + 128) >> 8;
                var b = ((298 * c) + (516 * d) + 128) >> 8;

                dstRgba[dstIdx] = (byte)Math.Clamp(r, 0, 255);
                dstRgba[dstIdx + 1] = (byte)Math.Clamp(g, 0, 255);
                dstRgba[dstIdx + 2] = (byte)Math.Clamp(b, 0, 255);
                dstRgba[dstIdx + 3] = 255;
                dstIdx += 4;
            }
        }
    }
}

/// <summary>
/// Minimal zero-dependency, Native AOT compatible RGBA8888 PNG encoder built purely on BCL <see cref="ZLibStream"/>.
/// Used for persisting live camera frame captures and offscreen Live Activity App Group raster snapshots.
/// </summary>
public static class PngImageEncoder
{
    private static readonly uint[] s_crcTable = BuildCrc32Table();

    /// <summary>Encodes <paramref name="image"/> into a standard 8-bit straight-alpha RGBA PNG byte array.</summary>
    public static byte[] EncodeToBytes(DecodedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        using var ms = new MemoryStream(Math.Max(256, (image.Width * image.Height) + 128));
        EncodeToStream(image, ms);
        return ms.ToArray();
    }

    /// <summary>Encodes <paramref name="image"/> and writes it atomically to <paramref name="filePath"/>.</summary>
    public static void SaveToFile(DecodedImage image, string filePath)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = string.Concat(filePath, ".tmp");
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            EncodeToStream(image, fs);
        }
        File.Move(tempPath, filePath, overwrite: true);
    }

    /// <summary>Writes a valid RGBA8 PNG stream for <paramref name="image"/> into <paramref name="destination"/>.</summary>
    public static void EncodeToStream(DecodedImage image, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(destination);

        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        destination.Write(signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[..4], (uint)image.Width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.Slice(4, 4), (uint)image.Height);
        ihdr[8] = 8;  // 8 bits per channel
        ihdr[9] = 6;  // Color type 6: Truecolor with alpha (RGBA)
        ihdr[10] = 0; // Deflate compression
        ihdr[11] = 0; // Adaptive filtering
        ihdr[12] = 0; // No interlace
        WriteChunk(destination, "IHDR"u8, ihdr);

        using var idatBuffer = new MemoryStream();
        using (var zlib = new ZLibStream(idatBuffer, CompressionLevel.Fastest, leaveOpen: true))
        {
            var src = image.Rgba8888Pixels;
            var rowBytes = image.Width * 4;
            var unpremulRow = image.IsPremultiplied ? new byte[rowBytes] : null;

            for (var y = 0; y < image.Height; y++)
            {
                zlib.WriteByte(0); // Filter type 0 (None)
                var rowSpan = src.Slice(y * rowBytes, rowBytes);
                if (unpremulRow is null)
                {
                    zlib.Write(rowSpan);
                }
                else
                {
                    UnpremultiplyRow(rowSpan, unpremulRow);
                    zlib.Write(unpremulRow);
                }
            }
        }

        WriteChunk(destination, "IDAT"u8, idatBuffer.GetBuffer().AsSpan(0, (int)idatBuffer.Length));
        WriteChunk(destination, "IEND"u8, []);
    }

    private static void UnpremultiplyRow(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        for (var i = 0; i < src.Length; i += 4)
        {
            var a = src[i + 3];
            if (a is 0 or 255)
            {
                dst[i] = src[i];
                dst[i + 1] = src[i + 1];
                dst[i + 2] = src[i + 2];
                dst[i + 3] = a;
            }
            else
            {
                dst[i] = (byte)Math.Min(255, ((src[i] * 255) + (a >> 1)) / a);
                dst[i + 1] = (byte)Math.Min(255, ((src[i + 1] * 255) + (a >> 1)) / a);
                dst[i + 2] = (byte)Math.Min(255, ((src[i + 2] * 255) + (a >> 1)) / a);
                dst[i + 3] = a;
            }
        }
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> payload)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header[..4], (uint)payload.Length);
        chunkType[..4].CopyTo(header.Slice(4, 4));
        stream.Write(header);
        if (!payload.IsEmpty)
        {
            stream.Write(payload);
        }

        var crc = 0xFFFF_FFFFu;
        crc = UpdateCrc32(crc, chunkType[..4]);
        crc = UpdateCrc32(crc, payload);
        crc ^= 0xFFFF_FFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
    {
        var table = s_crcTable;
        for (var i = 0; i < data.Length; i++)
        {
            crc = table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256u; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1u) != 0u ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[n] = c;
        }
        return table;
    }
}
