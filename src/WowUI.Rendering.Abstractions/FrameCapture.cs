using System.Buffers.Binary;

namespace WowUI.Rendering.Abstractions;

/// <summary>Pixel memory layout of a captured GPU framebuffer.</summary>
public enum CapturedPixelFormat : byte
{
    /// <summary>32-bit little-endian BGRA (<c>B, G, R, A</c> byte order per pixel).</summary>
    Bgra8888 = 0,

    /// <summary>32-bit little-endian RGBA (<c>R, G, B, A</c> byte order per pixel).</summary>
    Rgba8888 = 1
}

/// <summary>
/// Immutable tightly-packed CPU pixel buffer captured directly from a window's render surface.
/// </summary>
public readonly struct CapturedFrame(
    int width,
    int height,
    CapturedPixelFormat pixelFormat,
    byte[] pixels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public CapturedPixelFormat PixelFormat { get; } = pixelFormat;
    public byte[] Pixels { get; } = pixels;
    /// <summary>True when dimensions are positive and <see cref="Pixels"/> holds at least <c>Width * Height * 4</c> bytes.</summary>
    public bool IsValid =>
        Width > 0
        && Height > 0
        && Pixels is not null
        && (long)Width * Height * 4L <= Pixels.Length;

    /// <summary>Reads the <c>(r, g, b, a)</c> channels at top-left pixel coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public bool TryGetPixelRgba(int x, int y, out byte r, out byte g, out byte b, out byte a)
    {
        if (!IsValid || (uint)x >= (uint)Width || (uint)y >= (uint)Height)
        {
            r = g = b = a = 0;
            return false;
        }

        var idx = (y * Width + x) * 4;
        if (PixelFormat == CapturedPixelFormat.Bgra8888)
        {
            b = Pixels[idx];
            g = Pixels[idx + 1];
            r = Pixels[idx + 2];
            a = Pixels[idx + 3];
        }
        else
        {
            r = Pixels[idx];
            g = Pixels[idx + 1];
            b = Pixels[idx + 2];
            a = Pixels[idx + 3];
        }
        return true;
    }

    /// <summary>Writes this captured frame as a standard 24-bit top-down BMP file (zero GDI dependency, cross-platform).</summary>
    public bool TrySaveBmp24(string filePath, out string? failureReason)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            failureReason = "Output BMP file path is null or empty.";
            return false;
        }

        if (!IsValid)
        {
            failureReason = "Captured frame has invalid dimensions or insufficient pixel data.";
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var stride = ((Width * 3) + 3) & ~3;
            var imageSize = checked(stride * Height);
            var rowBuf = new byte[stride];
            var isBgra = PixelFormat == CapturedPixelFormat.Bgra8888;

            using var fs = File.Create(fullPath);

            // BITMAPFILEHEADER (14 bytes) + BITMAPINFOHEADER (40 bytes, negative height = top-down DIB)
            Span<byte> header = stackalloc byte[54];
            header.Clear();
            header[0] = (byte)'B';
            header[1] = (byte)'M';
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(2, 4), 54 + imageSize);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(10, 4), 54);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(14, 4), 40);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(18, 4), Width);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(22, 4), -Height);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(26, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(28, 2), 24);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(34, 4), imageSize);
            fs.Write(header);

            var src = Pixels;
            for (var y = 0; y < Height; y++)
            {
                var srcRow = y * Width * 4;
                var dstIdx = 0;
                if (isBgra)
                {
                    for (var x = 0; x < Width; x++)
                    {
                        var si = srcRow + x * 4;
                        rowBuf[dstIdx++] = src[si];     // B
                        rowBuf[dstIdx++] = src[si + 1]; // G
                        rowBuf[dstIdx++] = src[si + 2]; // R
                    }
                }
                else
                {
                    for (var x = 0; x < Width; x++)
                    {
                        var si = srcRow + x * 4;
                        rowBuf[dstIdx++] = src[si + 2]; // B
                        rowBuf[dstIdx++] = src[si + 1]; // G
                        rowBuf[dstIdx++] = src[si];     // R
                    }
                }

                while (dstIdx < stride)
                {
                    rowBuf[dstIdx++] = 0;
                }

                fs.Write(rowBuf, 0, stride);
            }

            failureReason = null;
            return true;
        }
        catch (Exception ex)
        {
            failureReason = $"Failed to write BMP file '{filePath}': {ex.Message}";
            return false;
        }
    }

    /// <summary>Writes this captured frame as a 24-bit top-down BMP file.</summary>
    public bool SaveBmp24(string filePath) => TrySaveBmp24(filePath, out _);
}

/// <summary>Outcome of capturing pixels from a render surface or window.</summary>
public readonly struct FrameCaptureResult(
    bool succeeded,
    CapturedFrame frame,
    string? failureReason = null)
{
    public bool Succeeded { get; } = succeeded;
    public CapturedFrame Frame { get; } = frame;
    public string? FailureReason { get; } = failureReason;
    /// <summary>Creates a successful <see cref="FrameCaptureResult"/> carrying <paramref name="frame"/>.</summary>
    public static FrameCaptureResult Success(CapturedFrame frame)
        => frame.IsValid
            ? new(true, frame, null)
            : Failure("Captured frame buffer is invalid or empty.");

    /// <summary>Creates a failed <see cref="FrameCaptureResult"/> with a human-readable diagnostic <paramref name="reason"/>.</summary>
    public static FrameCaptureResult Failure(string reason)
        => new(false, default, string.IsNullOrWhiteSpace(reason) ? "Frame capture failed." : reason);
}
