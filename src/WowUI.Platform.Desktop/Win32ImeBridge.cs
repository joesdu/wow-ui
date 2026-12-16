using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Lock-free firewall capturing the first unhandled managed exception raised inside an
/// <c>[UnmanagedCallersOnly]</c> Win32 window procedure so it can be rethrown safely on the managed stack
/// without crossing the reverse P/Invoke boundary in Native AOT.
/// </summary>
public sealed class Win32CallbackExceptionTrap
{
    private ExceptionDispatchInfo? _pending;

    /// <summary>True when a callback exception is waiting to be rethrown.</summary>
    public bool HasPending => Volatile.Read(ref _pending) is not null;

    /// <summary>Captures <paramref name="exception"/> if no earlier exception is already pending.</summary>
    public void Capture(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _ = Interlocked.CompareExchange(ref _pending, ExceptionDispatchInfo.Capture(exception), null);
    }

    /// <summary>Clears and rethrows the captured exception with its original stack trace, if any.</summary>
    public void ThrowIfCaptured()
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        pending?.Throw();
    }
}

/// <summary>Blittable Win32 <c>POINT</c> structure (8 bytes) used by IMM32 forms.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32ImePoint
{
    public int X;
    public int Y;
}

/// <summary>Blittable Win32 <c>RECT</c> structure (16 bytes) used by IMM32 forms.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32ImeRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

/// <summary>Blittable Win32 <c>COMPOSITIONFORM</c> structure (28 bytes) passed to <c>ImmSetCompositionWindow</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32CompositionForm
{
    public uint Style;
    public Win32ImePoint CurrentPos;
    public Win32ImeRect Area;
}

/// <summary>Blittable Win32 <c>CANDIDATEFORM</c> structure (32 bytes) passed to <c>ImmSetCandidateWindow</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32CandidateForm
{
    public uint Index;
    public uint Style;
    public Win32ImePoint CurrentPos;
    public Win32ImeRect Area;
}

/// <summary>Decoded bitflags from a <c>WM_IME_COMPOSITION</c> <c>lParam</c>.</summary>
public readonly record struct Win32ImeCompositionFlags(
    bool HasResultString,
    bool HasCompositionString,
    bool HasCursorPosition,
    bool IsCancelOrClear);

/// <summary>Pure C# Win32 IMM32 message/buffer/coordinate helpers (unit-testable without OS windows).</summary>
public static class Win32ImeDecoder
{
    public const uint WmImeStartComposition = 0x010D;
    public const uint WmImeEndComposition = 0x010E;
    public const uint WmImeComposition = 0x010F;
    public const uint WmImeSetContext = 0x0281;

    /// <summary>Win32 <c>WM_IME_SETCONTEXT</c> flag controlling the default OS composition window.</summary>
    public const uint IscShowUiCompositionWindow = 0x8000_0000u;

    public const uint GcsCompStr = 0x0008;
    public const uint GcsCompAttr = 0x0010;
    public const uint GcsCompClause = 0x0020;
    public const uint GcsCursorPos = 0x0080;
    public const uint GcsResultStr = 0x0800;

    public const uint CfsPoint = 0x0002;
    public const uint CfsCandidatePos = 0x0040;
    public const uint CfsExclude = 0x0080;

    public const uint NiCompositionStr = 0x0015;
    public const uint CpsCancel = 0x0004;

    public const int ImmErrorNoData = -1;
    public const int ImmErrorGeneral = -2;

    /// <summary>Defensive cap on IMM32 string byte length (1 MiB) to guard against malformed IME driver responses.</summary>
    public const int MaxImeStringBytes = 1024 * 1024;

    /// <summary>Classifies the <c>GCS_*</c> flags carried in <c>WM_IME_COMPOSITION</c> <c>lParam</c>.</summary>
    public static Win32ImeCompositionFlags ClassifyCompositionFlags(nint lParam)
    {
        var flags = unchecked((uint)lParam);
        return new Win32ImeCompositionFlags(
            HasResultString: (flags & GcsResultStr) != 0,
            HasCompositionString: (flags & GcsCompStr) != 0,
            HasCursorPosition: (flags & GcsCursorPos) != 0,
            IsCancelOrClear: lParam == 0);
    }

    /// <summary>
    /// Filters <c>WM_IME_SETCONTEXT</c> <c>lParam</c>, clearing <c>ISC_SHOWUICOMPOSITIONWINDOW</c> (bit 31, without
    /// x64 sign-extension) when an inline preedit renderer is active so the OS candidate window still displays
    /// without a duplicate floating composition window.
    /// </summary>
    public static nint FilterSetContextLParam(nint lParam, bool hasInlinePreeditRenderer)
    {
        if (!hasInlinePreeditRenderer)
        {
            return lParam;
        }

        // Mask in unsigned nuint space so bit 31 clears cleanly on both 32-bit and 64-bit Windows without sign-extension.
        return unchecked((nint)((nuint)lParam & ~(nuint)IscShowUiCompositionWindow));
    }

    /// <summary>
    /// Computes whether <c>WM_IME_COMPOSITION</c> should be forwarded to <c>DefWindowProcW</c> and with which flags,
    /// strictly based on which payloads were actually delivered before callbacks ran:
    /// - When an inline preedit renderer is active, avoids leaking <c>GCS_COMPATTR</c>/<c>GCS_COMPCLAUSE</c> to
    ///   <c>DefWindowProcW</c>, forwarding only <c>GCS_RESULTSTR</c> if a result was present but not delivered.
    /// - When no inline preedit renderer is active, preserves native OS composition UI while stripping
    ///   <c>GCS_RESULTSTR</c> if already delivered (preventing duplicate <c>WM_CHAR</c>).
    /// </summary>
    public static void ComputeCompositionForwardFlags(
        nint lParam,
        bool hasInlinePreeditRenderer,
        bool deliveredResult,
        bool deliveredComposition,
        bool deliveredCancel,
        out bool shouldForwardToDefWindowProc,
        out nint forwardLParam)
    {
        if (hasInlinePreeditRenderer)
        {
            var flags = ClassifyCompositionFlags(lParam);
            if (flags.HasResultString && !deliveredResult)
            {
                // Preserve WM_CHAR fallback for an undelivered result string without leaking composition UI bits.
                shouldForwardToDefWindowProc = true;
                forwardLParam = (nint)GcsResultStr;
                return;
            }

            // Inline renderer owns the composition UI; do not leak GCS_COMPATTR/GCS_COMPCLAUSE or lParam==0 to DefWindowProcW.
            shouldForwardToDefWindowProc = false;
            forwardLParam = 0;
            return;
        }

        if (deliveredResult)
        {
            var remaining = lParam & ~(nint)GcsResultStr;
            if (remaining == 0)
            {
                shouldForwardToDefWindowProc = false;
                forwardLParam = 0;
                return;
            }

            shouldForwardToDefWindowProc = true;
            forwardLParam = remaining;
            return;
        }

        if (deliveredCancel || deliveredComposition)
        {
            shouldForwardToDefWindowProc = false;
            forwardLParam = 0;
            return;
        }

        shouldForwardToDefWindowProc = true;
        forwardLParam = lParam;
    }

    /// <summary>
    /// Converts a raw UTF-16LE byte buffer returned by <c>ImmGetCompositionStringW</c> into a managed <see cref="string"/>,
    /// safely clamping odd trailing bytes and trimming any defensive trailing NUL terminators.
    /// </summary>
    public static string DecodeCompositionString(ReadOnlySpan<byte> utf16Bytes)
    {
        var charCount = utf16Bytes.Length / sizeof(char);
        if (charCount <= 0)
        {
            return string.Empty;
        }

        var chars = MemoryMarshal.Cast<byte, char>(utf16Bytes[..(charCount * sizeof(char))]);
        var nulIndex = chars.IndexOf('\0');
        var slice = nulIndex >= 0 ? chars[..nulIndex] : chars;
        return slice.IsEmpty ? string.Empty : new string(slice);
    }

    /// <summary>
    /// Decodes the UTF-16 character cursor offset returned by <c>ImmGetCompositionStringW(GCS_CURSORPOS)</c>,
    /// falling back to <paramref name="compositionCharLength"/> when IMM32 reports an error (<c>&lt; 0</c>).
    /// </summary>
    public static int DecodeCompositionCursor(int rawCursorResult, int compositionCharLength)
    {
        var maxLen = Math.Max(0, compositionCharLength);
        if (rawCursorResult < 0)
        {
            return maxLen;
        }

        var lowWord = rawCursorResult & 0xFFFF;
        return Math.Clamp(lowWord, 0, maxLen);
    }

    /// <summary>
    /// Converts a logical client-area caret <see cref="LayoutRect"/> into DPI-scaled physical Win32
    /// <see cref="Win32CompositionForm"/> (<c>CFS_POINT</c>) and <see cref="Win32CandidateForm"/> (<c>CFS_EXCLUDE</c>)
    /// structures so the IME candidate window tracks the caret without obscuring the active line.
    /// </summary>
    public static void CreateImeForms(
        LayoutRect logicalCaretRect,
        float scaleFactor,
        out Win32CompositionForm compositionForm,
        out Win32CandidateForm candidateForm)
    {
        var scale = MathF.Max(0.5f, scaleFactor);
        var left = (int)MathF.Round(logicalCaretRect.X * scale);
        var top = (int)MathF.Round(logicalCaretRect.Y * scale);
        var width = Math.Max(1, (int)MathF.Round(MathF.Max(1f, logicalCaretRect.Width) * scale));
        var height = Math.Max(1, (int)MathF.Round(MathF.Max(1f, logicalCaretRect.Height) * scale));

        var excludeRect = new Win32ImeRect
        {
            Left = left,
            Top = top,
            Right = left + width,
            Bottom = top + height
        };

        compositionForm = new Win32CompositionForm
        {
            Style = CfsPoint,
            CurrentPos = new Win32ImePoint { X = left, Y = top },
            Area = excludeRect
        };

        // CFS_EXCLUDE anchors the candidate popup at the caret while keeping the caret line (excludeRect) uncovered.
        candidateForm = new Win32CandidateForm
        {
            Index = 0,
            Style = CfsExclude,
            CurrentPos = new Win32ImePoint { X = left, Y = top },
            Area = excludeRect
        };
    }
}

/// <summary>
/// Win32 IMM32 implementation of <see cref="IImeBridge"/> binding a <see cref="Win32NativeWindow"/>'s
/// <c>WM_IME_*</c> pipeline and updating native composition/candidate window coordinates as the caret or DPI changes.
/// Lazily subscribes to window composition events only when consumers attach so hosts without inline IME handlers
/// continue receiving standard <c>WM_CHAR</c> delivery.
/// </summary>
public sealed class Win32ImeBridge : IImeBridge, IDisposable
{
    private readonly Win32NativeWindow _window;
    private Action? _compositionStarted;
    private Action<ImeCompositionUpdate>? _compositionUpdated;
    private Action<string>? _compositionCommitted;
    private Action? _compositionEnded;
    private bool _hookedStart;
    private bool _hookedUpdate;
    private bool _hookedCommit;
    private bool _hookedCancel;
    private bool _hookedEnd;
    private bool _disposed;

    public Win32ImeBridge(Win32NativeWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        _window.DpiChanged += OnWindowDpiChanged;
    }

    public bool IsTextInputActive { get; private set; }
    public bool IsComposing { get; private set; }
    public LayoutRect CaretRect { get; private set; }

    public event Action? CompositionStarted
    {
        add { _compositionStarted += value; SyncWindowSubscriptions(); }
        remove { _compositionStarted -= value; SyncWindowSubscriptions(); }
    }

    public event Action<ImeCompositionUpdate>? CompositionUpdated
    {
        add { _compositionUpdated += value; SyncWindowSubscriptions(); }
        remove { _compositionUpdated -= value; SyncWindowSubscriptions(); }
    }

    public event Action<string>? CompositionCommitted
    {
        add { _compositionCommitted += value; SyncWindowSubscriptions(); }
        remove { _compositionCommitted -= value; SyncWindowSubscriptions(); }
    }

    public event Action? CompositionEnded
    {
        add { _compositionEnded += value; SyncWindowSubscriptions(); }
        remove { _compositionEnded -= value; SyncWindowSubscriptions(); }
    }

    public void BeginTextInput(LayoutRect caretRect)
    {
        if (_disposed) return;
        IsTextInputActive = true;
        CaretRect = caretRect;
        SyncWindowSubscriptions();
        _ = _window.UpdateImeWindowPosition(caretRect);
    }

    public void EndTextInput()
    {
        if (_disposed) return;
        if (IsComposing)
        {
            _ = _window.CancelImeComposition();
            if (IsComposing)
            {
                IsComposing = false;
                _compositionEnded?.Invoke();
            }
        }
        IsTextInputActive = false;
        SyncWindowSubscriptions();
    }

    public void UpdateCaretRect(LayoutRect caretRect)
    {
        if (_disposed) return;
        CaretRect = caretRect;
        if (IsTextInputActive || IsComposing)
        {
            _ = _window.UpdateImeWindowPosition(caretRect);
        }
    }

    private void SyncWindowSubscriptions()
    {
        if (_disposed) return;

        var wantStart = _compositionStarted is not null || IsTextInputActive;
        if (wantStart != _hookedStart)
        {
            if (wantStart) _window.ImeCompositionStarted += OnWindowCompositionStarted;
            else _window.ImeCompositionStarted -= OnWindowCompositionStarted;
            _hookedStart = wantStart;
        }

        var wantUpdate = _compositionUpdated is not null;
        if (wantUpdate != _hookedUpdate)
        {
            if (wantUpdate) _window.ImeCompositionUpdated += OnWindowCompositionUpdated;
            else _window.ImeCompositionUpdated -= OnWindowCompositionUpdated;
            _hookedUpdate = wantUpdate;
        }

        var wantCommit = _compositionCommitted is not null;
        if (wantCommit != _hookedCommit)
        {
            if (wantCommit) _window.ImeCompositionCommitted += OnWindowCompositionCommitted;
            else _window.ImeCompositionCommitted -= OnWindowCompositionCommitted;
            _hookedCommit = wantCommit;
        }

        var wantCancel = _compositionEnded is not null || _compositionUpdated is not null || IsTextInputActive;
        if (wantCancel != _hookedCancel)
        {
            if (wantCancel) _window.ImeCompositionCanceled += OnWindowCompositionCanceled;
            else _window.ImeCompositionCanceled -= OnWindowCompositionCanceled;
            _hookedCancel = wantCancel;
        }

        var wantEnd = _compositionEnded is not null || IsTextInputActive;
        if (wantEnd != _hookedEnd)
        {
            if (wantEnd) _window.ImeCompositionEnded += OnWindowCompositionEnded;
            else _window.ImeCompositionEnded -= OnWindowCompositionEnded;
            _hookedEnd = wantEnd;
        }
    }

    private void OnWindowCompositionStarted()
    {
        IsComposing = true;
        if (IsTextInputActive)
        {
            _ = _window.UpdateImeWindowPosition(CaretRect);
        }
        _compositionStarted?.Invoke();
    }

    private void OnWindowCompositionUpdated(ImeCompositionUpdate update)
    {
        IsComposing = true;
        _compositionUpdated?.Invoke(update);
    }

    private void OnWindowCompositionCommitted(string committedText)
    {
        _compositionCommitted?.Invoke(committedText);
    }

    private void OnWindowCompositionCanceled()
    {
        // Only end an active composition; never start a new composition on lParam == 0 cancel/clear.
        if (IsComposing)
        {
            IsComposing = false;
            _compositionEnded?.Invoke();
        }
    }

    private void OnWindowCompositionEnded()
    {
        IsComposing = false;
        _compositionEnded?.Invoke();
    }

    private void OnWindowDpiChanged(float newScale)
    {
        if (newScale > 0f && (IsTextInputActive || IsComposing))
        {
            _ = _window.UpdateImeWindowPosition(CaretRect);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookedStart) _window.ImeCompositionStarted -= OnWindowCompositionStarted;
        if (_hookedUpdate) _window.ImeCompositionUpdated -= OnWindowCompositionUpdated;
        if (_hookedCommit) _window.ImeCompositionCommitted -= OnWindowCompositionCommitted;
        if (_hookedCancel) _window.ImeCompositionCanceled -= OnWindowCompositionCanceled;
        if (_hookedEnd) _window.ImeCompositionEnded -= OnWindowCompositionEnded;
        _hookedStart = _hookedUpdate = _hookedCommit = _hookedCancel = _hookedEnd = false;
        _window.DpiChanged -= OnWindowDpiChanged;
    }
}
