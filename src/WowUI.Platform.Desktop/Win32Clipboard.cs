using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>Pure C# UTF-16 null-terminated buffer helpers shared by <see cref="Win32Clipboard"/> and unit tests.</summary>
public static class Win32ClipboardCodec
{
    /// <summary>Win32 clipboard format identifier for null-terminated UTF-16 text (<c>CF_UNICODETEXT</c>).</summary>
    public const uint CfUnicodeText = 13u;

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
/// Native AOT-safe Win32 Unicode text clipboard (<c>CF_UNICODETEXT</c>) using <see cref="LibraryImportAttribute"/>.
/// Handles transient clipboard lock contention via bounded retries and strictly follows Win32 <c>HGLOBAL</c> ownership rules.
/// </summary>
public sealed unsafe partial class Win32Clipboard : IClipboard
{
    private const int DefaultMaxOpenRetries = 5;

    private readonly nint _ownerHwnd;
    private readonly int _maxOpenRetries;

    public Win32Clipboard(nint ownerHwnd = 0, int maxOpenRetries = DefaultMaxOpenRetries)
    {
        _ownerHwnd = ownerHwnd;
        _maxOpenRetries = Math.Max(1, maxOpenRetries);
    }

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
