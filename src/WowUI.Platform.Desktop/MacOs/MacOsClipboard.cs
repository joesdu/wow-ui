using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Native AOT-safe macOS clipboard implementing <see cref="IClipboard"/> via AppKit <c>NSPasteboard</c>
/// (<c>public.utf8-plain-text</c>, <c>public.png</c>, and <c>public.tiff</c> -&gt; PNG via <c>NSBitmapImageRep</c>)
/// through <see cref="ObjCRuntime"/>.
/// </summary>
public sealed unsafe class MacOsClipboard : IClipboard
{
    /// <summary>Uniform Type Identifier for plain UTF-8 text on <c>NSPasteboard</c> (<c>NSPasteboardTypeString</c>).</summary>
    public const string PasteboardTypeUtf8String = "public.utf8-plain-text";

    /// <summary>Uniform Type Identifier for PNG image data on <c>NSPasteboard</c> (<c>NSPasteboardTypePNG</c>).</summary>
    public const string PasteboardTypePng = "public.png";

    /// <summary>Uniform Type Identifier for TIFF image data on <c>NSPasteboard</c> (<c>NSPasteboardTypeTIFF</c>).</summary>
    public const string PasteboardTypeTiff = "public.tiff";

    /// <summary>AppKit <c>NSBitmapImageFileTypePNG</c> enum value (4) used with <c>representationUsingType:properties:</c>.</summary>
    public const nuint BitmapImageFileTypePng = 4u;

    /// <inheritdoc />
    public bool IsImageSupported => OperatingSystem.IsMacOS();

    /// <summary>
    /// Selects the highest-priority supported image UTI from <paramref name="availableUtis"/>
    /// (preferring <c>public.png</c>, falling back to <c>public.tiff</c>; unit-testable on any OS).
    /// </summary>
    public static string? SelectPreferredImageUti(IEnumerable<string>? availableUtis)
    {
        if (availableUtis is null)
        {
            return null;
        }

        string? tiffMatch = null;
        foreach (var raw in availableUtis)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmed = raw.Trim();
            if (trimmed.Equals(PasteboardTypePng, StringComparison.OrdinalIgnoreCase))
            {
                return PasteboardTypePng;
            }
            if (tiffMatch is null && trimmed.Equals(PasteboardTypeTiff, StringComparison.OrdinalIgnoreCase))
            {
                tiffMatch = PasteboardTypeTiff;
            }
        }

        return tiffMatch;
    }

    /// <summary>Validates that <paramref name="payload"/> is a valid PNG byte stream with positive dimensions (unit-testable on any OS).</summary>
    public static bool TryValidatePngPayload(ReadOnlySpan<byte> payload, out int width, out int height)
        => ClipboardPngCodec.TryValidatePngHeader(payload, out width, out height);

    public bool TryGetText(out string text)
    {
        text = string.Empty;
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return false;

            var typeStr = ObjCRuntime.CreateNSString(PasteboardTypeUtf8String);
            var nsText = ObjCRuntime.SendIntPtr(pb, ObjCRuntime.Sel("stringForType:"), typeStr);
            if (nsText == 0) return false;

            var decoded = ObjCRuntime.ReadNSString(nsText);
            if (decoded is null) return false;

            text = decoded;
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return false;

            _ = ObjCRuntime.SendNInt(pb, ObjCRuntime.Sel("clearContents"));
            var nsText = ObjCRuntime.CreateNSString(text);
            var typeStr = ObjCRuntime.CreateNSString(PasteboardTypeUtf8String);
            return ObjCRuntime.SendBool(pb, ObjCRuntime.Sel("setString:forType:"), nsText, typeStr) != 0;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool Clear()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return false;

            _ = ObjCRuntime.SendNInt(pb, ObjCRuntime.Sel("clearContents"));
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> HasImageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult(false);
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return ValueTask.FromResult(false);

            return ValueTask.FromResult(FindAvailableImageType(pb) != 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public ValueTask<ClipboardImageReadResult> GetImageAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Cancelled());
        }

        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Unsupported("macOS clipboard requires macOS."));
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.Failed("Failed to acquire NSPasteboard.generalPasteboard."));
            }

            if (FindAvailableImageType(pb) == 0)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.NoImage());
            }

            var selDataForType = ObjCRuntime.Sel("dataForType:");

            // 1. Prefer lossless public.png directly.
            var pngType = ObjCRuntime.CreateNSString(PasteboardTypePng);
            var pngDataObj = ObjCRuntime.SendIntPtr(pb, selDataForType, pngType);
            if (pngDataObj != 0 && TryCopyNSDataBytes(pngDataObj, out var pngBytes)
                && TryValidatePngPayload(pngBytes, out var pngW, out var pngH))
            {
                return ValueTask.FromResult(
                    ClipboardImageReadResult.Ok(ClipboardImage.FromOwned(pngBytes, ClipboardImageFormat.Png, pngW, pngH, "image/png")));
            }

            // 2. Fallback to public.tiff -> PNG via NSBitmapImageRep.representationUsingType:properties:.
            var tiffType = ObjCRuntime.CreateNSString(PasteboardTypeTiff);
            var tiffDataObj = ObjCRuntime.SendIntPtr(pb, selDataForType, tiffType);
            if (tiffDataObj == 0)
            {
                return ValueTask.FromResult(pngDataObj == 0
                    ? ClipboardImageReadResult.NoImage()
                    : ClipboardImageReadResult.Failed("Failed to read valid PNG data from NSPasteboard."));
            }

            var repClass = ObjCRuntime.GetClass("NSBitmapImageRep");
            if (repClass == 0)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.Failed("NSBitmapImageRep class is unavailable."));
            }

            var rep = ObjCRuntime.SendIntPtr(repClass, ObjCRuntime.Sel("imageRepWithData:"), tiffDataObj);
            if (rep == 0)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.Failed("Failed to decode macOS pasteboard TIFF image via NSBitmapImageRep."));
            }

            var dictClass = ObjCRuntime.GetClass("NSDictionary");
            var emptyDict = dictClass != 0 ? ObjCRuntime.SendIntPtr(dictClass, ObjCRuntime.Sel("dictionary")) : 0;
            var convertedPngObj = ObjCRuntime.SendIntPtr(
                rep,
                ObjCRuntime.Sel("representationUsingType:properties:"),
                BitmapImageFileTypePng,
                emptyDict);

            if (convertedPngObj != 0 && TryCopyNSDataBytes(convertedPngObj, out var convertedPngBytes)
                && TryValidatePngPayload(convertedPngBytes, out var tiffW, out var tiffH))
            {
                return ValueTask.FromResult(
                    ClipboardImageReadResult.Ok(ClipboardImage.FromOwned(convertedPngBytes, ClipboardImageFormat.Png, tiffW, tiffH, "image/png")));
            }

            return ValueTask.FromResult(
                ClipboardImageReadResult.Failed("Failed to convert macOS pasteboard TIFF image to PNG."));
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public ValueTask<ClipboardImageWriteResult> SetImageAsync(ClipboardImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Cancelled());
        }

        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Unsupported("macOS clipboard requires macOS."));
        }

        if (!ClipboardPngCodec.TryEnsurePngBytes(image, out var pngBytes, out _, out _, out var error))
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Failed(error));
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0)
            {
                return ValueTask.FromResult(ClipboardImageWriteResult.Failed("Failed to acquire NSPasteboard.generalPasteboard."));
            }

            var nsDataClass = ObjCRuntime.GetClass("NSData");
            if (nsDataClass == 0)
            {
                return ValueTask.FromResult(ClipboardImageWriteResult.Failed("NSData class is unavailable."));
            }

            nint nsData;
            fixed (byte* pBytes = pngBytes)
            {
                nsData = ObjCRuntime.SendIntPtr(
                    nsDataClass,
                    ObjCRuntime.Sel("dataWithBytes:length:"),
                    (nint)pBytes,
                    (nuint)pngBytes.Length);
            }

            if (nsData == 0)
            {
                return ValueTask.FromResult(ClipboardImageWriteResult.Failed("Failed to allocate NSData for PNG clipboard payload."));
            }

            _ = ObjCRuntime.SendNInt(pb, ObjCRuntime.Sel("clearContents"));
            var pngType = ObjCRuntime.CreateNSString(PasteboardTypePng);
            var ok = ObjCRuntime.SendBool(pb, ObjCRuntime.Sel("setData:forType:"), nsData, pngType) != 0;
            return ValueTask.FromResult(ok
                ? ClipboardImageWriteResult.Ok()
                : ClipboardImageWriteResult.Failed("NSPasteboard.setData:forType: failed for public.png."));
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    private static nint FindAvailableImageType(nint pb)
    {
        var nsArrayClass = ObjCRuntime.GetClass("NSArray");
        if (nsArrayClass == 0) return 0;

        var types = stackalloc nint[2];
        types[0] = ObjCRuntime.CreateNSString(PasteboardTypePng);
        types[1] = ObjCRuntime.CreateNSString(PasteboardTypeTiff);
        var typesArray = ObjCRuntime.SendIntPtr(
            nsArrayClass,
            ObjCRuntime.Sel("arrayWithObjects:count:"),
            (nint)types,
            (nint)2);
        return typesArray != 0
            ? ObjCRuntime.SendIntPtr(pb, ObjCRuntime.Sel("availableTypeFromArray:"), typesArray)
            : 0;
    }

    private static bool TryCopyNSDataBytes(nint nsData, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (nsData == 0) return false;

        var length = ObjCRuntime.SendNUInt(nsData, ObjCRuntime.Sel("length"));
        if (length == 0 || length > (nuint)ClipboardPngCodec.MaxDecodedPixelBytes || length > (nuint)int.MaxValue)
        {
            return false;
        }

        var ptr = ObjCRuntime.SendIntPtr(nsData, ObjCRuntime.Sel("bytes"));
        if (ptr == 0)
        {
            return false;
        }

        var buffer = new byte[(int)length];
        new ReadOnlySpan<byte>((void*)ptr, (int)length).CopyTo(buffer);
        bytes = buffer;
        return true;
    }

    private static nint GetGeneralPasteboard()
    {
        var pbClass = ObjCRuntime.GetClass("NSPasteboard");
        return pbClass == 0 ? 0 : ObjCRuntime.SendIntPtr(pbClass, ObjCRuntime.Sel("generalPasteboard"));
    }
}
