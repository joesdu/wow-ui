using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// macOS <c>NSTextInputClient</c> IME bridge implementing <see cref="IImeBridge"/>.
/// Manages marked-text (preedit) sessions, finalized text commits, unmark/cancellation,
/// and Cocoa bottom-left screen coordinate projection for <c>firstRectForCharacterRange:actualRange:</c>.
/// </summary>
public sealed class MacOsImeBridge : IImeBridge, IDisposable
{
    private readonly MacOsNativeWindow? _window;
    private string _markedText = string.Empty;
    private NSRange _markedRange = new(nuint.MaxValue, 0);
    private NSRange _selectedRange = new(0, 0);
    private bool _disposed;

    public MacOsImeBridge(MacOsNativeWindow? window = null)
    {
        _window = window;
    }

    public bool IsTextInputActive { get; private set; }
    public bool IsComposing { get; private set; }
    public LayoutRect CaretRect { get; private set; }

    /// <summary>Current active marked-text (preedit) string while composing.</summary>
    public string MarkedText => _markedText;

    /// <summary>Current <c>NSTextInputClient.markedRange</c> (<c>Location = NSNotFound</c> when not composing).</summary>
    public NSRange MarkedRange => _markedRange;

    /// <summary>Current <c>NSTextInputClient.selectedRange</c> within the marked text.</summary>
    public NSRange SelectedRange => _selectedRange;

    /// <summary>True when <see cref="MarkedRange"/> has non-zero length (<c>NSTextInputClient.hasMarkedText</c>).</summary>
    public bool HasMarkedText => IsComposing && _markedText.Length > 0;

    public event Action? CompositionStarted;
    public event Action<ImeCompositionUpdate>? CompositionUpdated;
    public event Action<string>? CompositionCommitted;
    public event Action? CompositionEnded;

    public void BeginTextInput(LayoutRect caretRect)
    {
        if (_disposed) return;
        IsTextInputActive = true;
        CaretRect = caretRect;
        _window?.UpdateImeWindowPosition(caretRect);
    }

    public void EndTextInput()
    {
        if (_disposed) return;
        if (IsComposing)
        {
            HandleUnmarkText();
        }
        IsTextInputActive = false;
    }

    public void UpdateCaretRect(LayoutRect caretRect)
    {
        if (_disposed) return;
        CaretRect = caretRect;
        _window?.UpdateImeWindowPosition(caretRect);
    }

    /// <summary>
    /// Handles AppKit <c>setMarkedText:selectedRange:replacementRange:</c> callback from macOS IME.
    /// Starts composition if inactive, updates preedit string + caret offset, or ends composition when empty.
    /// </summary>
    public void HandleSetMarkedText(string text, int selectedLocation, int selectedLength = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed) return;

        if (text.Length == 0)
        {
            HandleUnmarkText();
            return;
        }

        if (!IsComposing)
        {
            IsComposing = true;
            _window?.ForwardImeStarted();
            CompositionStarted?.Invoke();
        }

        var clampedCaret = Math.Clamp(selectedLocation, 0, text.Length);
        var clampedLen = Math.Clamp(selectedLength, 0, text.Length - clampedCaret);

        _markedText = text;
        _markedRange = new NSRange(0, (nuint)text.Length);
        _selectedRange = new NSRange((nuint)clampedCaret, (nuint)clampedLen);

        var update = new ImeCompositionUpdate(text, clampedCaret);
        _window?.ForwardImeUpdated(update);
        CompositionUpdated?.Invoke(update);
    }

    /// <summary>
    /// Handles AppKit <c>insertText:replacementRange:</c> callback from macOS IME.
    /// Commits finalized text and closes any active composition session.
    /// </summary>
    public void HandleInsertText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed) return;

        var wasComposing = IsComposing;
        _markedText = string.Empty;
        _markedRange = new NSRange(nuint.MaxValue, 0);
        _selectedRange = new NSRange(0, 0);
        IsComposing = false;

        if (text.Length > 0)
        {
            _window?.ForwardImeCommitted(text);
            CompositionCommitted?.Invoke(text);
        }

        if (wasComposing)
        {
            _window?.ForwardImeEnded();
            CompositionEnded?.Invoke();
        }
    }

    /// <summary>Handles AppKit <c>unmarkText</c> callback, closing an active composition session.</summary>
    public void HandleUnmarkText()
    {
        if (_disposed) return;
        _markedText = string.Empty;
        _markedRange = new NSRange(nuint.MaxValue, 0);
        _selectedRange = new NSRange(0, 0);

        if (IsComposing)
        {
            IsComposing = false;
            _window?.ForwardImeEnded();
            CompositionEnded?.Invoke();
        }
    }

    /// <summary>
    /// Converts WowUI's top-left logical <paramref name="logicalCaretRect"/> into a Cocoa bottom-left screen
    /// <see cref="CGRect"/> for <c>NSTextInputClient.firstRectForCharacterRange:actualRange:</c> candidate popup placement.
    /// </summary>
    public static CGRect ComputeFirstRectForCharacterRange(
        LayoutRect logicalCaretRect,
        double windowOriginScreenX,
        double windowOriginScreenY,
        double contentHeight)
    {
        var width = Math.Max(1.0, logicalCaretRect.Width);
        var height = Math.Max(1.0, logicalCaretRect.Height);
        var cocoaLocalY = contentHeight - (logicalCaretRect.Y + height);
        return new CGRect(
            windowOriginScreenX + logicalCaretRect.X,
            windowOriginScreenY + cocoaLocalY,
            width,
            height);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _markedText = string.Empty;
        IsComposing = false;
        IsTextInputActive = false;
    }
}
