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

    /// <summary>Refreshes UIKit soft-keyboard traits via <c>UIResponder.reloadInputViews</c> when <see cref="TextInputOptions"/> change.</summary>
    void ReloadInputViews() { }
}

/// <summary>UIKit <c>UIKeyboardType</c> ABI values resolved from <see cref="TextInputOptions"/>.</summary>
public enum IosUiKeyboardType : int
{
    Default = 0,
    AsciiCapable = 1,
    NumbersAndPunctuation = 2,
    Url = 3,
    NumberPad = 4,
    PhonePad = 5,
    EmailAddress = 7,
    DecimalPad = 8,
    WebSearch = 10
}

/// <summary>UIKit <c>UIReturnKeyType</c> ABI values resolved from <see cref="TextInputOptions"/>.</summary>
public enum IosUiReturnKeyType : int
{
    Default = 0,
    Go = 1,
    Next = 4,
    Search = 6,
    Send = 7,
    Done = 9
}

/// <summary>UIKit <c>UITextAutocapitalizationType</c> ABI values resolved from <see cref="TextInputOptions"/>.</summary>
public enum IosUiTextAutocapitalizationType : int
{
    None = 0,
    Words = 1,
    Sentences = 2,
    AllCharacters = 3
}

/// <summary>UIKit <c>UITextAutocorrectionType</c> ABI values resolved from <see cref="TextInputOptions"/>.</summary>
public enum IosUiTextAutocorrectionType : int
{
    Default = 0,
    No = 1,
    Yes = 2
}

/// <summary>Resolved UIKit <c>UITextInputTraits</c> snapshot corresponding to <see cref="TextInputOptions"/>.</summary>
public readonly record struct IosTextInputTraitsDescriptor(
    IosUiKeyboardType KeyboardType,
    IosUiReturnKeyType ReturnKeyType,
    bool SecureTextEntry,
    IosUiTextAutocapitalizationType AutocapitalizationType,
    IosUiTextAutocorrectionType AutocorrectionType);

/// <summary>
/// iOS <c>UITextInput</c> implementation of <see cref="IImeBridge"/> and <see cref="IVirtualKeyboardController"/>.
/// Supports marked text (CJK Pinyin/Kana preedit), text insertion/commit, <c>unmarkText</c>, caret geometry
/// (<c>firstRectForRange</c>), and automatic virtual keyboard height synchronization with <see cref="IosSafeAreaObserver"/>.
/// </summary>
public sealed class IosImeBridge : IImeBridge, IVirtualKeyboardController, IDisposable
{
    private readonly IosSafeAreaObserver? _safeAreaObserver;
    private IIosTextInputResponderAdapter? _responderAdapter;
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

    /// <inheritdoc />
    public TextInputOptions ActiveOptions { get; private set; } = TextInputOptions.Default;

    /// <summary>Initial surrounding text supplied to the current <c>BeginTextInput</c> session.</summary>
    public string InitialText { get; private set; } = string.Empty;

    /// <summary>Current UTF-16 caret offset supplied to <c>BeginTextInput</c>.</summary>
    public int CaretIndex { get; private set; }

    /// <summary>Number of dynamic <c>UIResponder.reloadInputViews</c> refreshes triggered by option changes.</summary>
    public int ReloadInputViewsRequestCount { get; private set; }

    /// <summary>Current UIKit <c>markedText</c> preedit string (empty when not composing).</summary>
    public string MarkedText { get; private set; } = string.Empty;

    /// <summary>Selected range start offset inside <see cref="MarkedText"/>.</summary>
    public int MarkedSelectionLocation { get; private set; }

    /// <summary>Selected range length inside <see cref="MarkedText"/>.</summary>
    public int MarkedSelectionLength { get; private set; }

    /// <inheritdoc />
    public bool IsKeyboardVisible { get => _safeAreaObserver?.IsKeyboardVisible ?? field; private set; }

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

    private float _fallbackKeyboardHeight;

    /// <summary>Maps <paramref name="options"/> to UIKit <c>UITextInputTraits</c> values.</summary>
    public static IosTextInputTraitsDescriptor ResolveTextInputTraits(TextInputOptions options)
    {
        var keyboardType = options.KeyboardType switch
        {
            TextInputKeyboardType.Number => IosUiKeyboardType.NumberPad,
            TextInputKeyboardType.Decimal => IosUiKeyboardType.DecimalPad,
            TextInputKeyboardType.Phone => IosUiKeyboardType.PhonePad,
            TextInputKeyboardType.Email => IosUiKeyboardType.EmailAddress,
            TextInputKeyboardType.Url => IosUiKeyboardType.Url,
            TextInputKeyboardType.Search => IosUiKeyboardType.WebSearch,
            TextInputKeyboardType.VisiblePassword => IosUiKeyboardType.AsciiCapable,
            _ => IosUiKeyboardType.Default
        };

        var effectiveAction = options.EffectiveAction;
        var returnKeyType = effectiveAction switch
        {
            TextInputActionKind.Go => IosUiReturnKeyType.Go,
            TextInputActionKind.Search => IosUiReturnKeyType.Search,
            TextInputActionKind.Send => IosUiReturnKeyType.Send,
            TextInputActionKind.Next => IosUiReturnKeyType.Next,
            TextInputActionKind.NewLine => IosUiReturnKeyType.Default,
            _ => IosUiReturnKeyType.Done
        };

        var secure = options.KeyboardType == TextInputKeyboardType.Password;
        var disallowAutoText = secure
            || options.KeyboardType is TextInputKeyboardType.VisiblePassword
                or TextInputKeyboardType.Number
                or TextInputKeyboardType.Decimal
                or TextInputKeyboardType.Phone
                or TextInputKeyboardType.Email
                or TextInputKeyboardType.Url;

        var autoCap = !disallowAutoText && options.AutoCapitalize
            ? IosUiTextAutocapitalizationType.Sentences
            : IosUiTextAutocapitalizationType.None;
        var autoCorrect = !disallowAutoText && options.AutoCorrect
            ? IosUiTextAutocorrectionType.Yes
            : IosUiTextAutocorrectionType.No;

        return new IosTextInputTraitsDescriptor(
            KeyboardType: keyboardType,
            ReturnKeyType: returnKeyType,
            SecureTextEntry: secure,
            AutocapitalizationType: autoCap,
            AutocorrectionType: autoCorrect);
    }

    /// <summary>Returns the resolved <see cref="IosTextInputTraitsDescriptor"/> for <see cref="ActiveOptions"/>.</summary>
    public IosTextInputTraitsDescriptor GetActiveTextInputTraits()
        => ResolveTextInputTraits(ActiveOptions);

    /// <inheritdoc />
    public void BeginTextInput(LayoutRect caretRect)
        => BeginTextInput(caretRect, string.Empty, 0, TextInputOptions.Default);

    /// <summary>Begins a text input session with explicit <paramref name="options"/>.</summary>
    public void BeginTextInput(LayoutRect caretRect, TextInputOptions options)
        => BeginTextInput(caretRect, string.Empty, 0, options);

    /// <summary>Begins a text input session with initial surrounding text and default <see cref="TextInputOptions"/>.</summary>
    public void BeginTextInput(LayoutRect caretRect, string initialText, int caretIndex)
        => BeginTextInput(caretRect, initialText, caretIndex, TextInputOptions.Default);

    /// <inheritdoc />
    public void BeginTextInput(
        LayoutRect caretRect,
        string initialText = "",
        int caretIndex = 0,
        TextInputOptions options = default)
    {
        if (_disposed)
        {
            return;
        }

        var safeText = initialText ?? string.Empty;
        var clampedCaret = Math.Clamp(caretIndex, 0, safeText.Length);
        var optionsChanged = IsTextInputActive && ActiveOptions != options;

        InitialText = safeText;
        CaretIndex = clampedCaret;
        ActiveOptions = options;
        CaretRect = caretRect;

        if (options.IsReadOnly)
        {
            if (IsComposing)
            {
                CancelMarkedText();
            }
            IsTextInputActive = false;
            if (IsKeyboardVisible)
            {
                HideKeyboard();
            }
            return;
        }

        IsTextInputActive = true;
        _responderAdapter?.NotifyCaretRectChanged(GetFirstRectForCaret());
        if (optionsChanged)
        {
            ReloadInputViewsRequestCount++;
            _responderAdapter?.ReloadInputViews();
        }
        ShowKeyboard();
    }

    /// <inheritdoc />
    public void UpdateOptions(TextInputOptions options)
    {
        if (_disposed || ActiveOptions == options)
        {
            return;
        }

        ActiveOptions = options;
        if (!IsTextInputActive)
        {
            return;
        }

        if (options.IsReadOnly)
        {
            EndTextInput();
            return;
        }

        ReloadInputViewsRequestCount++;
        _responderAdapter?.ReloadInputViews();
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
        IsKeyboardVisible = true;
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
        IsKeyboardVisible = false;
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

        if (markedText.Length == 0)
        {
            CancelMarkedText();
            return;
        }

        if (!IsComposing)
        {
            IsComposing = true;
            CompositionStarted?.Invoke();
        }

        MarkedText = markedText;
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

        MarkedText = string.Empty;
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

        var committed = MarkedText;
        MarkedText = string.Empty;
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

        MarkedText = string.Empty;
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

        MarkedText = string.Empty;
        IsComposing = false;
        IsTextInputActive = false;
    }
}
