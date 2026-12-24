using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>Pure C# UTF-16 null-terminated buffer and Win32 format constants shared by <see cref="Win32Clipboard"/> and unit tests.</summary>
public static class Win32ClipboardCodec
{
    /// <summary>Win32 clipboard format identifier for null-terminated UTF-16 text (<c>CF_UNICODETEXT</c>).</summary>
    public const uint CfUnicodeText = 13u;

    /// <summary>Win32 clipboard format identifier for device-independent bitmap (<c>CF_DIB</c>).</summary>
    public const uint CfDib = Win32DibCodec.CfDib;

    /// <summary>Win32 clipboard format identifier for version 5 device-independent bitmap (<c>CF_DIBV5</c>).</summary>
    public const uint CfDibV5 = Win32DibCodec.CfDibV5;

    /// <summary>Win32 registered clipboard format name for lossless PNG (<c>"PNG"</c>).</summary>
    public const string PngFormatName = Win32DibCodec.PngFormatName;

    /// <summary>Alternate Win32 registered clipboard format name for PNG (<c>"image/png"</c>).</summary>
    public const string ImagePngFormatName = Win32DibCodec.ImagePngFormatName;

    /// <summary>Win32 global heap allocation flag required by <c>SetClipboardData</c> (<c>GMEM_MOVEABLE</c>).</summary>
    public const uint GmemMoveable = 0x0002u;

    /// <summary>Returns the required UTF-16 buffer byte length (including trailing NUL terminator).</summary>
    public static nuint GetRequiredByteCount(int charLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(charLength);
        return checked(((nuint)charLength + 1u) * sizeof(char));
    }

    /// <summary>Copies <paramref name="text"/> into <paramref name="destination"/> followed by a trailing UTF-16 NUL terminator.</summary>
    public static int EncodeUtf16NullTerminated(ReadOnlySpan<char> text, Span<char> destination)
    {
        var required = text.Length + 1;
        if (destination.Length < required)
        {
            throw new ArgumentException($"Destination span must hold at least {required} UTF-16 code units.", nameof(destination));
        }

        text.CopyTo(destination);
        destination[text.Length] = '\0';
        return required;
    }

    /// <summary>
    /// Decodes a bounded UTF-16 buffer from a Win32 <c>CF_UNICODETEXT</c> global memory block,
    /// stopping at the first NUL terminator (or at <paramref name="buffer"/> length if unterminated).
    /// </summary>
    public static string DecodeUtf16NullTerminated(ReadOnlySpan<char> buffer)
    {
        if (buffer.IsEmpty)
        {
            return string.Empty;
        }

        var nulIndex = buffer.IndexOf('\0');
        var slice = nulIndex >= 0 ? buffer[..nulIndex] : buffer;
        return slice.IsEmpty ? string.Empty : new string(slice);
    }
}

/// <summary>
/// Native AOT-safe Win32 clipboard supporting Unicode text (<c>CF_UNICODETEXT</c>) and images
/// (registered <c>"PNG"</c>, <c>"image/png"</c>, <c>CF_DIBV5</c>, and <c>CF_DIB</c>) using <see cref="LibraryImportAttribute"/>.
/// Handles transient clipboard lock contention via bounded retries and strictly follows Win32 <c>HGLOBAL</c> ownership rules.
/// </summary>
public sealed unsafe partial class Win32Clipboard : IClipboard
{
    private const int DefaultMaxOpenRetries = 5;
    private static uint s_cfPng;
    private static uint s_cfImagePng;

    private readonly nint _ownerHwnd;
    private readonly int _maxOpenRetries;

    public Win32Clipboard(nint ownerHwnd = 0, int maxOpenRetries = DefaultMaxOpenRetries)
    {
        _ownerHwnd = ownerHwnd;
        _maxOpenRetries = Math.Max(1, maxOpenRetries);
    }

    /// <inheritdoc />
    public bool IsImageSupported => OperatingSystem.IsWindows();

    public bool TryGetText(out string text)
    {
        text = string.Empty;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!TryOpenClipboard())
        {
            return false;
        }

        try
        {
            if (IsClipboardFormatAvailable(Win32ClipboardCodec.CfUnicodeText) == 0)
            {
                return false;
            }

            var handle = GetClipboardData(Win32ClipboardCodec.CfUnicodeText);
            if (handle == 0)
            {
                return false;
            }

            var byteSize = GlobalSize(handle);
            var maxChars = byteSize / sizeof(char);
            if (maxChars == 0 || maxChars > int.MaxValue)
            {
                return false;
            }

            var ptr = (char*)GlobalLock(handle);
            if (ptr == null)
            {
                return false;
            }

            try
            {
                var span = new ReadOnlySpan<char>(ptr, (int)maxChars);
                text = Win32ClipboardCodec.DecodeUtf16NullTerminated(span);
                return true;
            }
            finally
            {
                // Non-zero return indicates lock count > 0 or error; no action needed on release.
                _ = GlobalUnlock(handle);
            }
        }
        finally
        {
            _ = CloseClipboard();
        }
    }

    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!TryOpenClipboard())
        {
            return false;
        }

        try
        {
            if (EmptyClipboard() == 0)
            {
                return false;
            }

            var byteCount = Win32ClipboardCodec.GetRequiredByteCount(text.Length);
            var hGlobal = GlobalAlloc(Win32ClipboardCodec.GmemMoveable, byteCount);
            if (hGlobal == 0)
            {
                return false;
            }

            var ownershipTransferred = false;
            try
            {
                var dest = (char*)GlobalLock(hGlobal);
                if (dest == null)
                {
                    return false;
                }

                try
                {
                    _ = Win32ClipboardCodec.EncodeUtf16NullTerminated(text.AsSpan(), new Span<char>(dest, text.Length + 1));
                }
                finally
                {
                    _ = GlobalUnlock(hGlobal);
                }

                if (SetClipboardData(Win32ClipboardCodec.CfUnicodeText, hGlobal) == 0)
                {
                    return false;
                }

                // Ownership of hGlobal now belongs to the OS; do NOT call GlobalFree after success.
                ownershipTransferred = true;
                return true;
            }
            finally
            {
                if (!ownershipTransferred && hGlobal != 0)
                {
                    _ = GlobalFree(hGlobal);
                }
            }
        }
        finally
        {
            _ = CloseClipboard();
        }
    }

    public bool Clear()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!TryOpenClipboard())
        {
            return false;
        }

        try
        {
            return EmptyClipboard() != 0;
        }
        finally
        {
            _ = CloseClipboard();
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> HasImageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult(false);
        }

        var cfPng = GetRegisteredPngFormat();
        var cfImagePng = GetRegisteredImagePngFormat();
        var available = (cfPng != 0u && IsClipboardFormatAvailable(cfPng) != 0)
            || (cfImagePng != 0u && IsClipboardFormatAvailable(cfImagePng) != 0)
            || IsClipboardFormatAvailable(Win32ClipboardCodec.CfDibV5) != 0
            || IsClipboardFormatAvailable(Win32ClipboardCodec.CfDib) != 0;
        return ValueTask.FromResult(available);
    }

    /// <inheritdoc />
    public ValueTask<ClipboardImageReadResult> GetImageAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Cancelled());
        }

        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Unsupported("Win32 clipboard requires Windows."));
        }

        var cfPng = GetRegisteredPngFormat();
        var cfImagePng = GetRegisteredImagePngFormat();

        if (!TryOpenClipboardCancellable(cancellationToken, out var cancelled))
        {
            return ValueTask.FromResult(cancelled
                ? ClipboardImageReadResult.Cancelled()
                : ClipboardImageReadResult.Failed("Failed to open the Win32 clipboard."));
        }

        try
        {
            var hasPng = cfPng != 0u && IsClipboardFormatAvailable(cfPng) != 0;
            var hasImagePng = cfImagePng != 0u && IsClipboardFormatAvailable(cfImagePng) != 0;
            var hasDibV5 = IsClipboardFormatAvailable(Win32ClipboardCodec.CfDibV5) != 0;
            var hasDib = IsClipboardFormatAvailable(Win32ClipboardCodec.CfDib) != 0;

            if (!hasPng && !hasImagePng && !hasDibV5 && !hasDib)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.NoImage());
            }

            if (hasPng && TryReadClipboardBytes(cfPng, out var pngData)
                && ClipboardPngCodec.TryValidatePngHeader(pngData, out var pngW, out var pngH))
            {
                pngData = ClipboardPngCodec.TrimTrailingBytesAfterIend(pngData);
                return ValueTask.FromResult(
                    ClipboardImageReadResult.Ok(ClipboardImage.FromOwned(pngData, ClipboardImageFormat.Png, pngW, pngH, "image/png")));
            }

            if (hasImagePng && TryReadClipboardBytes(cfImagePng, out var imgPngData)
                && ClipboardPngCodec.TryValidatePngHeader(imgPngData, out var imgPngW, out var imgPngH))
            {
                imgPngData = ClipboardPngCodec.TrimTrailingBytesAfterIend(imgPngData);
                return ValueTask.FromResult(
                    ClipboardImageReadResult.Ok(ClipboardImage.FromOwned(imgPngData, ClipboardImageFormat.Png, imgPngW, imgPngH, "image/png")));
            }

            if (hasDibV5 && TryReadClipboardBytes(Win32ClipboardCodec.CfDibV5, out var dibV5Data)
                && Win32DibCodec.TryDecodeDibToPng(dibV5Data, out var dibV5Png, out var v5W, out var v5H))
            {
                return ValueTask.FromResult(
                    ClipboardImageReadResult.Ok(ClipboardImage.FromOwned(dibV5Png, ClipboardImageFormat.Png, v5W, v5H, "image/png")));
            }

            if (hasDib && TryReadClipboardBytes(Win32ClipboardCodec.CfDib, out var dibData)
                && Win32DibCodec.TryDecodeDibToPng(dibData, out var dibPng, out var dibW, out var dibH))
            {
                return ValueTask.FromResult(
                    ClipboardImageReadResult.Ok(ClipboardImage.FromOwned(dibPng, ClipboardImageFormat.Png, dibW, dibH, "image/png")));
            }

            return ValueTask.FromResult(
                ClipboardImageReadResult.Failed("Failed to read or decode image data from the Win32 clipboard."));
        }
        finally
        {
            _ = CloseClipboard();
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

        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Unsupported("Win32 clipboard requires Windows."));
        }

        // Prepare PNG, CF_DIBV5 (alpha-preserving), and CF_DIB (24-bit mspaint/GDI compatible) before locking the OS clipboard.
        byte[] pngBytes;
        byte[] rgba;
        int width;
        int height;

        var detected = ClipboardImage.DetectFormat(image.Span);
        if (detected == ClipboardImageFormat.Png)
        {
            if (!ClipboardPngCodec.TryDecodePngToRgba(image.Span, out rgba, out width, out height))
            {
                return ValueTask.FromResult(ClipboardImageWriteResult.Failed("Failed to decode PNG image payload for Win32 clipboard."));
            }

            pngBytes = image.ToArray();
        }
        else if (detected == ClipboardImageFormat.Bmp || image.Format == ClipboardImageFormat.Bmp)
        {
            if (!Win32DibCodec.TryDecodeBmpToRgba(image.Span, out rgba, out width, out height))
            {
                return ValueTask.FromResult(ClipboardImageWriteResult.Failed("Failed to decode BMP image payload for Win32 clipboard."));
            }

            pngBytes = ClipboardPngCodec.EncodeRgbaToPng(rgba, width, height);
        }
        else
        {
            return ValueTask.FromResult(
                ClipboardImageWriteResult.Failed($"Win32 clipboard write requires PNG or BMP image bytes (got {image.Format})."));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Cancelled());
        }

        var dibV5Bytes = Win32DibCodec.EncodeRgbaToDibV5(rgba, width, height);
        var dib24Bytes = Win32DibCodec.EncodeRgbaToDib24(rgba, width, height);
        var cfPng = GetRegisteredPngFormat();

        if (!TryOpenClipboardCancellable(cancellationToken, out var cancelled))
        {
            return ValueTask.FromResult(cancelled
                ? ClipboardImageWriteResult.Cancelled()
                : ClipboardImageWriteResult.Failed("Failed to open the Win32 clipboard."));
        }

        try
        {
            if (EmptyClipboard() == 0)
            {
                return ValueTask.FromResult(ClipboardImageWriteResult.Failed("EmptyClipboard failed."));
            }

            var wroteAny = false;
            if (cfPng != 0u && TrySetClipboardBytes(cfPng, pngBytes))
            {
                wroteAny = true;
            }

            if (TrySetClipboardBytes(Win32ClipboardCodec.CfDibV5, dibV5Bytes))
            {
                wroteAny = true;
            }

            if (TrySetClipboardBytes(Win32ClipboardCodec.CfDib, dib24Bytes))
            {
                wroteAny = true;
            }

            return ValueTask.FromResult(wroteAny
                ? ClipboardImageWriteResult.Ok()
                : ClipboardImageWriteResult.Failed("SetClipboardData failed for all image formats."));
        }
        finally
        {
            _ = CloseClipboard();
        }
    }

    private static uint GetRegisteredPngFormat()
    {
        var cached = Volatile.Read(ref s_cfPng);
        if (cached != 0u) return cached;

        fixed (char* pName = Win32ClipboardCodec.PngFormatName)
        {
            var registered = RegisterClipboardFormatW(pName);
            if (registered != 0u)
            {
                Volatile.Write(ref s_cfPng, registered);
            }
            return registered;
        }
    }

    private static uint GetRegisteredImagePngFormat()
    {
        var cached = Volatile.Read(ref s_cfImagePng);
        if (cached != 0u) return cached;

        fixed (char* pName = Win32ClipboardCodec.ImagePngFormatName)
        {
            var registered = RegisterClipboardFormatW(pName);
            if (registered != 0u)
            {
                Volatile.Write(ref s_cfImagePng, registered);
            }
            return registered;
        }
    }

    private static bool TryReadClipboardBytes(uint format, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        var handle = GetClipboardData(format);
        if (handle == 0)
        {
            return false;
        }

        var byteSize = GlobalSize(handle);
        if (byteSize == 0 || byteSize > (nuint)ClipboardPngCodec.MaxDecodedPixelBytes || byteSize > (nuint)int.MaxValue)
        {
            return false;
        }

        var ptr = (byte*)GlobalLock(handle);
        if (ptr == null)
        {
            return false;
        }

        try
        {
            var result = new byte[(int)byteSize];
            new ReadOnlySpan<byte>(ptr, (int)byteSize).CopyTo(result);
            bytes = result;
            return true;
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }
    }

    private static bool TrySetClipboardBytes(uint format, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return false;
        }

        var hGlobal = GlobalAlloc(Win32ClipboardCodec.GmemMoveable, (nuint)data.Length);
        if (hGlobal == 0)
        {
            return false;
        }

        var ownershipTransferred = false;
        try
        {
            var dest = (byte*)GlobalLock(hGlobal);
            if (dest == null)
            {
                return false;
            }

            try
            {
                data.CopyTo(new Span<byte>(dest, data.Length));
            }
            finally
            {
                _ = GlobalUnlock(hGlobal);
            }

            if (SetClipboardData(format, hGlobal) == 0)
            {
                return false;
            }

            // Ownership of hGlobal now belongs to the OS; do NOT call GlobalFree after success.
            ownershipTransferred = true;
            return true;
        }
        finally
        {
            if (!ownershipTransferred && hGlobal != 0)
            {
                _ = GlobalFree(hGlobal);
            }
        }
    }

    private bool TryOpenClipboard()
    {
        for (var attempt = 0; attempt < _maxOpenRetries; attempt++)
        {
            if (OpenClipboard(_ownerHwnd) != 0)
            {
                return true;
            }

            if (attempt + 1 < _maxOpenRetries)
            {
                Thread.Sleep(1);
            }
        }
        return false;
    }

    private bool TryOpenClipboardCancellable(CancellationToken cancellationToken, out bool cancelled)
    {
        cancelled = false;
        for (var attempt = 0; attempt < _maxOpenRetries; attempt++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                return false;
            }

            if (OpenClipboard(_ownerHwnd) != 0)
            {
                return true;
            }

            if (attempt + 1 < _maxOpenRetries)
            {
                Thread.Sleep(1);
            }
        }
        return false;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint RegisterClipboardFormatW(char* lpszFormat);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int OpenClipboard(nint hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetClipboardData(uint uFormat, nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial void* GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GlobalUnlock(nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalFree(nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nuint GlobalSize(nint hMem);
}
