using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Optional UIKit adapter connecting <see cref="IosImeBridge"/> to <c>UIResponder.becomeFirstResponder</c>
/// and <c>resignFirstResponder</c>.
/// </summary>
public interface IIosTextInputResponderAdapter
{
    void BecomeFirstResponder();
    void ResignFirstResponder();
    void NotifyCaretRectChanged(IosCgRect caretRect);
}

/// <summary>
/// iOS <c>UITextInput</c> implementation of <see cref="IImeBridge"/> and <see cref="IVirtualKeyboardController"/>.
/// Supports marked text (CJK Pinyin/Kana preedit), text insertion/commit, <c>unmarkText</c>, caret geometry
/// (<c>firstRectForRange</c>), and automatic virtual keyboard height synchronization with <see cref="IosSafeAreaObserver"/>.
/// </summary>
public sealed class IosImeBridge : IImeBridge, IVirtualKeyboardController, IDisposable
{
    private readonly IosSafeAreaObserver? _safeAreaObserver;
    private IIosTextInputResponderAdapter? _responderAdapter;
    private string _markedText = string.Empty;
    private bool _disposed;

    public IosImeBridge(
        IosSafeAreaObserver? safeAreaObserver = null,
        IIosTextInputResponderAdapter? responderAdapter = null)
    {
        _safeAreaObserver = safeAreaObserver;
        _responderAdapter = responderAdapter;
        if (_safeAreaObserver is not null)
        {
            _safeAreaObserver.KeyboardInsetChanged += OnObserverKeyboardInsetChanged;
        }
    }

    /// <summary>Attaches or replaces the native UIKit <see cref="IIosTextInputResponderAdapter"/> (e.g. a <c>UIView</c> hosting <c>UIKeyInput</c>).</summary>
    public void AttachResponderAdapter(IIosTextInputResponderAdapter? adapter)
    {
        if (_disposed)
        {
            return;
        }

        _responderAdapter = adapter;
    }

    /// <inheritdoc />
    public bool IsTextInputActive { get; private set; }

    /// <inheritdoc />
    public bool IsComposing { get; private set; }

    /// <inheritdoc />
    public LayoutRect CaretRect { get; private set; }

    /// <summary>Current UIKit <c>markedText</c> preedit string (empty when not composing).</summary>
    public string MarkedText => _markedText;

    /// <summary>Selected range start offset inside <see cref="MarkedText"/>.</summary>
    public int MarkedSelectionLocation { get; private set; }

    /// <summary>Selected range length inside <see cref="MarkedText"/>.</summary>
    public int MarkedSelectionLength { get; private set; }

    /// <inheritdoc />
    public bool IsKeyboardVisible => _safeAreaObserver?.IsKeyboardVisible ?? _fallbackKeyboardVisible;

    /// <inheritdoc />
    public float KeyboardHeight => _safeAreaObserver?.KeyboardHeight ?? _fallbackKeyboardHeight;

    /// <summary>Number of <c>becomeFirstResponder</c> / show-keyboard requests.</summary>
    public int ShowKeyboardRequestCount { get; private set; }

    /// <summary>Number of <c>resignFirstResponder</c> / hide-keyboard requests.</summary>
    public int HideKeyboardRequestCount { get; private set; }

    /// <inheritdoc />
    public event Action? CompositionStarted;

    /// <inheritdoc />
    public event Action<ImeCompositionUpdate>? CompositionUpdated;

    /// <inheritdoc />
    public event Action<string>? CompositionCommitted;

    /// <inheritdoc />
    public event Action? CompositionEnded;

    /// <inheritdoc />
    public event Action<float>? KeyboardInsetChanged;

    /// <summary>Raised when UIKit <c>UIKeyInput.deleteBackward</c> is invoked.</summary>
    public event Action? BackwardDeleteRequested;

    /// <summary>Raised when UIKit <c>UIKeyInput</c> return/done or hardware keyboard <c>UIPress</c> dispatches a special key (e.g. Enter, Backspace, Escape).</summary>
    public event Action<VirtualKey, KeyModifiers>? SpecialKeyPressed;

    private bool _fallbackKeyboardVisible;
    private float _fallbackKeyboardHeight;

    /// <inheritdoc />
    public void BeginTextInput(LayoutRect caretRect)
    {
        if (_disposed)
        {
            return;
        }

        IsTextInputActive = true;
        CaretRect = caretRect;
        _responderAdapter?.NotifyCaretRectChanged(GetFirstRectForCaret());
        ShowKeyboard();
    }

    /// <inheritdoc />
    public void EndTextInput()
    {
        if (_disposed)
        {
            return;
        }

        if (IsComposing)
        {
            CancelMarkedText();
        }

        IsTextInputActive = false;
        HideKeyboard();
    }

    /// <inheritdoc />
    public void UpdateCaretRect(LayoutRect caretRect)
    {
        if (_disposed)
        {
            return;
        }

        CaretRect = caretRect;
        if (IsTextInputActive || IsComposing)
        {
            _responderAdapter?.NotifyCaretRectChanged(GetFirstRectForCaret());
        }
    }

    /// <summary>Returns the current caret rectangle formatted as a UIKit <see cref="IosCgRect"/> in logical points.</summary>
    public IosCgRect GetFirstRectForCaret()
        => new(CaretRect.X, CaretRect.Y, Math.Max(1.0, CaretRect.Width), Math.Max(1.0, CaretRect.Height));

    /// <inheritdoc />
    public void ShowKeyboard()
    {
        if (_disposed)
        {
            return;
        }

        ShowKeyboardRequestCount++;
        _fallbackKeyboardVisible = true;
        _responderAdapter?.BecomeFirstResponder();
    }

    /// <inheritdoc />
    public void HideKeyboard()
    {
        if (_disposed)
        {
            return;
        }

        HideKeyboardRequestCount++;
        _fallbackKeyboardVisible = false;
        _responderAdapter?.ResignFirstResponder();
        if (_safeAreaObserver is not null)
        {
            _safeAreaObserver.OnKeyboardWillHide();
        }
        else if (_fallbackKeyboardHeight > 0f)
        {
            _fallbackKeyboardHeight = 0f;
            KeyboardInsetChanged?.Invoke(0f);
        }
    }

    /// <summary>Handles UIKit <c>UITextInput.setMarkedText:selectedRange:</c>.</summary>
    public void SetMarkedText(string markedText, int selectedLocation, int selectedLength = 0)
    {
        ArgumentNullException.ThrowIfNull(markedText);
        if (_disposed)
        {
            return;
        }

        if (!IsComposing)
        {
            IsComposing = true;
            CompositionStarted?.Invoke();
        }

        _markedText = markedText;
        MarkedSelectionLocation = Math.Clamp(selectedLocation, 0, markedText.Length);
        MarkedSelectionLength = Math.Clamp(selectedLength, 0, markedText.Length - MarkedSelectionLocation);

        CompositionUpdated?.Invoke(new ImeCompositionUpdate(markedText, MarkedSelectionLocation));
    }

    /// <summary>Handles UIKit <c>UIKeyInput.insertText:</c>.</summary>
    public void InsertText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed)
        {
            return;
        }

        if (text is "\n" or "\r" or "\r\n")
        {
            // UIKit soft keyboards deliver the Return/Done key via insertText:"\n".
            // Finalize any active marked text and dispatch Enter rather than inserting a raw newline.
            UnmarkText();
            DispatchSpecialKey(VirtualKey.Enter);
            return;
        }

        _markedText = string.Empty;
        MarkedSelectionLocation = 0;
        MarkedSelectionLength = 0;
        CompositionCommitted?.Invoke(text);

        if (IsComposing)
        {
            IsComposing = false;
            CompositionEnded?.Invoke();
        }
    }

    /// <summary>Handles UIKit <c>UITextInput.unmarkText</c>, finalizing any active marked text.</summary>
    public void UnmarkText()
    {
        if (_disposed || !IsComposing)
        {
            return;
        }

        var committed = _markedText;
        _markedText = string.Empty;
        MarkedSelectionLocation = 0;
        MarkedSelectionLength = 0;

        if (committed.Length > 0)
        {
            CompositionCommitted?.Invoke(committed);
        }

        IsComposing = false;
        CompositionEnded?.Invoke();
    }

    /// <summary>Cancels active marked text without committing.</summary>
    public void CancelMarkedText()
    {
        if (_disposed || !IsComposing)
        {
            return;
        }

        _markedText = string.Empty;
        MarkedSelectionLocation = 0;
        MarkedSelectionLength = 0;
        IsComposing = false;
        CompositionEnded?.Invoke();
    }

    /// <summary>Handles UIKit <c>UIKeyInput.deleteBackward</c>.</summary>
    public void DeleteBackward()
    {
        if (!_disposed)
        {
            BackwardDeleteRequested?.Invoke();
        }
    }

    /// <summary>Dispatches a non-text key press (such as <see cref="VirtualKey.Enter"/>, <see cref="VirtualKey.Backspace"/>, or <see cref="VirtualKey.Escape"/>) from UIKit soft or hardware keyboards.</summary>
    public void DispatchSpecialKey(VirtualKey key, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed)
        {
            return;
        }

        SpecialKeyPressed?.Invoke(key, modifiers);
    }

    private void OnObserverKeyboardInsetChanged(float height)
    {
        if (!_disposed)
        {
            KeyboardInsetChanged?.Invoke(height);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _responderAdapter = null;
        if (_safeAreaObserver is not null)
        {
            _safeAreaObserver.KeyboardInsetChanged -= OnObserverKeyboardInsetChanged;
        }

        _markedText = string.Empty;
        IsComposing = false;
        IsTextInputActive = false;
    }
}
