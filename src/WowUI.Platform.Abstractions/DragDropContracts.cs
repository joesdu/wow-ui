using System.Text;
using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Lifecycle phase of an external OS or Browser drag-and-drop operation entering a WowUI window.</summary>
public enum ExternalDragPhase : byte
{
    Enter = 1,
    Over = 2,
    Leave = 3,
    Drop = 4
}

/// <summary>
/// Event payload raised by platform window hosts when an external OS or Browser drag enters, moves over,
/// leaves, or drops onto a window. Subscribers assign <see cref="ResultEffect"/> so the native platform
/// displays the matching cursor/feedback (<c>DROPEFFECT_*</c>, <c>NSDragOperation</c>, Wayland <c>dnd_action</c>,
/// or Browser <c>dataTransfer.dropEffect</c>).
/// </summary>
public sealed class ExternalDragEventArgs : EventArgs
{
    public ExternalDragEventArgs(
        ExternalDragPhase phase,
        float logicalX,
        float logicalY,
        DragDataTransfer data,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(data);
        Phase = phase;
        LogicalX = logicalX;
        LogicalY = logicalY;
        Data = data;
        Modifiers = modifiers;
    }

    /// <summary>Current external drag phase.</summary>
    public ExternalDragPhase Phase { get; }

    /// <summary>Logical X coordinate relative to the window client area.</summary>
    public float LogicalX { get; }

    /// <summary>Logical Y coordinate relative to the window client area.</summary>
    public float LogicalY { get; }

    /// <summary>Keyboard modifiers held during the drag operation.</summary>
    public KeyModifiers Modifiers { get; }

    /// <summary>External drag payload (files and/or text).</summary>
    public DragDataTransfer Data { get; }

    /// <summary>Negotiated drop effect written back by the host router for native OS feedback.</summary>
    public DragDropEffect ResultEffect { get; set; } = DragDropEffect.None;
}

/// <summary>
/// Pure C# RFC 2483 <c>text/uri-list</c> parser used by Linux Wayland (<c>wl_data_device</c>) and X11 (<c>XDND</c>)
/// drag-and-drop bridges (zero reflection, Native AOT safe, cross-platform testable).
/// </summary>
public static class UriListParser
{
    /// <summary>
    /// Parses an RFC 2483 <c>text/uri-list</c> string into decoded local file paths, ignoring blank lines and
    /// <c>#</c> comments, percent-decoding UTF-8 sequences, and stripping <c>file://</c> / <c>file://localhost</c>.
    /// </summary>
    public static IReadOnlyList<string> ParseLocalFilePaths(string? uriList)
    {
        if (string.IsNullOrWhiteSpace(uriList))
        {
            return Array.Empty<string>();
        }

        var results = new List<string>(4);
        var span = uriList.AsSpan();
        var start = 0;
        while (start < span.Length)
        {
            var lineEnd = span[start..].IndexOfAny('\r', '\n');
            ReadOnlySpan<char> line;
            if (lineEnd < 0)
            {
                line = span[start..];
                start = span.Length;
            }
            else
            {
                line = span.Slice(start, lineEnd);
                start += lineEnd + 1;
                if (start < span.Length && span[start - 1] == '\r' && span[start] == '\n')
                {
                    start++;
                }
            }

            line = line.Trim();
            if (line.IsEmpty || line[0] == '#') continue;

            if (TryParseFileUri(line, out var localPath))
            {
                results.Add(localPath);
            }
        }

        return results;
    }

    /// <summary>Parses a <c>text/uri-list</c> payload directly into <see cref="DroppedFile"/> descriptors.</summary>
    public static IReadOnlyList<DroppedFile> ParseDroppedFiles(string? uriList)
    {
        var paths = ParseLocalFilePaths(uriList);
        if (paths.Count == 0)
        {
            return Array.Empty<DroppedFile>();
        }

        var files = new DroppedFile[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            files[i] = DroppedFile.FromLocalPath(paths[i]);
        }
        return files;
    }

    /// <summary>Decodes a single <c>file://</c> URI into a local filesystem path.</summary>
    public static bool TryParseFileUri(ReadOnlySpan<char> uri, out string localPath)
    {
        const string scheme = "file://";
        if (!uri.StartsWith(scheme.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            localPath = string.Empty;
            return false;
        }

        var rest = uri[scheme.Length..];
        if (rest.StartsWith("localhost/".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            rest = rest["localhost".Length..];
        }

        if (rest.IsEmpty)
        {
            localPath = string.Empty;
            return false;
        }

        var decoded = DecodePercentUtf8(rest);
        // Convert Windows drive URI form "/C:/path" -> "C:/path"
        if (decoded.Length >= 3 && decoded[0] == '/' && char.IsAsciiLetter(decoded[1]) && decoded[2] == ':')
        {
            decoded = decoded[1..];
        }

        localPath = decoded;
        return decoded.Length > 0;
    }

    private static string DecodePercentUtf8(ReadOnlySpan<char> input)
    {
        if (input.IndexOf('%') < 0)
        {
            return input.ToString();
        }

        var bytes = new byte[Encoding.UTF8.GetMaxByteCount(input.Length)];
        var byteLen = 0;
        var i = 0;
        while (i < input.Length)
        {
            if (input[i] == '%' && i + 2 < input.Length
                && TryHexNibble(input[i + 1], out var hi)
                && TryHexNibble(input[i + 2], out var lo))
            {
                bytes[byteLen++] = (byte)((hi << 4) | lo);
                i += 3;
            }
            else
            {
                var written = Encoding.UTF8.GetBytes(input.Slice(i, 1), bytes.AsSpan(byteLen));
                byteLen += written;
                i++;
            }
        }
        return Encoding.UTF8.GetString(bytes, 0, byteLen);
    }

    private static bool TryHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9') { value = c - '0'; return true; }
        if (c is >= 'a' and <= 'f') { value = c - 'a' + 10; return true; }
        if (c is >= 'A' and <= 'F') { value = c - 'A' + 10; return true; }
        value = 0;
        return false;
    }
}
