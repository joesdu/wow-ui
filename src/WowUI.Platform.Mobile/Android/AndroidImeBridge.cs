using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Optional native adapter connecting <see cref="AndroidImeBridge"/> to Android <c>InputMethodManager</c>
/// (<c>showSoftInput</c> / <c>hideSoftInputFromWindow</c>) and <c>CursorAnchorInfo</c>.
/// </summary>
public interface IAndroidImePlatformAdapter
{
    void RequestShowSoftInput();
    void RequestHideSoftInput();
    void UpdateCursorAnchor(LayoutRect caretRect);
}

/// <summary>
/// Android <c>InputConnection</c> implementation of <see cref="IImeBridge"/> and <see cref="IVirtualKeyboardController"/>.
/// Bridges soft-keyboard composing text (<c>setComposingText</c>), committed text (<c>commitText</c>),
/// selection updates, and <c>WindowInsets.Type.ime()</c> height changes into <see cref="WindowMetrics.SafeArea"/>.
/// </summary>
public sealed class AndroidImeBridge : IImeBridge, IVirtualKeyboardController, IDisposable
{
    private readonly IAndroidImePlatformAdapter? _platformAdapter;
    private readonly Action<float>? _onKeyboardHeightChanged;
    private string _composingText = string.Empty;
    private bool _disposed;

    public AndroidImeBridge(
        IAndroidImePlatformAdapter? platformAdapter = null,
        Action<float>? onKeyboardHeightChanged = null)
    {
        _platformAdapter = platformAdapter;
        _onKeyboardHeightChanged = onKeyboardHeightChanged;
    }

    /// <inheritdoc />
    public bool IsTextInputActive { get; private set; }

    /// <inheritdoc />
    public bool IsComposing { get; private set; }

    /// <inheritdoc />
    public LayoutRect CaretRect { get; private set; }

    /// <summary>Current active preedit (composing) text managed by Android <c>InputConnection</c>.</summary>
    public string ComposingText => _composingText;

    /// <summary>Current selection start index reported by <c>setSelection</c>.</summary>
    public int SelectionStart { get; private set; }

    /// <summary>Current selection end index reported by <c>setSelection</c>.</summary>
    public int SelectionEnd { get; private set; }

    /// <inheritdoc />
    public bool IsKeyboardVisible { get; private set; }

    /// <inheritdoc />
    public float KeyboardHeight { get; private set; }

    /// <summary>Number of soft-keyboard show requests issued to <c>InputMethodManager</c>.</summary>
    public int ShowKeyboardRequestCount { get; private set; }

    /// <summary>Number of soft-keyboard hide requests issued to <c>InputMethodManager</c>.</summary>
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

    /// <summary>Raised when Android <c>InputConnection.deleteSurroundingText</c> requests deletion around the caret.</summary>
    public event Action<int, int>? SurroundingTextDeleteRequested;

    /// <inheritdoc />
    public void BeginTextInput(LayoutRect caretRect)
    {
        if (_disposed)
        {
            return;
        }

        IsTextInputActive = true;
        CaretRect = caretRect;
        _platformAdapter?.UpdateCursorAnchor(caretRect);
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
            CancelComposition();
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
            _platformAdapter?.UpdateCursorAnchor(caretRect);
        }
    }

    /// <inheritdoc />
    public void ShowKeyboard()
    {
        if (_disposed)
        {
            return;
        }

        ShowKeyboardRequestCount++;
        IsKeyboardVisible = true;
        _platformAdapter?.RequestShowSoftInput();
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
        _platformAdapter?.RequestHideSoftInput();
        UpdateKeyboardHeight(0f);
    }

    /// <summary>
    /// Called by Android <c>View.OnApplyWindowInsetsListener</c> (<c>WindowInsets.Type.ime()</c>) when the
    /// soft keyboard height changes (in logical dp).
    /// </summary>
    public void OnWindowInsetsKeyboardHeightChanged(float logicalKeyboardHeight)
    {
        if (_disposed)
        {
            return;
        }

        var clamped = MathF.Max(0f, logicalKeyboardHeight);
        IsKeyboardVisible = clamped > 0f;
        UpdateKeyboardHeight(clamped);
    }

    /// <summary>Handles Android <c>InputConnection.setComposingText(text, newCursorPosition)</c>.</summary>
    public void SetComposingText(string text, int newCursorPosition = 1)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed)
        {
            return;
        }

        if (!IsComposing)
        {
            IsComposing = true;
            CompositionStarted?.Invoke();
        }

        _composingText = text;
        // Android InputConnection contract: newCursorPosition > 0 places cursor after composing text,
        // <= 0 places cursor before it; clamp explicitly into [0, text.Length].
        var caretIndex = newCursorPosition > 0
            ? Math.Clamp(text.Length + (newCursorPosition - 1), 0, text.Length)
            : Math.Clamp(newCursorPosition, 0, text.Length);

        CompositionUpdated?.Invoke(new ImeCompositionUpdate(text, caretIndex));
    }

    /// <summary>Handles Android <c>InputConnection.commitText(text, newCursorPosition)</c>.</summary>
    public void CommitText(string text, int newCursorPosition = 1)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed)
        {
            return;
        }

        _composingText = string.Empty;
        CompositionCommitted?.Invoke(text);

        if (newCursorPosition > 0)
        {
            var nextPos = SelectionStart + text.Length;
            SelectionStart = nextPos;
            SelectionEnd = nextPos;
        }

        if (IsComposing)
        {
            IsComposing = false;
            CompositionEnded?.Invoke();
        }
    }

    /// <summary>Handles Android <c>InputConnection.finishComposingText()</c>, committing any active preedit string.</summary>
    public void FinishComposingText()
    {
        if (_disposed || !IsComposing)
        {
            return;
        }

        var pending = _composingText;
        _composingText = string.Empty;
        if (pending.Length > 0)
        {
            CompositionCommitted?.Invoke(pending);
        }

        IsComposing = false;
        CompositionEnded?.Invoke();
    }

    /// <summary>Cancels the active composing session without committing text.</summary>
    public void CancelComposition()
    {
        if (_disposed || !IsComposing)
        {
            return;
        }

        _composingText = string.Empty;
        IsComposing = false;
        CompositionEnded?.Invoke();
    }

    /// <summary>Handles Android <c>InputConnection.setSelection(start, end)</c>.</summary>
    public void SetSelection(int start, int end)
    {
        if (_disposed)
        {
            return;
        }

        SelectionStart = Math.Max(0, start);
        SelectionEnd = Math.Max(0, end);
    }

    /// <summary>Handles Android <c>InputConnection.deleteSurroundingText(beforeLength, afterLength)</c>.</summary>
    public void DeleteSurroundingText(int beforeLength, int afterLength)
    {
        if (_disposed)
        {
            return;
        }

        SurroundingTextDeleteRequested?.Invoke(Math.Max(0, beforeLength), Math.Max(0, afterLength));
    }

    private void UpdateKeyboardHeight(float clampedHeight)
    {
        if (MathF.Abs(KeyboardHeight - clampedHeight) <= 0.001f)
        {
            return;
        }

        KeyboardHeight = clampedHeight;
        _onKeyboardHeightChanged?.Invoke(clampedHeight);
        KeyboardInsetChanged?.Invoke(clampedHeight);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _composingText = string.Empty;
        IsComposing = false;
        IsTextInputActive = false;
        IsKeyboardVisible = false;
    }
}
