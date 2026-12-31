using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Bmp;
using Sdcb.SimdCodecs.Gif;
using Sdcb.SimdCodecs.Jpeg;
using Sdcb.SimdCodecs.Png;
using Sdcb.SimdCodecs.Qoi;
using Sdcb.SimdCodecs.Webp;
using WowUI.Core;
using SdcbImageDecoder = Sdcb.SimdCodecs.Abstractions.IImageDecoder;
using SdcbPixelFormat = Sdcb.SimdCodecs.Abstractions.PixelFormat;

namespace WowUI.Rendering.Abstractions;

/// <summary>Recognized encoded or raw image container format.</summary>
public enum ImageFormatKind : byte
{
    Unknown = 0,
    Png = 1,
    Jpeg = 2,
    Webp = 3,
    Bmp = 4,
    Gif = 5,
    Qoi = 6,
    RawRgba8888 = 7
}

/// <summary>Object-fit sizing mode controlling how an image's intrinsic dimensions map into its target box.</summary>
public enum ImageFit : byte
{
    /// <summary>Stretches the image to fill the target box completely (aspect ratio may change).</summary>
    Fill = 0,

    /// <summary>Scales uniformly to fit entirely inside the target box while preserving aspect ratio (centered).</summary>
    Contain = 1,

    /// <summary>Scales uniformly to cover the entire target box while preserving aspect ratio (center-cropped).</summary>
    Cover = 2,

    /// <summary>Draws at 1:1 intrinsic pixel size centered inside the target box (cropped if larger).</summary>
    None = 3
}

/// <summary>GPU texture magnification/minification sampling filter.</summary>
public enum ImageSampling : byte
{
    Nearest = 0,
    Linear = 1
}

/// <summary>Stable 64-bit key identifying a logical image asset across <see cref="ImageSourceRegistry"/>, <see cref="DisplayList"/>, and GPU texture caches.</summary>
public readonly record struct ImageKey(ulong Value)
{
    /// <summary>Empty/invalid image key.</summary>
    public static ImageKey None => default;

    /// <summary>True when this key does not refer to any image.</summary>
    public bool IsNone => Value == 0UL;

    /// <summary>Creates an explicit numeric image key.</summary>
    public static ImageKey FromId(ulong id) => new(id);

    /// <summary>
    /// Computes a deterministic, AOT-safe 64-bit FNV-1a key from a URI, file path, or logical asset name.
    /// Guaranteed non-zero for non-empty inputs.
    /// </summary>
    public static ImageKey FromUri(ReadOnlySpan<char> uri)
    {
        if (uri.IsEmpty) return None;

        const ulong fnvOffset = 14695981039346656037UL;
        const ulong fnvPrime = 1099511628211UL;
        var hash = fnvOffset;
        for (var i = 0; i < uri.Length; i++)
        {
            var c = uri[i];
            hash ^= (byte)(c & 0xFF);
            hash *= fnvPrime;
            hash ^= (byte)(c >> 8);
            hash *= fnvPrime;
        }

        return new ImageKey(hash == 0UL ? 1UL : hash);
    }

    /// <summary>Computes a deterministic 64-bit key from a string URI or asset identifier.</summary>
    public static ImageKey FromUri(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return FromUri(uri.AsSpan());
    }
}

/// <summary>
/// Truly immutable decoded 8-bit RGBA8888 bitmap ready for GPU upload (<c>kImpellerPixelFormatRGBA8888</c>) and cross-thread snapshots.
/// Pixel buffers are privately owned (defensively copied on public construction) and tagged with a unique monotonic <see cref="ContentId"/>.
/// </summary>
public sealed class DecodedImage
{
    private static long s_nextContentId;
    private readonly byte[] _rgba8888Pixels;
    private long _contentId;

    /// <summary>Creates an immutable decoded image by defensively copying <paramref name="rgba8888Pixels"/>.</summary>
    public DecodedImage(
        int width,
        int height,
        ReadOnlySpan<byte> rgba8888Pixels,
        bool isPremultiplied = true,
        ImageFormatKind sourceFormat = ImageFormatKind.RawRgba8888)
        : this(width, height, CopyAndValidate(width, height, rgba8888Pixels), isPremultiplied, sourceFormat, takeOwnership: true)
    {
    }

    /// <summary>Creates an immutable decoded image by defensively copying <paramref name="rgba8888Pixels"/>.</summary>
    public DecodedImage(
        int width,
        int height,
        byte[] rgba8888Pixels,
        bool isPremultiplied = true,
        ImageFormatKind sourceFormat = ImageFormatKind.RawRgba8888)
        : this(
            width,
            height,
            CopyAndValidate(width, height, (rgba8888Pixels ?? throw new ArgumentNullException(nameof(rgba8888Pixels))).AsSpan()),
            isPremultiplied,
            sourceFormat,
            takeOwnership: true)
    {
    }

    internal DecodedImage(
        int width,
        int height,
        byte[] ownedPixels,
        bool isPremultiplied,
        ImageFormatKind sourceFormat,
        bool takeOwnership)
    {
        ArgumentNullException.ThrowIfNull(ownedPixels);
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image width must be positive.");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "Image height must be positive.");

        var expectedBytes = (long)width * height * 4L;
        if (ownedPixels.LongLength != expectedBytes)
        {
            throw new ArgumentException(
                $"Expected {expectedBytes} bytes for {width}x{height} RGBA8888 pixels, got {ownedPixels.LongLength}.",
                nameof(ownedPixels));
        }

        _rgba8888Pixels = takeOwnership ? ownedPixels : ownedPixels.ToArray();
        Width = width;
        Height = height;
        ByteSize = expectedBytes;
        IsPremultiplied = isPremultiplied;
        SourceFormat = sourceFormat;
        _contentId = Interlocked.Increment(ref s_nextContentId);
    }

    /// <summary>
    /// Creates an immutable <see cref="DecodedImage"/> by taking direct ownership of a caller-allocated
    /// <paramref name="ownedRgba8888Pixels"/> buffer without performing a defensive <c>ToArray()</c> copy.
    /// The caller must not mutate <paramref name="ownedRgba8888Pixels"/> after calling this method.
    /// </summary>
    public static DecodedImage CreateFromOwnedBuffer(
        int width,
        int height,
        byte[] ownedRgba8888Pixels,
        bool isPremultiplied = true,
        ImageFormatKind sourceFormat = ImageFormatKind.RawRgba8888)
        => new(width, height, ownedRgba8888Pixels, isPremultiplied, sourceFormat, takeOwnership: true);

    /// <summary>Process-unique monotonic content identity distinguishing distinct decoded bitmaps even if reused under the same <see cref="ImageKey"/> and dimensions.</summary>
    public long ContentId => Volatile.Read(ref _contentId);

    internal Span<byte> MutableVideoSlotPixels => _rgba8888Pixels;

    internal long AdvanceVideoSlotContentId()
    {
        var next = Interlocked.Increment(ref s_nextContentId);
        Volatile.Write(ref _contentId, next);
        return next;
    }

    /// <summary>Decoded pixel width.</summary>
    public int Width { get; }

    /// <summary>Decoded pixel height.</summary>
    public int Height { get; }

    /// <summary>Read-only span over tightly packed RGBA8888 pixels (<c>Width * Height * 4</c> bytes).</summary>
    public ReadOnlySpan<byte> Rgba8888Pixels => _rgba8888Pixels;

    /// <summary>Read-only memory view over tightly packed RGBA8888 pixels (<c>Width * Height * 4</c> bytes).</summary>
    public ReadOnlyMemory<byte> Rgba8888Memory => _rgba8888Pixels;

    /// <summary>Exact uncompressed GPU RGBA8888 texture byte footprint (<c>Width * Height * 4</c>).</summary>
    public long ByteSize { get; }

    /// <summary>True when RGB channels are premultiplied by alpha (required by Impeller SourceOver blending to avoid dark fringes).</summary>
    public bool IsPremultiplied { get; }

    /// <summary>Original container format decoded into this bitmap.</summary>
    public ImageFormatKind SourceFormat { get; }

    /// <summary>Read-only byte span over the privately owned RGBA8888 pixel buffer.</summary>
    public ReadOnlySpan<byte> PixelSpan => _rgba8888Pixels;

    /// <summary>
    /// Returns this instance if already premultiplied; otherwise returns a new premultiplied RGBA8888 copy
    /// computed with exact <c>(c * a + 127) / 255</c> rounding.
    /// </summary>
    public DecodedImage ToPremultiplied()
    {
        if (IsPremultiplied) return this;
        var dst = new byte[_rgba8888Pixels.Length];
        PremultiplyRgba8888(_rgba8888Pixels, dst);
        return new DecodedImage(Width, Height, dst, isPremultiplied: true, SourceFormat, takeOwnership: true);
    }

    /// <summary>
    /// Resizes this bitmap to <paramref name="targetWidth"/> x <paramref name="targetHeight"/> using high-quality
    /// fractional box/area-averaging when downscaling by more than 2x and bilinear resampling otherwise,
    /// allocating only the single destination <c>byte[]</c> buffer.
    /// </summary>
    public DecodedImage Resize(int targetWidth, int targetHeight)
    {
        if (targetWidth <= 0) throw new ArgumentOutOfRangeException(nameof(targetWidth), "Target width must be positive.");
        if (targetHeight <= 0) throw new ArgumentOutOfRangeException(nameof(targetHeight), "Target height must be positive.");
        if (targetWidth == Width && targetHeight == Height) return this;

        var totalBytes = (long)targetWidth * targetHeight * 4L;
        if (totalBytes <= 0L || totalBytes > Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(targetWidth), "Target image dimensions exceed maximum managed array size.");
        }

        var dst = new byte[(int)totalBytes];
        if (targetWidth <= Width && targetHeight <= Height && (Width > targetWidth * 2 || Height > targetHeight * 2))
        {
            ResampleAreaAverage(_rgba8888Pixels, Width, Height, dst, targetWidth, targetHeight, IsPremultiplied);
        }
        else
        {
            ResampleBilinear(_rgba8888Pixels, Width, Height, dst, targetWidth, targetHeight, IsPremultiplied);
        }

        return new DecodedImage(targetWidth, targetHeight, dst, IsPremultiplied, SourceFormat, takeOwnership: true);
    }

    private static void ResampleAreaAverage(
        byte[] src,
        int srcWidth,
        int srcHeight,
        byte[] dst,
        int dstWidth,
        int dstHeight,
        bool isPremultiplied)
    {
        var scaleX = (float)srcWidth / dstWidth;
        var scaleY = (float)srcHeight / dstHeight;
        var srcStride = srcWidth * 4;
        var dstStride = dstWidth * 4;

        for (var dy = 0; dy < dstHeight; dy++)
        {
            var sy0 = dy * scaleY;
            var sy1 = MathF.Min(srcHeight, (dy + 1) * scaleY);
            var iy0 = Math.Clamp((int)sy0, 0, srcHeight - 1);
            var iy1 = Math.Clamp((int)MathF.Ceiling(sy1) - 1, iy0, srcHeight - 1);
            var dstRowOffset = dy * dstStride;

            for (var dx = 0; dx < dstWidth; dx++)
            {
                var sx0 = dx * scaleX;
                var sx1 = MathF.Min(srcWidth, (dx + 1) * scaleX);
                var ix0 = Math.Clamp((int)sx0, 0, srcWidth - 1);
                var ix1 = Math.Clamp((int)MathF.Ceiling(sx1) - 1, ix0, srcWidth - 1);

                var sumR = 0f;
                var sumG = 0f;
                var sumB = 0f;
                var sumA = 0f;
                var totalWeight = 0f;

                for (var iy = iy0; iy <= iy1; iy++)
                {
                    var wy = MathF.Min(sy1, iy + 1) - MathF.Max(sy0, iy);
                    if (wy <= 0f) continue;
                    var srcRowOffset = iy * srcStride;

                    for (var ix = ix0; ix <= ix1; ix++)
                    {
                        var wx = MathF.Min(sx1, ix + 1) - MathF.Max(sx0, ix);
                        if (wx <= 0f) continue;
                        var w = wx * wy;
                        var p = srcRowOffset + (ix * 4);
                        var a = src[p + 3];

                        if (isPremultiplied)
                        {
                            sumR += src[p] * w;
                            sumG += src[p + 1] * w;
                            sumB += src[p + 2] * w;
                            sumA += a * w;
                        }
                        else
                        {
                            var aw = a * w;
                            sumR += src[p] * aw;
                            sumG += src[p + 1] * aw;
                            sumB += src[p + 2] * aw;
                            sumA += aw;
                        }
                        totalWeight += w;
                    }
                }

                var outOffset = dstRowOffset + (dx * 4);
                if (totalWeight <= 0f)
                {
                    continue;
                }

                var invW = 1f / totalWeight;
                var aByte = (byte)Math.Clamp((int)((sumA * invW) + 0.5f), 0, 255);
                if (isPremultiplied)
                {
                    dst[outOffset] = (byte)Math.Clamp((int)((sumR * invW) + 0.5f), 0, aByte);
                    dst[outOffset + 1] = (byte)Math.Clamp((int)((sumG * invW) + 0.5f), 0, aByte);
                    dst[outOffset + 2] = (byte)Math.Clamp((int)((sumB * invW) + 0.5f), 0, aByte);
                    dst[outOffset + 3] = aByte;
                }
                else if (sumA > 1e-5f)
                {
                    var invA = 1f / sumA;
                    dst[outOffset] = (byte)Math.Clamp((int)((sumR * invA) + 0.5f), 0, 255);
                    dst[outOffset + 1] = (byte)Math.Clamp((int)((sumG * invA) + 0.5f), 0, 255);
                    dst[outOffset + 2] = (byte)Math.Clamp((int)((sumB * invA) + 0.5f), 0, 255);
                    dst[outOffset + 3] = aByte;
                }
            }
        }
    }

    private static void ResampleBilinear(
        byte[] src,
        int srcWidth,
        int srcHeight,
        byte[] dst,
        int dstWidth,
        int dstHeight,
        bool isPremultiplied)
    {
        var scaleX = (float)srcWidth / dstWidth;
        var scaleY = (float)srcHeight / dstHeight;
        var maxSrcX = Math.Max(0f, srcWidth - 1f);
        var maxSrcY = Math.Max(0f, srcHeight - 1f);
        var srcStride = srcWidth * 4;
        var dstStride = dstWidth * 4;

        for (var dy = 0; dy < dstHeight; dy++)
        {
            var srcY = Math.Clamp(((dy + 0.5f) * scaleY) - 0.5f, 0f, maxSrcY);
            var y0 = (int)srcY;
            var y1 = Math.Min(y0 + 1, srcHeight - 1);
            var fy = srcY - y0;
            var invFy = 1f - fy;
            var row0 = y0 * srcStride;
            var row1 = y1 * srcStride;
            var dstRowOffset = dy * dstStride;

            for (var dx = 0; dx < dstWidth; dx++)
            {
                var srcX = Math.Clamp(((dx + 0.5f) * scaleX) - 0.5f, 0f, maxSrcX);
                var x0 = (int)srcX;
                var x1 = Math.Min(x0 + 1, srcWidth - 1);
                var fx = srcX - x0;
                var invFx = 1f - fx;

                var w00 = invFx * invFy;
                var w10 = fx * invFy;
                var w01 = invFx * fy;
                var w11 = fx * fy;

                var p00 = row0 + (x0 * 4);
                var p10 = row0 + (x1 * 4);
                var p01 = row1 + (x0 * 4);
                var p11 = row1 + (x1 * 4);
                var outOffset = dstRowOffset + (dx * 4);

                if (isPremultiplied)
                {
                    var a = (src[p00 + 3] * w00) + (src[p10 + 3] * w10) + (src[p01 + 3] * w01) + (src[p11 + 3] * w11);
                    var r = (src[p00] * w00) + (src[p10] * w10) + (src[p01] * w01) + (src[p11] * w11);
                    var g = (src[p00 + 1] * w00) + (src[p10 + 1] * w10) + (src[p01 + 1] * w01) + (src[p11 + 1] * w11);
                    var b = (src[p00 + 2] * w00) + (src[p10 + 2] * w10) + (src[p01 + 2] * w01) + (src[p11 + 2] * w11);

                    var aByte = (byte)Math.Clamp((int)(a + 0.5f), 0, 255);
                    dst[outOffset] = (byte)Math.Clamp((int)(r + 0.5f), 0, aByte);
                    dst[outOffset + 1] = (byte)Math.Clamp((int)(g + 0.5f), 0, aByte);
                    dst[outOffset + 2] = (byte)Math.Clamp((int)(b + 0.5f), 0, aByte);
                    dst[outOffset + 3] = aByte;
                }
                else
                {
                    var a00 = src[p00 + 3] * w00;
                    var a10 = src[p10 + 3] * w10;
                    var a01 = src[p01 + 3] * w01;
                    var a11 = src[p11 + 3] * w11;
                    var sumA = a00 + a10 + a01 + a11;
                    var aByte = (byte)Math.Clamp((int)(sumA + 0.5f), 0, 255);
                    if (sumA > 1e-5f)
                    {
                        var invA = 1f / sumA;
                        var r = ((src[p00] * a00) + (src[p10] * a10) + (src[p01] * a01) + (src[p11] * a11)) * invA;
                        var g = ((src[p00 + 1] * a00) + (src[p10 + 1] * a10) + (src[p01 + 1] * a01) + (src[p11 + 1] * a11)) * invA;
                        var b = ((src[p00 + 2] * a00) + (src[p10 + 2] * a10) + (src[p01 + 2] * a01) + (src[p11 + 2] * a11)) * invA;
                        dst[outOffset] = (byte)Math.Clamp((int)(r + 0.5f), 0, 255);
                        dst[outOffset + 1] = (byte)Math.Clamp((int)(g + 0.5f), 0, 255);
                        dst[outOffset + 2] = (byte)Math.Clamp((int)(b + 0.5f), 0, 255);
                        dst[outOffset + 3] = aByte;
                    }
                }
            }
        }
    }

    private static byte[] CopyAndValidate(int width, int height, ReadOnlySpan<byte> source)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image width must be positive.");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "Image height must be positive.");

        var expectedBytes = (long)width * height * 4L;
        if (source.Length != expectedBytes)
        {
            throw new ArgumentException(
                $"Expected {expectedBytes} bytes for {width}x{height} RGBA8888 pixels, got {source.Length}.",
                nameof(source));
        }

        return source.ToArray();
    }

    /// <summary>
    /// Converts straight-alpha RGBA8888 pixels into premultiplied RGBA8888 using exact <c>(c * a + 127) / 255</c> rounding.
    /// </summary>
    public static void PremultiplyRgba8888(ReadOnlySpan<byte> straightRgba, Span<byte> premultipliedRgba)
    {
        if ((straightRgba.Length & 3) != 0)
        {
            throw new ArgumentException("RGBA8888 span length must be a multiple of 4.", nameof(straightRgba));
        }
        if (premultipliedRgba.Length < straightRgba.Length)
        {
            throw new ArgumentException("Destination span is smaller than source RGBA8888 span.", nameof(premultipliedRgba));
        }

        for (var i = 0; i < straightRgba.Length; i += 4)
        {
            var a = straightRgba[i + 3];
            if (a == 255)
            {
                premultipliedRgba[i] = straightRgba[i];
                premultipliedRgba[i + 1] = straightRgba[i + 1];
                premultipliedRgba[i + 2] = straightRgba[i + 2];
                premultipliedRgba[i + 3] = 255;
            }
            else if (a == 0)
            {
                premultipliedRgba[i] = 0;
                premultipliedRgba[i + 1] = 0;
                premultipliedRgba[i + 2] = 0;
                premultipliedRgba[i + 3] = 0;
            }
            else
            {
                premultipliedRgba[i] = (byte)(((straightRgba[i] * a) + 127) / 255);
                premultipliedRgba[i + 1] = (byte)(((straightRgba[i + 1] * a) + 127) / 255);
                premultipliedRgba[i + 2] = (byte)(((straightRgba[i + 2] * a) + 127) / 255);
                premultipliedRgba[i + 3] = a;
            }
        }
    }
}

/// <summary>Platform-agnostic image decoder abstraction producing GPU-ready RGBA8888 bitmaps.</summary>
public interface IImageDecoder
{
    /// <summary>Sniffs the encoded image format from leading magic bytes without full decoding.</summary>
    ImageFormatKind DetectFormat(ReadOnlySpan<byte> encodedBytes);

    /// <summary>Reads image dimensions and format from the container header without decoding pixel data.</summary>
    bool TryGetImageInfo(ReadOnlySpan<byte> encodedBytes, out int width, out int height, out ImageFormatKind format);

    /// <summary>Decodes encoded image bytes into an RGBA8888 <see cref="DecodedImage"/> (premultiplied by default for Impeller).</summary>
    DecodedImage Decode(ReadOnlySpan<byte> encodedBytes, bool premultiplyAlpha = true);

    /// <summary>Attempts to decode encoded image bytes without throwing on unsupported or corrupt streams.</summary>
    bool TryDecode(ReadOnlySpan<byte> encodedBytes, out DecodedImage? image, bool premultiplyAlpha = true);
}

/// <summary>
/// Pure-managed, zero-native-dependency, Native AOT compatible image decoder backed by modular <c>Sdcb.SimdCodecs 2.1.0</c>
/// (PNG, JPEG, WebP, BMP, GIF, QOI) with EXIF orientation support and SIMD premultiplied/straight RGBA8888 output.
/// </summary>
public sealed class SimdCodecsImageDecoder : IImageDecoder
{
    private static readonly DecodeOptions DefaultOptions = new() { ApplyOrientation = true };

    /// <summary>Shared stateless singleton instance.</summary>
    public static SimdCodecsImageDecoder Default { get; } = new();

    public ImageFormatKind DetectFormat(ReadOnlySpan<byte> encodedBytes)
    {
        if (encodedBytes.Length < 4) return ImageFormatKind.Unknown;
        if (PngImageDecoder.CanDecode(encodedBytes)) return ImageFormatKind.Png;
        if (JpegImageDecoder.CanDecode(encodedBytes)) return ImageFormatKind.Jpeg;
        if (WebpImageDecoder.CanDecode(encodedBytes)) return ImageFormatKind.Webp;
        if (BmpImageDecoder.CanDecode(encodedBytes)) return ImageFormatKind.Bmp;
        if (GifImageDecoder.CanDecode(encodedBytes)) return ImageFormatKind.Gif;
        if (QoiImageDecoder.CanDecode(encodedBytes)) return ImageFormatKind.Qoi;
        return ImageFormatKind.Unknown;
    }

    public bool TryGetImageInfo(ReadOnlySpan<byte> encodedBytes, out int width, out int height, out ImageFormatKind format)
    {
        width = 0;
        height = 0;
        format = DetectFormat(encodedBytes);

        return format switch
        {
            ImageFormatKind.Png => TryReadHeader<PngImageDecoder>(encodedBytes, out width, out height),
            ImageFormatKind.Jpeg => TryReadHeader<JpegImageDecoder>(encodedBytes, out width, out height),
            ImageFormatKind.Webp => TryReadHeader<WebpImageDecoder>(encodedBytes, out width, out height),
            ImageFormatKind.Bmp => TryReadHeader<BmpImageDecoder>(encodedBytes, out width, out height),
            ImageFormatKind.Gif => TryReadHeader<GifImageDecoder>(encodedBytes, out width, out height),
            ImageFormatKind.Qoi => TryReadHeader<QoiImageDecoder>(encodedBytes, out width, out height),
            _ => false
        };
    }

    public DecodedImage Decode(ReadOnlySpan<byte> encodedBytes, bool premultiplyAlpha = true)
    {
        var format = DetectFormat(encodedBytes);
        if (format == ImageFormatKind.Unknown)
        {
            throw new NotSupportedException("Unsupported or unrecognized image format.");
        }

        if (TryDecodeCore(encodedBytes, format, premultiplyAlpha, out var decoded) && decoded is not null)
        {
            return decoded;
        }

        throw new InvalidDataException($"Failed to decode {format} image stream.");
    }

    public bool TryDecode(ReadOnlySpan<byte> encodedBytes, out DecodedImage? image, bool premultiplyAlpha = true)
    {
        var format = DetectFormat(encodedBytes);
        if (format == ImageFormatKind.Unknown)
        {
            image = null;
            return false;
        }

        return TryDecodeCore(encodedBytes, format, premultiplyAlpha, out image);
    }

    /// <summary>
    /// Decodes <paramref name="encodedBytes"/> and downscales it to fit within <paramref name="maxWidth"/> x <paramref name="maxHeight"/>
    /// (preserving aspect ratio, never upscaling) so oversized source buffers can be collected immediately instead of entering
    /// <see cref="ImageSourceRegistry"/> or GPU VRAM.
    /// </summary>
    public DecodedImage DecodeDownscaled(
        ReadOnlySpan<byte> encodedBytes,
        int maxWidth,
        int maxHeight,
        bool premultiplyAlpha = true)
    {
        if (maxWidth <= 0) throw new ArgumentOutOfRangeException(nameof(maxWidth), "Maximum width must be positive.");
        if (maxHeight <= 0) throw new ArgumentOutOfRangeException(nameof(maxHeight), "Maximum height must be positive.");

        var format = DetectFormat(encodedBytes);
        if (format == ImageFormatKind.Unknown)
        {
            throw new NotSupportedException("Unsupported or unrecognized image format.");
        }

        if (TryDecodeDownscaled(encodedBytes, maxWidth, maxHeight, out var decoded, premultiplyAlpha) && decoded is not null)
        {
            return decoded;
        }

        throw new InvalidDataException($"Failed to decode {format} image stream.");
    }

    /// <summary>
    /// Attempts to decode <paramref name="encodedBytes"/> and downscale it to fit within <paramref name="maxWidth"/> x <paramref name="maxHeight"/>
    /// (preserving aspect ratio, never upscaling) without throwing on unsupported or corrupt streams.
    /// </summary>
    public bool TryDecodeDownscaled(
        ReadOnlySpan<byte> encodedBytes,
        int maxWidth,
        int maxHeight,
        out DecodedImage? image,
        bool premultiplyAlpha = true)
    {
        image = null;
        if (maxWidth <= 0 || maxHeight <= 0)
        {
            return false;
        }

        if (!TryGetImageInfo(encodedBytes, out var srcWidth, out var srcHeight, out var format)
            || format == ImageFormatKind.Unknown)
        {
            return false;
        }

        if (!TryDecodeCore(encodedBytes, format, premultiplyAlpha, out var decoded) || decoded is null)
        {
            return false;
        }

        if (srcWidth <= maxWidth && srcHeight <= maxHeight
            && decoded.Width <= maxWidth && decoded.Height <= maxHeight)
        {
            image = decoded;
            return true;
        }

        var (targetWidth, targetHeight) = ComputeDownscaledDimensions(decoded.Width, decoded.Height, maxWidth, maxHeight);
        image = targetWidth == decoded.Width && targetHeight == decoded.Height
            ? decoded
            : decoded.Resize(targetWidth, targetHeight);
        return true;
    }

    internal static (int Width, int Height) ComputeDownscaledDimensions(int width, int height, int maxWidth, int maxHeight)
    {
        if (width <= maxWidth && height <= maxHeight)
        {
            return (width, height);
        }

        var scale = Math.Min((double)maxWidth / width, (double)maxHeight / height);
        var targetW = Math.Clamp((int)Math.Round(width * scale), 1, maxWidth);
        var targetH = Math.Clamp((int)Math.Round(height * scale), 1, maxHeight);
        return (targetW, targetH);
    }

    private static bool TryDecodeCore(
        ReadOnlySpan<byte> encodedBytes,
        ImageFormatKind format,
        bool premultiplyAlpha,
        out DecodedImage? image)
    {
        var targetFormat = premultiplyAlpha ? SdcbPixelFormat.Rgba32Premultiplied : SdcbPixelFormat.Rgba32;

        return format switch
        {
            ImageFormatKind.Png => TryDecodeWith<PngImageDecoder>(encodedBytes, format, targetFormat, premultiplyAlpha, out image),
            ImageFormatKind.Jpeg => TryDecodeWith<JpegImageDecoder>(encodedBytes, format, targetFormat, premultiplyAlpha, out image),
            ImageFormatKind.Webp => TryDecodeWith<WebpImageDecoder>(encodedBytes, format, targetFormat, premultiplyAlpha, out image),
            ImageFormatKind.Bmp => TryDecodeWith<BmpImageDecoder>(encodedBytes, format, targetFormat, premultiplyAlpha, out image),
            ImageFormatKind.Gif => TryDecodeWith<GifImageDecoder>(encodedBytes, format, targetFormat, premultiplyAlpha, out image),
            ImageFormatKind.Qoi => TryDecodeWith<QoiImageDecoder>(encodedBytes, format, targetFormat, premultiplyAlpha, out image),
            _ => SetNull(out image)
        };
    }

    private static bool TryReadHeader<TDecoder>(ReadOnlySpan<byte> data, out int width, out int height)
        where TDecoder : SdcbImageDecoder
    {
        if (!TDecoder.TryReadInfo(data, out var info))
        {
            width = 0;
            height = 0;
            return false;
        }

        (width, height) = DefaultOptions.GetOutputSize(in info);
        return width > 0 && height > 0;
    }

    private static bool TryDecodeWith<TDecoder>(
        ReadOnlySpan<byte> data,
        ImageFormatKind format,
        SdcbPixelFormat pixelFormat,
        bool isPremultiplied,
        out DecodedImage? image)
        where TDecoder : SdcbImageDecoder
    {
        image = null;
        if (!TDecoder.TryReadInfo(data, out var info))
        {
            return false;
        }

        var (width, height) = DefaultOptions.GetOutputSize(in info);
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        var totalBytes = (long)width * height * 4L;
        if (totalBytes <= 0L || totalBytes > Array.MaxLength)
        {
            return false;
        }

        var pixels = new byte[(int)totalBytes];
        var stride = width * 4;
        if (!TDecoder.TryDecodeInto(data, pixels, stride, pixelFormat, DefaultOptions))
        {
            return false;
        }

        image = new DecodedImage(width, height, pixels, isPremultiplied, format, takeOwnership: true);
        return true;
    }

    private static bool SetNull(out DecodedImage? image)
    {
        image = null;
        return false;
    }
}

/// <summary>Pure zero-allocation math computing source crop and destination draw rects for <see cref="ImageFit"/>.</summary>
public static class ImageFitCalculator
{
    public static void ComputeSourceAndDestRects(
        float imageWidth,
        float imageHeight,
        LayoutRect targetRect,
        ImageFit fit,
        out LayoutRect srcRect,
        out LayoutRect dstRect)
    {
        if (imageWidth <= 0f || imageHeight <= 0f || targetRect.Width <= 0f || targetRect.Height <= 0f)
        {
            srcRect = default;
            dstRect = default;
            return;
        }

        switch (fit)
        {
            case ImageFit.Fill:
                srcRect = new LayoutRect(0f, 0f, imageWidth, imageHeight);
                dstRect = targetRect;
                break;

            case ImageFit.Contain:
            {
                var scale = MathF.Min(targetRect.Width / imageWidth, targetRect.Height / imageHeight);
                var drawW = imageWidth * scale;
                var drawH = imageHeight * scale;
                srcRect = new LayoutRect(0f, 0f, imageWidth, imageHeight);
                dstRect = new LayoutRect(
                    targetRect.X + ((targetRect.Width - drawW) * 0.5f),
                    targetRect.Y + ((targetRect.Height - drawH) * 0.5f),
                    drawW,
                    drawH);
                break;
            }

            case ImageFit.Cover:
            {
                var scale = MathF.Max(targetRect.Width / imageWidth, targetRect.Height / imageHeight);
                var cropW = MathF.Min(imageWidth, targetRect.Width / scale);
                var cropH = MathF.Min(imageHeight, targetRect.Height / scale);
                srcRect = new LayoutRect(
                    (imageWidth - cropW) * 0.5f,
                    (imageHeight - cropH) * 0.5f,
                    cropW,
                    cropH);
                dstRect = targetRect;
                break;
            }

            case ImageFit.None:
            {
                var visibleW = MathF.Min(imageWidth, targetRect.Width);
                var visibleH = MathF.Min(imageHeight, targetRect.Height);
                srcRect = new LayoutRect(
                    (imageWidth - visibleW) * 0.5f,
                    (imageHeight - visibleH) * 0.5f,
                    visibleW,
                    visibleH);
                dstRect = new LayoutRect(
                    targetRect.X + ((targetRect.Width - visibleW) * 0.5f),
                    targetRect.Y + ((targetRect.Height - visibleH) * 0.5f),
                    visibleW,
                    visibleH);
                break;
            }

            default:
                srcRect = new LayoutRect(0f, 0f, imageWidth, imageHeight);
                dstRect = targetRect;
                break;
        }
    }
}

/// <summary>
/// Thread-safe, versioned registry mapping <see cref="ImageKey"/> values to immutable <see cref="DecodedImage"/> payloads
/// with O(1) LRU CPU memory budgeting (<see cref="MaxDecodedBytes"/>, default 64 MiB; <c>&lt;= 0</c> = unbounded)
/// so UI recording and Raster GPU texture uploading remain decoupled, race-free, and bounded in long image feeds.
/// </summary>
/// <remarks>Creates a registry with a custom CPU decoded byte budget (<c>&lt;= 0</c> disables LRU eviction).</remarks>
public sealed class ImageSourceRegistry(long maxDecodedBytes)
{
    /// <summary>Default CPU decoded RGBA8888 cache budget (64 MiB, aligned with <c>ImpellerTextureCache</c>).</summary>
    public const long DefaultMaxDecodedBytes = 64L * 1024L * 1024L;

    private sealed class EntryNode
    {
        public ImageKey Key;
        public uint Version;
        public DecodedImage Image = null!;
        public EntryNode? Prev;
        public EntryNode? Next;
    }

    private readonly Lock _sync = new();
    private readonly Dictionary<ImageKey, EntryNode> _entries = [];
    private EntryNode? _head; // Most recently used
    private EntryNode? _tail; // Least recently used
    private ulong _nextAutoKey = 1UL;
    private long _maxDecodedBytes = Math.Max(0L, maxDecodedBytes);
    private long _totalDecodedBytes;
    private long _evictionCount;
    private long _mutationVersion;

    /// <summary>Creates a registry with the default 64 MiB CPU decoded byte budget.</summary>
    public ImageSourceRegistry()
        : this(DefaultMaxDecodedBytes)
    {
    }

    /// <summary>Number of decoded images currently registered.</summary>
    public int Count
    {
        get { lock (_sync) { return _entries.Count; } }
    }

    /// <summary>Maximum uncompressed CPU RGBA8888 byte budget (<c>0</c> = unbounded).</summary>
    public long MaxDecodedBytes
    {
        get { lock (_sync) { return _maxDecodedBytes; } }
    }

    /// <summary>Total uncompressed CPU RGBA8888 pixel bytes across all registered images.</summary>
    public long TotalDecodedBytes
    {
        get { lock (_sync) { return _totalDecodedBytes; } }
    }

    /// <summary>Total number of entries evicted by the CPU LRU budget.</summary>
    public long EvictionCount
    {
        get { lock (_sync) { return _evictionCount; } }
    }

    /// <summary>Monotonic mutation counter incremented whenever an entry is registered, replaced, unregistered, cleared, or trimmed by budget change.</summary>
    public long MutationVersion => Volatile.Read(ref _mutationVersion);

    /// <summary>
    /// When <see langword="true"/>, GPU backends may call <see cref="EvictIfUnchanged"/> after uploading an image into
    /// resident GPU VRAM so redundant multi-megabyte CPU pixel buffers are released immediately. Defaults to <see langword="false"/>.
    /// </summary>
    public bool EvictCpuPixelsAfterGpuUpload
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Updates the CPU decoded byte budget (<c>&lt;= 0</c> disables automatic LRU eviction) and immediately evicts
    /// least-recently-used entries until occupancy fits within the new limit.
    /// </summary>
    public void SetMaxDecodedBytes(long maxDecodedBytes)
    {
        var clamped = Math.Max(0L, maxDecodedBytes);
        lock (_sync)
        {
            _maxDecodedBytes = clamped;
            if (clamped > 0L && EvictToFitLocked(keepNode: null) > 0)
            {
                Interlocked.Increment(ref _mutationVersion);
            }
        }
    }

    /// <summary>Registers or replaces a decoded image under <paramref name="key"/> and returns its monotonic version.</summary>
    public uint Register(ImageKey key, DecodedImage image)
    {
        if (key.IsNone) throw new ArgumentException("ImageKey cannot be None.", nameof(key));
        ArgumentNullException.ThrowIfNull(image);

        var premul = image.IsPremultiplied ? image : image.ToPremultiplied();
        lock (_sync)
        {
            EntryNode node;
            if (_entries.TryGetValue(key, out var existing))
            {
                _totalDecodedBytes -= existing.Image.ByteSize;
                existing.Version++;
                existing.Image = premul;
                MoveToHeadLocked(existing);
                node = existing;
            }
            else
            {
                node = new EntryNode { Key = key, Version = 1u, Image = premul };
                _entries[key] = node;
                InsertAtHeadLocked(node);
            }

            _totalDecodedBytes += premul.ByteSize;
            if (_maxDecodedBytes > 0L)
            {
                _ = EvictToFitLocked(keepNode: node);
            }
            Interlocked.Increment(ref _mutationVersion);
            return node.Version;
        }
    }

    /// <summary>Registers a decoded image under a freshly allocated, collision-free <see cref="ImageKey"/>.</summary>
    public ImageKey Register(DecodedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var premul = image.IsPremultiplied ? image : image.ToPremultiplied();
        lock (_sync)
        {
            var key = AllocateUnusedKeyLocked();
            var node = new EntryNode { Key = key, Version = 1u, Image = premul };
            _entries[key] = node;
            InsertAtHeadLocked(node);
            _totalDecodedBytes += premul.ByteSize;
            if (_maxDecodedBytes > 0L)
            {
                _ = EvictToFitLocked(keepNode: node);
            }
            Interlocked.Increment(ref _mutationVersion);
            return key;
        }
    }

    /// <summary>Decodes encoded image bytes using <paramref name="decoder"/> (default <see cref="SimdCodecsImageDecoder.Default"/>) and registers under <paramref name="key"/>.</summary>
    public uint RegisterEncoded(ImageKey key, ReadOnlySpan<byte> encodedBytes, IImageDecoder? decoder = null)
    {
        var img = (decoder ?? SimdCodecsImageDecoder.Default).Decode(encodedBytes, premultiplyAlpha: true);
        return Register(key, img);
    }

    /// <summary>Decodes encoded image bytes and atomically registers under a freshly allocated, collision-free <see cref="ImageKey"/>.</summary>
    public ImageKey RegisterEncoded(ReadOnlySpan<byte> encodedBytes, IImageDecoder? decoder = null)
    {
        var img = (decoder ?? SimdCodecsImageDecoder.Default).Decode(encodedBytes, premultiplyAlpha: true);
        return Register(img);
    }

    /// <summary>Removes an image from the registry (returns true if present).</summary>
    public bool Unregister(ImageKey key)
    {
        if (key.IsNone) return false;
        lock (_sync)
        {
            if (_entries.Remove(key, out var removed))
            {
                UnlinkLocked(removed);
                _totalDecodedBytes = Math.Max(0L, _totalDecodedBytes - removed.Image.ByteSize);
                Interlocked.Increment(ref _mutationVersion);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Releases the CPU <see cref="DecodedImage"/> payload for <paramref name="key"/> only when it still matches
    /// <paramref name="contentId"/>, allowing GPU texture caches to reclaim CPU RAM after VRAM upload without
    /// evicting a newer replacement bitmap or triggering spurious frame invalidations.
    /// </summary>
    public bool EvictIfUnchanged(ImageKey key, long contentId)
    {
        if (key.IsNone || contentId <= 0L) return false;
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out var existing) || existing.Image.ContentId != contentId)
            {
                return false;
            }

            _entries.Remove(key);
            UnlinkLocked(existing);
            _totalDecodedBytes = Math.Max(0L, _totalDecodedBytes - existing.Image.ByteSize);
            return true;
        }
    }

    /// <summary>Attempts to retrieve the registered <see cref="DecodedImage"/> and its version for <paramref name="key"/>, refreshing its LRU recency.</summary>
    public bool TryGet(ImageKey key, out DecodedImage? image, out uint version)
    {
        if (key.IsNone)
        {
            image = null;
            version = 0u;
            return false;
        }

        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                MoveToHeadLocked(node);
                image = node.Image;
                version = node.Version;
                return true;
            }
        }

        image = null;
        version = 0u;
        return false;
    }

    /// <summary>Attempts to inspect the registered <see cref="DecodedImage"/> and version for <paramref name="key"/> without updating LRU recency.</summary>
    public bool TryPeek(ImageKey key, out DecodedImage? image, out uint version)
    {
        if (key.IsNone)
        {
            image = null;
            version = 0u;
            return false;
        }

        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                image = node.Image;
                version = node.Version;
                return true;
            }
        }

        image = null;
        version = 0u;
        return false;
    }

    /// <summary>Clears all registered images.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            if (_entries.Count == 0) return;
            var cur = _head;
            while (cur is not null)
            {
                var next = cur.Next;
                cur.Prev = null;
                cur.Next = null;
                cur = next;
            }
            _entries.Clear();
            _head = null;
            _tail = null;
            _totalDecodedBytes = 0L;
            Interlocked.Increment(ref _mutationVersion);
        }
    }

    private int EvictToFitLocked(EntryNode? keepNode)
    {
        var evicted = 0;
        while (_totalDecodedBytes > _maxDecodedBytes && _tail is not null)
        {
            var victim = _tail;
            if (ReferenceEquals(victim, keepNode))
            {
                victim = victim.Prev;
                if (victim is null) break;
            }

            UnlinkLocked(victim);
            _entries.Remove(victim.Key);
            _totalDecodedBytes = Math.Max(0L, _totalDecodedBytes - victim.Image.ByteSize);
            _evictionCount++;
            evicted++;
        }
        return evicted;
    }

    private void InsertAtHeadLocked(EntryNode node)
    {
        node.Prev = null;
        node.Next = _head;
        if (_head is not null)
        {
            _head.Prev = node;
        }
        else
        {
            _tail = node;
        }
        _head = node;
    }

    private void MoveToHeadLocked(EntryNode node)
    {
        if (ReferenceEquals(_head, node)) return;
        UnlinkLocked(node);
        InsertAtHeadLocked(node);
    }

    private void UnlinkLocked(EntryNode node)
    {
        if (node.Prev is not null)
        {
            node.Prev.Next = node.Next;
        }
        else if (ReferenceEquals(_head, node))
        {
            _head = node.Next;
        }

        if (node.Next is not null)
        {
            node.Next.Prev = node.Prev;
        }
        else if (ReferenceEquals(_tail, node))
        {
            _tail = node.Prev;
        }

        node.Prev = null;
        node.Next = null;
    }

    private ImageKey AllocateUnusedKeyLocked()
    {
        while (true)
        {
            var candidate = _nextAutoKey++;
            if (candidate == 0UL) candidate = _nextAutoKey++;
            var key = new ImageKey(candidate);
            if (!_entries.ContainsKey(key))
            {
                return key;
            }
        }
    }
}
