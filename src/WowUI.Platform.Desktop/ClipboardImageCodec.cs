using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Png;
using WowUI.Platform.Abstractions;
using SdcbPixelFormat = Sdcb.SimdCodecs.Abstractions.PixelFormat;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Lean, pure-managed, Native AOT-safe PNG encoder (via BCL <see cref="ZLibStream"/>) and PNG decoder
/// (using <see cref="PngImageDecoder"/> directly without rooting unused JPEG/WebP/GIF/QOI codecs).
/// </summary>
public static class ClipboardPngCodec
{
    /// <summary>Maximum allowed image dimension (width or height in pixels) when decoding untrusted clipboard buffers.</summary>
    public const int MaxImageDimension = 32_768;

    /// <summary>Maximum allowed uncompressed RGBA8888 pixel buffer size (256 MiB).</summary>
    public const long MaxDecodedPixelBytes = 256L * 1024L * 1024L;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly DecodeOptions PngDecodeOptions = new() { ApplyOrientation = true };
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    /// <summary>Validates that <paramref name="data"/> starts with a valid PNG signature and IHDR chunk with positive dimensions.</summary>
    public static bool TryValidatePngHeader(ReadOnlySpan<byte> data, out int width, out int height)
    {
        if (ClipboardImage.TryProbeDimensions(data, out width, out height, out var format)
            && format == ClipboardImageFormat.Png
            && width <= MaxImageDimension
            && height <= MaxImageDimension
            && (long)width * height * 4L <= MaxDecodedPixelBytes)
        {
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    /// <summary>
    /// Walks PNG chunks from offset 8 to the terminating <c>IEND</c> chunk and returns the exact PNG byte length,
    /// or <c>-1</c> if the stream is not a complete PNG (useful for stripping Win32 <c>GlobalSize</c> heap padding).
    /// </summary>
    public static int FindPngExactByteLength(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || ClipboardImage.DetectFormat(data) != ClipboardImageFormat.Png)
        {
            return -1;
        }

        var offset = 8;
        while (offset + 12 <= data.Length)
        {
            var chunkLen = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
            if (chunkLen > (uint)(data.Length - offset - 12))
            {
                return -1;
            }

            var isIend = data[offset + 4] == (byte)'I'
                && data[offset + 5] == (byte)'E'
                && data[offset + 6] == (byte)'N'
                && data[offset + 7] == (byte)'D';

            offset += 12 + (int)chunkLen;
            if (isIend)
            {
                return offset;
            }
        }

        return -1;
    }

    /// <summary>
    /// Trims any trailing bytes past the PNG <c>IEND</c> chunk (such as Win32 <c>GlobalSize</c> heap alignment slack).
    /// Returns the original array unchanged when already exact or when <c>IEND</c> is not found.
    /// </summary>
    public static byte[] TrimTrailingBytesAfterIend(byte[] pngBytes)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        var exactLen = FindPngExactByteLength(pngBytes);
        if (exactLen > 0 && exactLen < pngBytes.Length)
        {
            return pngBytes.AsSpan(0, exactLen).ToArray();
        }
        return pngBytes;
    }

    /// <summary>
    /// Encodes straight-alpha tightly packed RGBA8888 pixels into a standard RFC 2083 8-bit RGBA PNG byte stream
    /// (signature + IHDR + zlib-compressed IDAT + IEND with IEEE 802.3 CRC32 checksums).
    /// </summary>
    public static byte[] EncodeRgbaToPng(ReadOnlySpan<byte> rgba8888, int width, int height)
    {
        if (width <= 0 || width > MaxImageDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"Image width must be between 1 and {MaxImageDimension}.");
        }

        if (height <= 0 || height > MaxImageDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(height), $"Image height must be between 1 and {MaxImageDimension}.");
        }

        var expectedBytes = (long)width * height * 4L;
        if (expectedBytes > MaxDecodedPixelBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Image exceeds maximum supported clipboard pixel budget.");
        }

        if (rgba8888.Length != expectedBytes)
        {
            throw new ArgumentException(
                $"Expected {expectedBytes} RGBA8888 bytes for {width}x{height} image, got {rgba8888.Length}.",
                nameof(rgba8888));
        }

        var rowBytes = width * 4;
        var filteredRowLen = rowBytes + 1;
        var rentedRow = ArrayPool<byte>.Shared.Rent(filteredRowLen);
        byte[] compressedIdat;
        try
        {
            using var compressedStream = new MemoryStream(Math.Min(Math.Max(256, rgba8888.Length / 2), 4 * 1024 * 1024));
            using (var zlib = new ZLibStream(compressedStream, CompressionLevel.Fastest, leaveOpen: true))
            {
                rentedRow[0] = 0; // PNG filter type 0 (None)
                for (var y = 0; y < height; y++)
                {
                    rgba8888.Slice(y * rowBytes, rowBytes).CopyTo(rentedRow.AsSpan(1, rowBytes));
                    zlib.Write(rentedRow, 0, filteredRowLen);
                }
            }

            compressedIdat = compressedStream.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rentedRow);
        }

        // Total size: 8 (sig) + (12 + 13) IHDR + (12 + idatLen) IDAT + 12 IEND
        var totalLength = checked(8 + 25 + 12 + compressedIdat.Length + 12);
        var output = new byte[totalLength];
        var span = output.AsSpan();
        PngSignature.CopyTo(span);
        var pos = 8;

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), height);
        ihdr[8] = 8;  // Bit depth: 8 bits per channel
        ihdr[9] = 6;  // Color type: 6 (Truecolor with alpha: RGBA)
        ihdr[10] = 0; // Compression method: deflate/inflate
        ihdr[11] = 0; // Filter method: adaptive
        ihdr[12] = 0; // Interlace method: none
        pos += WriteChunk(span[pos..], "IHDR"u8, ihdr);
        pos += WriteChunk(span[pos..], "IDAT"u8, compressedIdat);
        _ = WriteChunk(span[pos..], "IEND"u8, ReadOnlySpan<byte>.Empty);
        return output;
    }

    /// <summary>Decodes a PNG byte stream into straight-alpha RGBA8888 pixels without invoking other codec types.</summary>
    public static bool TryDecodePngToRgba(
        ReadOnlySpan<byte> pngBytes,
        out byte[] rgba8888,
        out int width,
        out int height)
    {
        rgba8888 = Array.Empty<byte>();
        width = 0;
        height = 0;

        if (pngBytes.Length < 24 || !PngImageDecoder.CanDecode(pngBytes))
        {
            return false;
        }

        if (!PngImageDecoder.TryReadInfo(pngBytes, out var info))
        {
            return false;
        }

        var (outW, outH) = PngDecodeOptions.GetOutputSize(in info);
        if (outW <= 0 || outH <= 0 || outW > MaxImageDimension || outH > MaxImageDimension)
        {
            return false;
        }

        var totalBytes = (long)outW * outH * 4L;
        if (totalBytes <= 0L || totalBytes > MaxDecodedPixelBytes || totalBytes > Array.MaxLength)
        {
            return false;
        }

        var pixels = new byte[(int)totalBytes];
        if (!PngImageDecoder.TryDecodeInto(pngBytes, pixels, outW * 4, SdcbPixelFormat.Rgba32, PngDecodeOptions))
        {
            return false;
        }

        rgba8888 = pixels;
        width = outW;
        height = outH;
        return true;
    }

    /// <summary>
    /// Normalizes a <see cref="ClipboardImage"/> to valid PNG bytes (zero re-encoding when already valid PNG;
    /// converts BMP payloads to PNG).
    /// </summary>
    public static bool TryEnsurePngBytes(
        ClipboardImage image,
        out byte[] pngBytes,
        out int width,
        out int height,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(image);
        pngBytes = Array.Empty<byte>();
        width = 0;
        height = 0;
        error = null;

        var data = image.Span;
        var detected = ClipboardImage.DetectFormat(data);

        if (detected == ClipboardImageFormat.Png)
        {
            if (TryValidatePngHeader(data, out width, out height))
            {
                pngBytes = data.ToArray();
                return true;
            }

            error = "Invalid PNG header or unsupported image dimensions.";
            return false;
        }

        if (detected == ClipboardImageFormat.Bmp || image.Format == ClipboardImageFormat.Bmp)
        {
            if (Win32DibCodec.TryDecodeBmpToPng(data, out pngBytes, out width, out height))
            {
                return true;
            }

            error = "Failed to decode BMP clipboard image payload.";
            return false;
        }

        error = $"Unsupported clipboard image format '{image.Format}'; expected PNG or BMP bytes.";
        return false;
    }

    /// <summary>Computes the standard IEEE 802.3 CRC32 checksum used by PNG chunks.</summary>
    internal static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        var table = Crc32Table;
        for (var i = 0; i < data.Length; i++)
        {
            crc = table[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }

    private static int WriteChunk(Span<byte> destination, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination.Slice(0, 4), data.Length);
        chunkType.CopyTo(destination.Slice(4, 4));
        if (!data.IsEmpty)
        {
            data.CopyTo(destination.Slice(8, data.Length));
        }

        var crc = ComputeCrc32(destination.Slice(4, 4 + data.Length));
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(8 + data.Length, 4), crc);
        return 12 + data.Length;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256u; n++)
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

/// <summary>
/// Pure C# Windows DIB (<c>CF_DIB</c>), DIBV5 (<c>CF_DIBV5</c>), and BMP file (<c>BITMAPFILEHEADER</c> + DIB)
/// encoder/decoder supporting 24-bit BGR, 32-bit BGRA / <c>BI_RGB</c> / <c>BI_BITFIELDS</c>, 16-bit RGB555/565,
/// bottom-up and top-down scanlines, alpha preservation, and opaque zero-alpha screenshot normalization.
/// </summary>
public static class Win32DibCodec
{
    /// <summary>Win32 standard clipboard format <c>CF_DIB</c> (8).</summary>
    public const uint CfDib = 8u;

    /// <summary>Win32 standard clipboard format <c>CF_DIBV5</c> (17).</summary>
    public const uint CfDibV5 = 17u;

    /// <summary>Win32 registered clipboard format name for lossless PNG images (<c>"PNG"</c>).</summary>
    public const string PngFormatName = "PNG";

    /// <summary>Alternate Win32 registered clipboard format name for PNG images (<c>"image/png"</c>).</summary>
    public const string ImagePngFormatName = "image/png";

    /// <summary>Uncompressed RGB/BGR DIB compression (<c>BI_RGB</c> = 0).</summary>
    public const uint BiRgb = 0u;

    /// <summary>Bitfield-masked DIB compression (<c>BI_BITFIELDS</c> = 3).</summary>
    public const uint BiBitfields = 3u;

    /// <summary>Bitfield-masked DIB compression with explicit 4th alpha mask (<c>BI_ALPHABITFIELDS</c> = 6).</summary>
    public const uint BiAlphaBitfields = 6u;

    /// <summary>Byte size of Win32 <c>BITMAPFILEHEADER</c> (14 bytes).</summary>
    public const int BitmapFileHeaderSize = 14;

    /// <summary>Byte size of Win32 <c>BITMAPINFOHEADER</c> (40 bytes).</summary>
    public const int BitmapInfoHeaderSize = 40;

    /// <summary>Byte size of Win32 <c>BITMAPV4HEADER</c> (108 bytes).</summary>
    public const int BitmapV4HeaderSize = 108;

    /// <summary>Byte size of Win32 <c>BITMAPV5HEADER</c> (124 bytes).</summary>
    public const int BitmapV5HeaderSize = 124;

    /// <summary>Win32 <c>LCS_sRGB</c> color space identifier (<c>'sRGB'</c> / <c>0x73524742</c>).</summary>
    public const uint LcsSrgb = 0x73524742u;

    /// <summary>Win32 <c>LCS_GM_IMAGES</c> rendering intent (4).</summary>
    public const uint LcsGmImages = 4u;

    /// <summary>
    /// Decodes a Windows <c>CF_DIB</c> or <c>CF_DIBV5</c> memory block into tightly packed straight-alpha RGBA8888 pixels.
    /// Supports 24bpp BGR, 32bpp BGRA (<c>BI_RGB</c>, <c>BI_BITFIELDS</c>, <c>BI_ALPHABITFIELDS</c>), and 16bpp RGB555/565,
    /// both bottom-up (<c>biHeight &gt; 0</c>) and top-down (<c>biHeight &lt; 0</c>). Preserves real alpha when present while
    /// treating all-zero-alpha 32-bit GDI screenshots as opaque (<c>A = 255</c>).
    /// </summary>
    public static bool TryDecodeDibToRgba(
        ReadOnlySpan<byte> dib,
        out byte[] rgba8888,
        out int width,
        out int height,
        int explicitPixelOffset = -1)
    {
        rgba8888 = Array.Empty<byte>();
        width = 0;
        height = 0;

        if (dib.Length < BitmapInfoHeaderSize)
        {
            return false;
        }

        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(0, 4));
        if (headerSize < BitmapInfoHeaderSize || headerSize > (uint)dib.Length)
        {
            return false;
        }

        var w = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(4, 4));
        var rawH = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(8, 4));
        var planes = BinaryPrimitives.ReadUInt16LittleEndian(dib.Slice(12, 2));
        var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib.Slice(14, 2));
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(16, 4));
        var clrUsed = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(32, 4));

        if (w <= 0 || w > ClipboardPngCodec.MaxImageDimension || rawH == 0 || rawH == int.MinValue || planes != 1)
        {
            return false;
        }

        var topDown = rawH < 0;
        var h = topDown ? -rawH : rawH;
        if (h <= 0 || h > ClipboardPngCodec.MaxImageDimension)
        {
            return false;
        }

        if (bitCount != 24 && bitCount != 32 && bitCount != 16)
        {
            return false;
        }

        if (bitCount == 24 && compression != BiRgb)
        {
            return false;
        }

        if (compression != BiRgb && compression != BiBitfields && compression != BiAlphaBitfields)
        {
            return false;
        }

        var totalRgbaBytes = (long)w * h * 4L;
        if (totalRgbaBytes <= 0L || totalRgbaBytes > ClipboardPngCodec.MaxDecodedPixelBytes || totalRgbaBytes > Array.MaxLength)
        {
            return false;
        }

        var rowStride = (((long)w * bitCount + 31L) / 32L) * 4L;
        var pixelDataBytes = rowStride * h;
        if (pixelDataBytes <= 0L || pixelDataBytes > dib.Length)
        {
            return false;
        }

        // Resolve channel bitmasks and extra mask byte count following BITMAPINFOHEADER.
        var rMask = bitCount == 32 ? 0x00FF0000u : 0x00007C00u;
        var gMask = bitCount == 32 ? 0x0000FF00u : 0x000003E0u;
        var bMask = bitCount == 32 ? 0x000000FFu : 0x0000001Fu;
        var aMask = bitCount == 32 ? 0xFF000000u : 0u;
        var readAlpha = bitCount == 32;
        var extraMaskBytes = 0L;

        if (compression == BiBitfields || compression == BiAlphaBitfields)
        {
            if (headerSize == BitmapInfoHeaderSize)
            {
                extraMaskBytes = compression == BiAlphaBitfields ? 16L : 12L;
                if (headerSize + extraMaskBytes > dib.Length)
                {
                    return false;
                }

                rMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(40, 4));
                gMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(44, 4));
                bMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(48, 4));
                aMask = compression == BiAlphaBitfields ? BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(52, 4)) : 0u;
                readAlpha = aMask != 0u;
            }
            else if (headerSize >= 52u)
            {
                rMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(40, 4));
                gMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(44, 4));
                bMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(48, 4));
                aMask = headerSize >= 56u ? BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(52, 4)) : 0u;
                readAlpha = aMask != 0u;
            }
            else
            {
                return false;
            }

            if (rMask == 0u || gMask == 0u || bMask == 0u
                || (rMask & gMask) != 0u || (rMask & bMask) != 0u || (gMask & bMask) != 0u)
            {
                return false;
            }
        }
        else if (bitCount == 32 && headerSize >= 56u)
        {
            // BI_RGB in BITMAPV3/V4/V5: treat 4th byte as candidate alpha and normalize all-zero alpha to opaque.
            var headerAlphaMask = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(52, 4));
            aMask = headerAlphaMask != 0u ? headerAlphaMask : 0xFF000000u;
            readAlpha = true;
        }

        // Compute pixel start offset.
        long pixelOffset;
        if (explicitPixelOffset >= 0)
        {
            pixelOffset = explicitPixelOffset;
            if (pixelOffset < headerSize + extraMaskBytes || pixelOffset + pixelDataBytes > dib.Length)
            {
                return false;
            }
        }
        else
        {
            var colorTableBytes = (long)clrUsed * 4L;
            var baseOffset = (long)headerSize + extraMaskBytes + colorTableBytes;
            if (baseOffset + pixelDataBytes > dib.Length
                && colorTableBytes > 0L
                && (long)headerSize + extraMaskBytes + pixelDataBytes <= dib.Length)
            {
                baseOffset = (long)headerSize + extraMaskBytes;
            }

            // Windows GDI clipboard synthesis occasionally appends 12 duplicate bitfield mask bytes after BITMAPV5HEADER.
            if (headerSize == BitmapV5HeaderSize
                && compression == BiBitfields
                && baseOffset + 12L + pixelDataBytes <= dib.Length)
            {
                var profileData = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(112, 4));
                var m0 = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice((int)baseOffset, 4));
                var m1 = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice((int)baseOffset + 4, 4));
                var m2 = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice((int)baseOffset + 8, 4));
                if (m0 == rMask && m1 == gMask && m2 == bMask
                    && (profileData == 0u || profileData >= baseOffset + 12L + pixelDataBytes))
                {
                    baseOffset += 12L;
                }
            }

            if (baseOffset < 0L || baseOffset + pixelDataBytes > dib.Length)
            {
                return false;
            }

            pixelOffset = baseOffset;
        }

        var pixels = new byte[(int)totalRgbaBytes];
        var dstRowBytes = w * 4;
        var anyNonZeroAlpha = false;

        if (bitCount == 24)
        {
            for (var srcY = 0; srcY < h; srcY++)
            {
                var dstY = topDown ? srcY : (h - 1 - srcY);
                var srcRow = dib.Slice((int)(pixelOffset + srcY * rowStride), (int)rowStride);
                var dstRow = pixels.AsSpan(dstY * dstRowBytes, dstRowBytes);
                for (var x = 0; x < w; x++)
                {
                    var si = x * 3;
                    var di = x * 4;
                    dstRow[di] = srcRow[si + 2];
                    dstRow[di + 1] = srcRow[si + 1];
                    dstRow[di + 2] = srcRow[si];
                    dstRow[di + 3] = 255;
                }
            }
        }
        else if (bitCount == 32)
        {
            var isStandardBgra = rMask == 0x00FF0000u && gMask == 0x0000FF00u && bMask == 0x000000FFu
                && (!readAlpha || aMask == 0xFF000000u);

            if (isStandardBgra)
            {
                for (var srcY = 0; srcY < h; srcY++)
                {
                    var dstY = topDown ? srcY : (h - 1 - srcY);
                    var srcRow = dib.Slice((int)(pixelOffset + srcY * rowStride), (int)rowStride);
                    var dstRow = pixels.AsSpan(dstY * dstRowBytes, dstRowBytes);
                    for (var x = 0; x < w; x++)
                    {
                        var i = x * 4;
                        dstRow[i] = srcRow[i + 2];
                        dstRow[i + 1] = srcRow[i + 1];
                        dstRow[i + 2] = srcRow[i];
                        var a = readAlpha ? srcRow[i + 3] : (byte)255;
                        dstRow[i + 3] = a;
                        if (a != 0) anyNonZeroAlpha = true;
                    }
                }
            }
            else
            {
                for (var srcY = 0; srcY < h; srcY++)
                {
                    var dstY = topDown ? srcY : (h - 1 - srcY);
                    var srcRow = dib.Slice((int)(pixelOffset + srcY * rowStride), (int)rowStride);
                    var dstRow = pixels.AsSpan(dstY * dstRowBytes, dstRowBytes);
                    for (var x = 0; x < w; x++)
                    {
                        var i = x * 4;
                        var px = BinaryPrimitives.ReadUInt32LittleEndian(srcRow.Slice(i, 4));
                        dstRow[i] = ExtractChannel(px, rMask);
                        dstRow[i + 1] = ExtractChannel(px, gMask);
                        dstRow[i + 2] = ExtractChannel(px, bMask);
                        var a = readAlpha ? ExtractChannel(px, aMask) : (byte)255;
                        dstRow[i + 3] = a;
                        if (a != 0) anyNonZeroAlpha = true;
                    }
                }
            }

            // Standard Windows GDI 32-bit screenshots leave the 4th byte 0x00 on every pixel; normalize to opaque 255.
            if (readAlpha && !anyNonZeroAlpha)
            {
                for (var i = 3; i < pixels.Length; i += 4)
                {
                    pixels[i] = 255;
                }
            }
        }
        else // 16bpp
        {
            for (var srcY = 0; srcY < h; srcY++)
            {
                var dstY = topDown ? srcY : (h - 1 - srcY);
                var srcRow = dib.Slice((int)(pixelOffset + srcY * rowStride), (int)rowStride);
                var dstRow = pixels.AsSpan(dstY * dstRowBytes, dstRowBytes);
                for (var x = 0; x < w; x++)
                {
                    var px = BinaryPrimitives.ReadUInt16LittleEndian(srcRow.Slice(x * 2, 2));
                    var di = x * 4;
                    dstRow[di] = ExtractChannel(px, rMask);
                    dstRow[di + 1] = ExtractChannel(px, gMask);
                    dstRow[di + 2] = ExtractChannel(px, bMask);
                    var a = readAlpha ? ExtractChannel(px, aMask) : (byte)255;
                    dstRow[di + 3] = a;
                    if (a != 0) anyNonZeroAlpha = true;
                }
            }

            if (readAlpha && !anyNonZeroAlpha)
            {
                for (var i = 3; i < pixels.Length; i += 4)
                {
                    pixels[i] = 255;
                }
            }
        }

        rgba8888 = pixels;
        width = w;
        height = h;
        return true;
    }

    /// <summary>Decodes a full BMP file (<c>"BM"</c> 14-byte <c>BITMAPFILEHEADER</c> + DIB) into straight-alpha RGBA8888 pixels.</summary>
    public static bool TryDecodeBmpToRgba(
        ReadOnlySpan<byte> bmpBytes,
        out byte[] rgba8888,
        out int width,
        out int height)
    {
        rgba8888 = Array.Empty<byte>();
        width = 0;
        height = 0;

        if (bmpBytes.Length < BitmapFileHeaderSize + BitmapInfoHeaderSize
            || bmpBytes[0] != (byte)'B'
            || bmpBytes[1] != (byte)'M')
        {
            return false;
        }

        var bfOffBits = BinaryPrimitives.ReadUInt32LittleEndian(bmpBytes.Slice(10, 4));
        var dibSpan = bmpBytes[BitmapFileHeaderSize..];
        var explicitOffset = bfOffBits >= (uint)(BitmapFileHeaderSize + BitmapInfoHeaderSize) && bfOffBits < (uint)bmpBytes.Length
            ? (int)(bfOffBits - BitmapFileHeaderSize)
            : -1;

        return TryDecodeDibToRgba(dibSpan, out rgba8888, out width, out height, explicitOffset);
    }

    /// <summary>Decodes a Windows <c>CF_DIB</c>/<c>CF_DIBV5</c> payload and encodes it directly as PNG bytes.</summary>
    public static bool TryDecodeDibToPng(
        ReadOnlySpan<byte> dibBytes,
        out byte[] pngBytes,
        out int width,
        out int height)
    {
        if (!TryDecodeDibToRgba(dibBytes, out var rgba, out width, out height))
        {
            pngBytes = Array.Empty<byte>();
            return false;
        }

        pngBytes = ClipboardPngCodec.EncodeRgbaToPng(rgba, width, height);
        return true;
    }

    /// <summary>Decodes a full BMP file payload and encodes it directly as PNG bytes.</summary>
    public static bool TryDecodeBmpToPng(
        ReadOnlySpan<byte> bmpBytes,
        out byte[] pngBytes,
        out int width,
        out int height)
    {
        if (!TryDecodeBmpToRgba(bmpBytes, out var rgba, out width, out height))
        {
            pngBytes = Array.Empty<byte>();
            return false;
        }

        pngBytes = ClipboardPngCodec.EncodeRgbaToPng(rgba, width, height);
        return true;
    }

    /// <summary>
    /// Encodes straight-alpha RGBA8888 pixels into a universally compatible bottom-up 24-bit <c>CF_DIB</c>
    /// (<c>BITMAPINFOHEADER</c> + 4-byte padded BGR rows, compositing translucent pixels onto white for <c>mspaint</c>/GDI).
    /// </summary>
    public static byte[] EncodeRgbaToDib24(ReadOnlySpan<byte> rgba8888, int width, int height)
    {
        ValidateRgbaInput(rgba8888, width, height);

        var rowStride = ((width * 3 + 3) / 4) * 4;
        var imageSize = checked(rowStride * height);
        var dib = new byte[checked(BitmapInfoHeaderSize + imageSize)];
        var span = dib.AsSpan();

        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitmapInfoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), height); // positive = bottom-up
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(14, 2), 24);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), BiRgb);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(20, 4), imageSize);

        var srcRowBytes = width * 4;
        for (var y = 0; y < height; y++)
        {
            var srcRow = rgba8888.Slice(y * srcRowBytes, srcRowBytes);
            var dstRow = span.Slice(BitmapInfoHeaderSize + (height - 1 - y) * rowStride, rowStride);
            for (var x = 0; x < width; x++)
            {
                var si = x * 4;
                var di = x * 3;
                var r = srcRow[si];
                var g = srcRow[si + 1];
                var b = srcRow[si + 2];
                var a = srcRow[si + 3];
                if (a == 255)
                {
                    dstRow[di] = b;
                    dstRow[di + 1] = g;
                    dstRow[di + 2] = r;
                }
                else if (a == 0)
                {
                    dstRow[di] = 255;
                    dstRow[di + 1] = 255;
                    dstRow[di + 2] = 255;
                }
                else
                {
                    var inv = 255 - a;
                    dstRow[di] = (byte)((b * a + 255 * inv + 127) / 255);
                    dstRow[di + 1] = (byte)((g * a + 255 * inv + 127) / 255);
                    dstRow[di + 2] = (byte)((r * a + 255 * inv + 127) / 255);
                }
            }
        }

        return dib;
    }

    /// <summary>
    /// Encodes straight-alpha RGBA8888 pixels into an alpha-preserving bottom-up 32-bit <c>CF_DIBV5</c>
    /// (<c>BITMAPV5HEADER</c> with <c>BI_BITFIELDS</c>, BGRA channel masks, and <c>LCS_sRGB</c>).
    /// </summary>
    public static byte[] EncodeRgbaToDibV5(ReadOnlySpan<byte> rgba8888, int width, int height)
    {
        ValidateRgbaInput(rgba8888, width, height);

        var rowStride = checked(width * 4);
        var imageSize = checked(rowStride * height);
        var dib = new byte[checked(BitmapV5HeaderSize + imageSize)];
        var span = dib.AsSpan();

        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitmapV5HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), height); // positive = bottom-up
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(14, 2), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), BiBitfields);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(20, 4), imageSize);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(40, 4), 0x00FF0000u); // Red mask
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(44, 4), 0x0000FF00u); // Green mask
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(48, 4), 0x000000FFu); // Blue mask
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(52, 4), 0xFF000000u); // Alpha mask
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(56, 4), LcsSrgb);     // bV5CSType
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(108, 4), LcsGmImages); // bV5Intent

        for (var y = 0; y < height; y++)
        {
            var srcRow = rgba8888.Slice(y * rowStride, rowStride);
            var dstRow = span.Slice(BitmapV5HeaderSize + (height - 1 - y) * rowStride, rowStride);
            for (var x = 0; x < width; x++)
            {
                var i = x * 4;
                dstRow[i] = srcRow[i + 2];     // B
                dstRow[i + 1] = srcRow[i + 1]; // G
                dstRow[i + 2] = srcRow[i];     // R
                dstRow[i + 3] = srcRow[i + 3]; // A
            }
        }

        return dib;
    }

    /// <summary>Encodes straight-alpha RGBA8888 pixels into a 32-bit <c>BI_RGB</c> <c>CF_DIB</c> (bottom-up or top-down).</summary>
    public static byte[] EncodeRgbaToDib32(ReadOnlySpan<byte> rgba8888, int width, int height, bool topDown = false)
    {
        ValidateRgbaInput(rgba8888, width, height);

        var rowStride = checked(width * 4);
        var imageSize = checked(rowStride * height);
        var dib = new byte[checked(BitmapInfoHeaderSize + imageSize)];
        var span = dib.AsSpan();

        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitmapInfoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), topDown ? -height : height);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(14, 2), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), BiRgb);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(20, 4), imageSize);

        for (var y = 0; y < height; y++)
        {
            var srcRow = rgba8888.Slice(y * rowStride, rowStride);
            var dstY = topDown ? y : (height - 1 - y);
            var dstRow = span.Slice(BitmapInfoHeaderSize + dstY * rowStride, rowStride);
            for (var x = 0; x < width; x++)
            {
                var i = x * 4;
                dstRow[i] = srcRow[i + 2];     // B
                dstRow[i + 1] = srcRow[i + 1]; // G
                dstRow[i + 2] = srcRow[i];     // R
                dstRow[i + 3] = srcRow[i + 3]; // A
            }
        }

        return dib;
    }

    private static void ValidateRgbaInput(ReadOnlySpan<byte> rgba8888, int width, int height)
    {
        if (width <= 0 || width > ClipboardPngCodec.MaxImageDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"Image width must be between 1 and {ClipboardPngCodec.MaxImageDimension}.");
        }

        if (height <= 0 || height > ClipboardPngCodec.MaxImageDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(height), $"Image height must be between 1 and {ClipboardPngCodec.MaxImageDimension}.");
        }

        var expectedBytes = (long)width * height * 4L;
        if (expectedBytes > ClipboardPngCodec.MaxDecodedPixelBytes || rgba8888.Length != expectedBytes)
        {
            throw new ArgumentException(
                $"Expected {expectedBytes} RGBA8888 bytes for {width}x{height} image, got {rgba8888.Length}.",
                nameof(rgba8888));
        }
    }

    private static byte ExtractChannel(uint pixel, uint mask)
    {
        if (mask == 0u) return 0;
        var shift = BitOperations.TrailingZeroCount(mask);
        var shiftedMask = mask >> shift;
        var bits = BitOperations.PopCount(shiftedMask);
        var value = (pixel & mask) >> shift;
        if (bits == 8) return (byte)value;
        if (bits > 8) return (byte)(value >> (bits - 8));
        var maxVal = (1u << bits) - 1u;
        return maxVal == 0u ? (byte)0 : (byte)((value * 255u + (maxVal >> 1)) / maxVal);
    }
}
