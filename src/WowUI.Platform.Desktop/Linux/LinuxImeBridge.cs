using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>Linux IME protocol mode handled by <see cref="LinuxImeBridge"/>.</summary>
public enum LinuxImeProtocol : byte
{
    Xim = 1,
    WaylandTextInputV3 = 2
}

/// <summary>Physical integer cursor rectangle sent to Wayland <c>zwp_text_input_v3.set_cursor_rectangle</c> or XIM <c>XNSpotLocation</c>.</summary>
public readonly record struct LinuxImeCursorRect(int X, int Y, int Width, int Height);

/// <summary>
/// Linux IME bridge implementing <see cref="IImeBridge"/> for both Wayland <c>zwp_text_input_v3</c>
/// (with double-buffered <c>preedit_string</c>/<c>commit_string</c> -&gt; atomic <c>done(serial)</c> semantics)
/// and X11 XIM (<c>XIC</c> preedit start/draw/done + commit).
/// </summary>
public sealed class LinuxImeBridge : IImeBridge, IDisposable
{
    private readonly INativeDesktopWindow? _window;
    private string? _pendingWaylandPreedit;
    private int _pendingWaylandCursorBegin;
    private bool _hasPendingWaylandPreedit;
    private string? _pendingWaylandCommit;
    private bool _hasPendingWaylandCommit;
    private uint _lastDoneSerial;
    private bool _disposed;

    public LinuxImeBridge(
        LinuxImeProtocol protocol = LinuxImeProtocol.WaylandTextInputV3,
        INativeDesktopWindow? window = null)
    {
        Protocol = protocol;
        _window = window;
    }

    public LinuxImeProtocol Protocol { get; }
    public bool IsTextInputActive { get; private set; }
    public bool IsComposing { get; private set; }
    public LayoutRect CaretRect { get; private set; }
    public uint LastWaylandDoneSerial => _lastDoneSerial;
    public int CursorRectUpdateCount { get; private set; }

    public event Action? CompositionStarted;
    public event Action<ImeCompositionUpdate>? CompositionUpdated;
    public event Action<string>? CompositionCommitted;
    public event Action? CompositionEnded;

    public void BeginTextInput(LayoutRect caretRect)
    {
        if (_disposed) return;
        IsTextInputActive = true;
        CaretRect = caretRect;
        CursorRectUpdateCount++;
        _window?.UpdateImeWindowPosition(caretRect);
    }

    public void EndTextInput()
    {
        if (_disposed) return;
        if (IsComposing)
        {
            IsComposing = false;
            ForwardWindowEnded();
            CompositionEnded?.Invoke();
        }
        ResetWaylandPending();
        IsTextInputActive = false;
    }

    public void UpdateCaretRect(LayoutRect caretRect)
    {
        if (_disposed) return;
        CaretRect = caretRect;
        CursorRectUpdateCount++;
        _window?.UpdateImeWindowPosition(caretRect);
    }

    /// <summary>Converts a logical caret rectangle to surface/physical coordinates for Wayland or XIM candidate placement.</summary>
    public static LinuxImeCursorRect ComputeCursorRect(LayoutRect logicalCaretRect, float scaleFactor)
    {
        var scale = MathF.Max(0.5f, scaleFactor);
        return new LinuxImeCursorRect(
            X: Math.Max(0, (int)MathF.Round(logicalCaretRect.X * scale)),
            Y: Math.Max(0, (int)MathF.Round(logicalCaretRect.Y * scale)),
            Width: Math.Max(1, (int)MathF.Round(MathF.Max(1f, logicalCaretRect.Width) * scale)),
            Height: Math.Max(1, (int)MathF.Round(MathF.Max(1f, logicalCaretRect.Height) * scale)));
    }

    /// <summary>Buffers a Wayland <c>zwp_text_input_v3.preedit_string</c> event until <see cref="HandleWaylandDone"/> fires.</summary>
    public void HandleWaylandPreeditString(string? text, int cursorBegin, int cursorEnd)
    {
        if (_disposed) return;
        _ = cursorEnd;
        _pendingWaylandPreedit = text;
        _pendingWaylandCursorBegin = cursorBegin;
        _hasPendingWaylandPreedit = true;
    }

    /// <summary>Buffers a Wayland <c>zwp_text_input_v3.commit_string</c> event until <see cref="HandleWaylandDone"/> fires.</summary>
    public void HandleWaylandCommitString(string? text)
    {
        if (_disposed) return;
        _pendingWaylandCommit = text;
        _hasPendingWaylandCommit = true;
    }

    /// <summary>
    /// Atomically applies buffered Wayland <c>zwp_text_input_v3</c> commit and preedit state upon receiving <c>done(serial)</c>.
    /// Per protocol spec, <c>commit_string</c> applies before the next <c>preedit_string</c>.
    /// </summary>
    public void HandleWaylandDone(uint serial)
    {
        if (_disposed) return;
        _lastDoneSerial = serial;

        var commit = _hasPendingWaylandCommit ? _pendingWaylandCommit : null;
        var hasPreedit = _hasPendingWaylandPreedit;
        var preedit = _pendingWaylandPreedit;
        var cursorBegin = _pendingWaylandCursorBegin;
        ResetWaylandPending();

        if (!string.IsNullOrEmpty(commit))
        {
            ForwardWindowCommitted(commit);
            CompositionCommitted?.Invoke(commit);
        }

        if (hasPreedit && !string.IsNullOrEmpty(preedit))
        {
            if (!IsComposing)
            {
                IsComposing = true;
                ForwardWindowStarted();
                CompositionStarted?.Invoke();
            }

            // Wayland cursor_begin is a UTF-8 byte offset; convert cleanly to UTF-16 char index.
            var charIndex = Utf8ByteOffsetToCharIndex(preedit, cursorBegin);
            var update = new ImeCompositionUpdate(preedit, charIndex);
            ForwardWindowUpdated(update);
            CompositionUpdated?.Invoke(update);
        }
        else if (IsComposing)
        {
            IsComposing = false;
            ForwardWindowEnded();
            CompositionEnded?.Invoke();
        }
    }

    /// <summary>Handles X11 XIM <c>PreeditStartCallback</c>.</summary>
    public void HandleXimPreeditStart()
    {
        if (_disposed || IsComposing) return;
        IsComposing = true;
        ForwardWindowStarted();
        CompositionStarted?.Invoke();
    }

    /// <summary>Handles X11 XIM <c>PreeditDrawCallback</c>.</summary>
    public void HandleXimPreeditDraw(string text, int caretIndex)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed) return;

        if (!IsComposing)
        {
            IsComposing = true;
            ForwardWindowStarted();
            CompositionStarted?.Invoke();
        }

        var update = new ImeCompositionUpdate(text, Math.Clamp(caretIndex, 0, text.Length));
        ForwardWindowUpdated(update);
        CompositionUpdated?.Invoke(update);
    }

    /// <summary>Handles X11 XIM <c>Xutf8LookupString</c> committed text.</summary>
    public void HandleXimCommit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed) return;
        if (text.Length > 0)
        {
            ForwardWindowCommitted(text);
            CompositionCommitted?.Invoke(text);
        }
    }

    /// <summary>Handles X11 XIM <c>PreeditDoneCallback</c>.</summary>
    public void HandleXimPreeditDone()
    {
        if (_disposed) return;
        if (IsComposing)
        {
            IsComposing = false;
            ForwardWindowEnded();
            CompositionEnded?.Invoke();
        }
    }

    private void ResetWaylandPending()
    {
        _pendingWaylandPreedit = null;
        _pendingWaylandCursorBegin = 0;
        _hasPendingWaylandPreedit = false;
        _pendingWaylandCommit = null;
        _hasPendingWaylandCommit = false;
    }

    private void ForwardWindowStarted()
    {
        if (_window is LinuxWaylandWindow wl) wl.ForwardImeStarted();
        else if (_window is LinuxX11Window x11) x11.ForwardImeStarted();
    }

    private void ForwardWindowUpdated(ImeCompositionUpdate update)
    {
        if (_window is LinuxWaylandWindow wl) wl.ForwardImeUpdated(update);
        else if (_window is LinuxX11Window x11) x11.ForwardImeUpdated(update);
    }

    private void ForwardWindowCommitted(string text)
    {
        if (_window is LinuxWaylandWindow wl) wl.ForwardImeCommitted(text);
        else if (_window is LinuxX11Window x11) x11.ForwardImeCommitted(text);
    }

    private void ForwardWindowEnded()
    {
        if (_window is LinuxWaylandWindow wl) wl.ForwardImeEnded();
        else if (_window is LinuxX11Window x11) x11.ForwardImeEnded();
    }

    private static int Utf8ByteOffsetToCharIndex(string text, int byteOffset)
    {
        if (byteOffset <= 0 || text.Length == 0) return 0;

        var bytesSoFar = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            int charBytes;
            if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                charBytes = 4;
                if (bytesSoFar + charBytes > byteOffset) return i;
                bytesSoFar += charBytes;
                i++;
                continue;
            }

            charBytes = ch <= 0x7F ? 1 : (ch <= 0x7FF ? 2 : 3);
            if (bytesSoFar + charBytes > byteOffset) return i;
            bytesSoFar += charBytes;
        }

        return text.Length;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ResetWaylandPending();
        IsComposing = false;
        IsTextInputActive = false;
    }
}
