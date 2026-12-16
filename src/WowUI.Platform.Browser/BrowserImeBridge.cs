using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// Browser <see cref="IImeBridge"/> driving a hidden DOM &lt;input&gt;/&lt;textarea&gt; positioned dynamically at
/// <see cref="CaretRect"/> so CJK IME composition (<c>compositionstart</c> / <c>compositionupdate</c> /
/// <c>compositionend</c> / <c>input</c>) works natively inside a Canvas/Skwasm WebAssembly viewport.
/// </summary>
public sealed class BrowserImeBridge : IImeBridge
{
    private readonly IBrowserJsHost _jsHost;
    private string? _lastCommittedFromComposition;
    private bool _suppressNextMatchingDirectInput;

    /// <summary>Creates a browser IME bridge backed by <paramref name="jsHost"/>.</summary>
    public BrowserImeBridge(IBrowserJsHost jsHost)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
    }

    /// <inheritdoc />
    public bool IsTextInputActive { get; private set; }

    /// <inheritdoc />
    public bool IsComposing { get; private set; }

    /// <inheritdoc />
    public LayoutRect CaretRect { get; private set; }

    /// <summary>Current active preedit string while <see cref="IsComposing"/> is true, or empty otherwise.</summary>
    public string CurrentPreedit { get; private set; } = string.Empty;

    /// <summary>Current UTF-16 caret offset within <see cref="CurrentPreedit"/>.</summary>
    public int CurrentPreeditCaretIndex { get; private set; }

    /// <inheritdoc />
    public event Action? CompositionStarted;

    /// <inheritdoc />
    public event Action<ImeCompositionUpdate>? CompositionUpdated;

    /// <inheritdoc />
    public event Action<string>? CompositionCommitted;

    /// <inheritdoc />
    public event Action? CompositionEnded;

    /// <summary>Raised on non-composing direct DOM <c>input</c> text insertion (Latin keys, paste, mobile soft keyboard).</summary>
    public event Action<string>? DirectTextInput;

    /// <inheritdoc />
    public void BeginTextInput(LayoutRect caretRect)
    {
        IsTextInputActive = true;
        _suppressNextMatchingDirectInput = false;
        _lastCommittedFromComposition = null;
        CaretRect = caretRect;
        _jsHost.ShowImeInput(caretRect);
    }

    /// <inheritdoc />
    public void EndTextInput()
    {
        if (IsComposing)
        {
            IsComposing = false;
            CurrentPreedit = string.Empty;
            CurrentPreeditCaretIndex = 0;
            CompositionEnded?.Invoke();
        }

        _suppressNextMatchingDirectInput = false;
        _lastCommittedFromComposition = null;
        IsTextInputActive = false;
        _jsHost.HideImeInput();
    }

    /// <inheritdoc />
    public void UpdateCaretRect(LayoutRect caretRect)
    {
        CaretRect = caretRect;
        if (IsTextInputActive || IsComposing)
        {
            _jsHost.UpdateImeCaretRect(caretRect);
        }
    }

    /// <summary>Handles browser DOM <c>compositionstart</c> from the hidden &lt;input&gt; proxy.</summary>
    public void HandleCompositionStart()
    {
        if (IsComposing) return;
        IsComposing = true;
        _suppressNextMatchingDirectInput = false;
        _lastCommittedFromComposition = null;
        CurrentPreedit = string.Empty;
        CurrentPreeditCaretIndex = 0;
        if (IsTextInputActive)
        {
            _jsHost.UpdateImeCaretRect(CaretRect);
        }
        CompositionStarted?.Invoke();
    }

    /// <summary>Handles browser DOM <c>compositionupdate</c> carrying the live CJK preedit string.</summary>
    public void HandleCompositionUpdate(string preeditText, int caretIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(preeditText);
        if (!IsComposing)
        {
            HandleCompositionStart();
        }

        var clampedCaret = caretIndex < 0 ? preeditText.Length : Math.Clamp(caretIndex, 0, preeditText.Length);
        CurrentPreedit = preeditText;
        CurrentPreeditCaretIndex = clampedCaret;
        CompositionUpdated?.Invoke(new ImeCompositionUpdate(preeditText, clampedCaret));
    }

    /// <summary>Handles browser DOM <c>compositionend</c>, committing finalized CJK text and closing the composition session.</summary>
    public void HandleCompositionEnd(string committedText)
    {
        ArgumentNullException.ThrowIfNull(committedText);
        var wasComposing = IsComposing;
        IsComposing = false;
        CurrentPreedit = string.Empty;
        CurrentPreeditCaretIndex = 0;

        if (!string.IsNullOrEmpty(committedText))
        {
            _lastCommittedFromComposition = committedText;
            _suppressNextMatchingDirectInput = true;
            CompositionCommitted?.Invoke(committedText);
        }
        else
        {
            _lastCommittedFromComposition = null;
            _suppressNextMatchingDirectInput = false;
        }

        if (wasComposing)
        {
            CompositionEnded?.Invoke();
        }
    }

    /// <summary>
    /// Handles browser DOM <c>input</c> when no IME composition session is active, automatically deduplicating
    /// the trailing non-composing <c>input</c> event that Chromium/WebKit emit immediately after <c>compositionend</c>.
    /// </summary>
    public void HandleDirectInput(string insertedText)
    {
        if (IsComposing || string.IsNullOrEmpty(insertedText))
        {
            return;
        }

        if (_suppressNextMatchingDirectInput)
        {
            _suppressNextMatchingDirectInput = false;
            var expected = _lastCommittedFromComposition;
            _lastCommittedFromComposition = null;
            if (string.Equals(insertedText, expected, StringComparison.Ordinal))
            {
                return;
            }
        }

        DirectTextInput?.Invoke(insertedText);
        CompositionCommitted?.Invoke(insertedText);
    }
}
