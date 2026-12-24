using System.Buffers.Binary;

namespace WowUI.Platform.Abstractions;

/// <summary>Encoded container format of an image payload exchanged through <see cref="IClipboard"/>.</summary>
public enum ClipboardImageFormat : byte
{
    Unknown = 0,
    Png = 1,
    Jpeg = 2,
    Webp = 3,
    Bmp = 4,
    Gif = 5,
    Tiff = 6
}

/// <summary>Outcome status of an asynchronous clipboard image operation.</summary>
public enum ClipboardImageStatus : byte
{
    /// <summary>The clipboard image operation succeeded.</summary>
    Success = 0,

    /// <summary>The active platform or clipboard backend does not support image operations.</summary>
    Unsupported = 1,

    /// <summary>The clipboard is empty or currently contains only non-image data (such as plain text).</summary>
    NoImage = 2,

    /// <summary>The operation was cancelled via its <see cref="CancellationToken"/>.</summary>
    Cancelled = 3,

    /// <summary>The operation failed due to an OS clipboard lock, I/O error, or image codec failure.</summary>
    Failed = 4
}

/// <summary>
/// Immutable, defensively copied encoded image payload for <see cref="IClipboard"/> read/write operations
/// (prioritizing PNG with optional pixel dimensions and canonical MIME type metadata).
/// </summary>
public sealed class ClipboardImage
{
    private readonly byte[] _bytes;

    /// <summary>Creates an immutable clipboard image by defensively copying <paramref name="bytes"/>.</summary>
    public ClipboardImage(
        ReadOnlySpan<byte> bytes,
        ClipboardImageFormat format = ClipboardImageFormat.Png,
        int? width = null,
        int? height = null,
        string? mimeType = null)
        : this(CopyAndValidate(bytes), format, width, height, mimeType, takeOwnership: true)
    {
    }

    /// <summary>Creates an immutable clipboard image by defensively copying <paramref name="bytes"/>.</summary>
    public ClipboardImage(
        byte[] bytes,
        ClipboardImageFormat format = ClipboardImageFormat.Png,
        int? width = null,
        int? height = null,
        string? mimeType = null)
        : this(
            CopyAndValidate((bytes ?? throw new ArgumentNullException(nameof(bytes))).AsSpan()),
            format,
            width,
            height,
            mimeType,
            takeOwnership: true)
    {
    }

    private ClipboardImage(
        byte[] ownedBytes,
        ClipboardImageFormat format,
        int? width,
        int? height,
        string? mimeType,
        bool takeOwnership)
    {
        if (ownedBytes.Length == 0)
        {
            throw new ArgumentException("Clipboard image byte payload cannot be empty.", nameof(ownedBytes));
        }

        if (width.HasValue && width.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Image width must be positive when specified.");
        }

        if (height.HasValue && height.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Image height must be positive when specified.");
        }

        _bytes = takeOwnership ? ownedBytes : ownedBytes.ToArray();

        var resolvedFormat = format == ClipboardImageFormat.Unknown ? DetectFormat(_bytes) : format;
        int? resolvedWidth = width;
        int? resolvedHeight = height;

        if ((!resolvedWidth.HasValue || !resolvedHeight.HasValue)
            && TryProbeDimensions(_bytes, out var probedW, out var probedH, out var probedFormat))
        {
            if (resolvedFormat == ClipboardImageFormat.Unknown)
            {
                resolvedFormat = probedFormat;
            }
            resolvedWidth ??= probedW;
            resolvedHeight ??= probedH;
        }

        Format = resolvedFormat;
        Width = resolvedWidth;
        Height = resolvedHeight;
        MimeType = !string.IsNullOrWhiteSpace(mimeType) ? mimeType.Trim() : GetMimeType(resolvedFormat);
    }

    /// <summary>Creates a <see cref="ClipboardImage"/> from PNG-encoded bytes (defensively copied).</summary>
    public static ClipboardImage FromPng(ReadOnlySpan<byte> pngBytes, int? width = null, int? height = null)
        => new(pngBytes, ClipboardImageFormat.Png, width, height, "image/png");

    /// <summary>Creates a <see cref="ClipboardImage"/> taking ownership of a newly allocated internal buffer.</summary>
    internal static ClipboardImage FromOwned(
        byte[] ownedBytes,
        ClipboardImageFormat format = ClipboardImageFormat.Png,
        int? width = null,
        int? height = null,
        string? mimeType = null)
        => new(ownedBytes, format, width, height, mimeType, takeOwnership: true);

    /// <summary>Read-only memory view over the encoded image bytes.</summary>
    public ReadOnlyMemory<byte> Bytes => _bytes;

    /// <summary>Read-only span over the encoded image bytes.</summary>
    public ReadOnlySpan<byte> Span => _bytes;

    /// <summary>Byte length of the encoded image payload.</summary>
    public int ByteLength => _bytes.Length;

    /// <summary>Container format of this image payload.</summary>
    public ClipboardImageFormat Format { get; }

    /// <summary>Canonical MIME type of this image payload (e.g. <c>"image/png"</c>).</summary>
    public string MimeType { get; }

    /// <summary>Pixel width of the image when known, or <see langword="null"/>.</summary>
    public int? Width { get; }

    /// <summary>Pixel height of the image when known, or <see langword="null"/>.</summary>
    public int? Height { get; }

    /// <summary>Returns a fresh copy of the encoded image bytes.</summary>
    public byte[] ToArray() => _bytes.ToArray();

    /// <summary>Maps a <see cref="ClipboardImageFormat"/> to its canonical MIME type string.</summary>
    public static string GetMimeType(ClipboardImageFormat format) => format switch
    {
        ClipboardImageFormat.Png => "image/png",
        ClipboardImageFormat.Jpeg => "image/jpeg",
        ClipboardImageFormat.Webp => "image/webp",
        ClipboardImageFormat.Bmp => "image/bmp",
        ClipboardImageFormat.Gif => "image/gif",
        ClipboardImageFormat.Tiff => "image/tiff",
        _ => "application/octet-stream"
    };

    /// <summary>Maps a MIME type string (such as <c>"image/png"</c> or <c>"image/x-MS-bmp"</c>) to a <see cref="ClipboardImageFormat"/>.</summary>
    public static bool TryParseMimeType(string? mimeType, out ClipboardImageFormat format)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            format = ClipboardImageFormat.Unknown;
            return false;
        }

        var trimmed = mimeType.Trim();
        var semi = trimmed.IndexOf(';');
        if (semi >= 0)
        {
            trimmed = trimmed[..semi].Trim();
        }

        if (trimmed.Equals("image/png", StringComparison.OrdinalIgnoreCase))
        {
            format = ClipboardImageFormat.Png;
            return true;
        }
        if (trimmed.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("image/jpg", StringComparison.OrdinalIgnoreCase))
        {
            format = ClipboardImageFormat.Jpeg;
            return true;
        }
        if (trimmed.Equals("image/webp", StringComparison.OrdinalIgnoreCase))
        {
            format = ClipboardImageFormat.Webp;
            return true;
        }
        if (trimmed.Equals("image/bmp", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("image/x-bmp", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("image/x-ms-bmp", StringComparison.OrdinalIgnoreCase))
        {
            format = ClipboardImageFormat.Bmp;
            return true;
        }
        if (trimmed.Equals("image/gif", StringComparison.OrdinalIgnoreCase))
        {
            format = ClipboardImageFormat.Gif;
            return true;
        }
        if (trimmed.Equals("image/tiff", StringComparison.OrdinalIgnoreCase))
        {
            format = ClipboardImageFormat.Tiff;
            return true;
        }

        format = ClipboardImageFormat.Unknown;
        return false;
    }

    /// <summary>Sniffs the container format from leading container magic bytes without decoding pixels.</summary>
    public static ClipboardImageFormat DetectFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8
            && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
            && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
        {
            return ClipboardImageFormat.Png;
        }

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return ClipboardImageFormat.Jpeg;
        }

        if (data.Length >= 12
            && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
            && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
        {
            return ClipboardImageFormat.Webp;
        }

        if (data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M')
        {
            return ClipboardImageFormat.Bmp;
        }

        if (data.Length >= 6
            && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'8'
            && (data[4] == (byte)'7' || data[4] == (byte)'9') && data[5] == (byte)'a')
        {
            return ClipboardImageFormat.Gif;
        }

        if (data.Length >= 4
            && ((data[0] == 0x49 && data[1] == 0x49 && data[2] == 0x2A && data[3] == 0x00)
                || (data[0] == 0x4D && data[1] == 0x4D && data[2] == 0x00 && data[3] == 0x2A)))
        {
            return ClipboardImageFormat.Tiff;
        }

        return ClipboardImageFormat.Unknown;
    }

    /// <summary>
    /// Reads image pixel dimensions and format from lightweight container headers (PNG IHDR, BMP, GIF)
    /// without invoking a full pixel decoder or pulling heavy codecs into AOT builds.
    /// </summary>
    public static bool TryProbeDimensions(
        ReadOnlySpan<byte> data,
        out int width,
        out int height,
        out ClipboardImageFormat format)
    {
        width = 0;
        height = 0;
        format = DetectFormat(data);

        switch (format)
        {
            case ClipboardImageFormat.Png:
                if (data.Length >= 24
                    && BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4)) >= 13u
                    && data[12] == (byte)'I' && data[13] == (byte)'H' && data[14] == (byte)'D' && data[15] == (byte)'R')
                {
                    var w = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
                    var h = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
                    if (w > 0 && h > 0)
                    {
                        width = w;
                        height = h;
                        return true;
                    }
                }
                return false;

            case ClipboardImageFormat.Bmp:
                if (data.Length >= 26)
                {
                    var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(14, 4));
                    if (headerSize == 12u)
                    {
                        var w = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(18, 2));
                        var h = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(20, 2));
                        if (w > 0 && h > 0)
                        {
                            width = w;
                            height = h;
                            return true;
                        }
                    }
                    else if (headerSize >= 40u)
                    {
                        var w = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(18, 4));
                        var rawH = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(22, 4));
                        if (w > 0 && rawH != 0 && rawH != int.MinValue)
                        {
                            width = w;
                            height = Math.Abs(rawH);
                            return true;
                        }
                    }
                }
                return false;

            case ClipboardImageFormat.Gif:
                if (data.Length >= 10)
                {
                    var w = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
                    var h = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
                    if (w > 0 && h > 0)
                    {
                        width = w;
                        height = h;
                        return true;
                    }
                }
                return false;

            default:
                return false;
        }
    }

    private static byte[] CopyAndValidate(ReadOnlySpan<byte> source)
    {
        if (source.IsEmpty)
        {
            throw new ArgumentException("Clipboard image byte payload cannot be empty.", nameof(source));
        }

        return source.ToArray();
    }
}

/// <summary>Structured result returned by <see cref="IClipboard.GetImageAsync"/>.</summary>
public readonly record struct ClipboardImageReadResult(
    ClipboardImageStatus Status,
    ClipboardImage? Image = null,
    string? ErrorMessage = null)
{
    /// <summary>True when an image was read successfully and <see cref="Image"/> is non-null.</summary>
    public bool IsSuccess => Status == ClipboardImageStatus.Success && Image is not null;

    /// <summary>True when the clipboard backend does not support reading images.</summary>
    public bool IsUnsupported => Status == ClipboardImageStatus.Unsupported;

    /// <summary>True when the clipboard was empty or held only non-image data.</summary>
    public bool IsNoImage => Status == ClipboardImageStatus.NoImage;

    /// <summary>True when the read operation was cancelled via its <see cref="CancellationToken"/>.</summary>
    public bool IsCancelled => Status == ClipboardImageStatus.Cancelled;

    /// <summary>True when reading or decoding the clipboard image failed.</summary>
    public bool IsFailed => Status == ClipboardImageStatus.Failed;

    /// <summary>Creates a successful image read result.</summary>
    public static ClipboardImageReadResult Ok(ClipboardImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new ClipboardImageReadResult(ClipboardImageStatus.Success, image, null);
    }

    /// <summary>Creates an <see cref="ClipboardImageStatus.Unsupported"/> result.</summary>
    public static ClipboardImageReadResult Unsupported(string? message = null)
        => new(ClipboardImageStatus.Unsupported, null, message);

    /// <summary>Creates a <see cref="ClipboardImageStatus.NoImage"/> result.</summary>
    public static ClipboardImageReadResult NoImage()
        => new(ClipboardImageStatus.NoImage, null, null);

    /// <summary>Creates a <see cref="ClipboardImageStatus.Cancelled"/> result.</summary>
    public static ClipboardImageReadResult Cancelled()
        => new(ClipboardImageStatus.Cancelled, null, null);

    /// <summary>Creates a <see cref="ClipboardImageStatus.Failed"/> result with an optional error detail.</summary>
    public static ClipboardImageReadResult Failed(string? message = null)
        => new(ClipboardImageStatus.Failed, null, message);
}

/// <summary>Structured result returned by <see cref="IClipboard.SetImageAsync"/>.</summary>
public readonly record struct ClipboardImageWriteResult(
    ClipboardImageStatus Status,
    string? ErrorMessage = null)
{
    /// <summary>True when the image was written to the clipboard successfully.</summary>
    public bool IsSuccess => Status == ClipboardImageStatus.Success;

    /// <summary>True when the clipboard backend does not support writing images.</summary>
    public bool IsUnsupported => Status == ClipboardImageStatus.Unsupported;

    /// <summary>True when the write operation was cancelled via its <see cref="CancellationToken"/>.</summary>
    public bool IsCancelled => Status == ClipboardImageStatus.Cancelled;

    /// <summary>True when encoding or writing the clipboard image failed.</summary>
    public bool IsFailed => Status == ClipboardImageStatus.Failed;

    /// <summary>Creates a successful image write result.</summary>
    public static ClipboardImageWriteResult Ok()
        => new(ClipboardImageStatus.Success, null);

    /// <summary>Creates an <see cref="ClipboardImageStatus.Unsupported"/> result.</summary>
    public static ClipboardImageWriteResult Unsupported(string? message = null)
        => new(ClipboardImageStatus.Unsupported, message);

    /// <summary>Creates a <see cref="ClipboardImageStatus.Cancelled"/> result.</summary>
    public static ClipboardImageWriteResult Cancelled()
        => new(ClipboardImageStatus.Cancelled, null);

    /// <summary>Creates a <see cref="ClipboardImageStatus.Failed"/> result with an optional error detail.</summary>
    public static ClipboardImageWriteResult Failed(string? message = null)
        => new(ClipboardImageStatus.Failed, message);
}
