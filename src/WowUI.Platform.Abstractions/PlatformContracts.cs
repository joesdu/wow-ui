using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Abstractions;

public enum TargetPlatformKind : byte
{
    Windows = 1,
    MacOS = 2,
    Linux = 3,
    Android = 4,
    IOS = 5,
    WebAssembly = 6
}

public readonly record struct SafeAreaInsets(float Top, float Right, float Bottom, float Left, float KeyboardHeight = 0f);

public readonly record struct WindowMetrics(float LogicalWidth, float LogicalHeight, float ScaleFactor, SafeAreaInsets SafeArea);

/// <summary>Standard pointer cursor shapes supported by desktop and browser platform hosts.</summary>
public enum CursorKind : byte
{
    Default = 0,
    Hand = 1,
    Text = 2,
    Crosshair = 3,
    Wait = 4,
    NotAllowed = 5,
    ResizeNS = 6,
    ResizeEW = 7,
    ResizeNESW = 8,
    ResizeNWSE = 9,
    Move = 10
}

/// <summary>Normalized mouse wheel / precision touchpad scroll event in logical window coordinates.</summary>
public readonly record struct MouseWheelEvent(
    float LogicalX,
    float LogicalY,
    float DeltaX,
    float DeltaY,
    short RawDelta,
    bool IsHorizontal);

/// <summary>Pointer button event carrying logical window coordinates, button index (0=Left, 1=Middle, 2=Right), keyboard modifiers, and click count.</summary>
public readonly record struct DesktopPointerEvent(
    float LogicalX,
    float LogicalY,
    int Button = 0,
    KeyModifiers Modifiers = KeyModifiers.None,
    int ClickCount = 1);

/// <summary>Live IME composition (preedit) update payload containing the preedit string and UTF-16 caret offset within it.</summary>
public readonly record struct ImeCompositionUpdate(string Text, int CaretIndex);

/// <summary>Platform-neutral IME bridge managing text-input focus, caret/candidate positioning, and composition events.</summary>
public interface IImeBridge
{
    /// <summary>True while a text input control has active IME input focus.</summary>
    bool IsTextInputActive { get; }

    /// <summary>True while an IME composition session is in progress.</summary>
    bool IsComposing { get; }

    /// <summary>Most recently reported logical caret rectangle in window client coordinates.</summary>
    LayoutRect CaretRect { get; }

    /// <summary>Raised when the platform IME begins a composition session.</summary>
    event Action? CompositionStarted;

    /// <summary>Raised whenever the live preedit string or preedit cursor changes.</summary>
    event Action<ImeCompositionUpdate>? CompositionUpdated;

    /// <summary>Raised when the IME commits finalized text (e.g. CJK phrase).</summary>
    event Action<string>? CompositionCommitted;

    /// <summary>Raised when the platform IME ends or cancels the current composition session.</summary>
    event Action? CompositionEnded;

    void BeginTextInput(LayoutRect caretRect);
    void EndTextInput();
    void UpdateCaretRect(LayoutRect caretRect);
}

/// <summary>Deterministic headless <see cref="IImeBridge"/> for unit testing IME composition flows without an OS window.</summary>
public sealed class InMemoryImeBridge : IImeBridge
{
    public bool IsTextInputActive { get; private set; }
    public bool IsComposing { get; private set; }
    public LayoutRect CaretRect { get; private set; }

    /// <summary>Number of times <see cref="UpdateCaretRect"/> or <see cref="BeginTextInput"/> positioned the IME caret.</summary>
    public int CaretRectUpdateCount { get; private set; }

    public event Action? CompositionStarted;
    public event Action<ImeCompositionUpdate>? CompositionUpdated;
    public event Action<string>? CompositionCommitted;
    public event Action? CompositionEnded;

    public void BeginTextInput(LayoutRect caretRect)
    {
        IsTextInputActive = true;
        CaretRect = caretRect;
        CaretRectUpdateCount++;
    }

    public void EndTextInput()
    {
        if (IsComposing)
        {
            IsComposing = false;
            CompositionEnded?.Invoke();
        }
        IsTextInputActive = false;
    }

    public void UpdateCaretRect(LayoutRect caretRect)
    {
        CaretRect = caretRect;
        CaretRectUpdateCount++;
    }

    public void SimulateCompositionStart()
    {
        IsComposing = true;
        CompositionStarted?.Invoke();
    }

    public void SimulateCompositionUpdate(string text, int caretIndex)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!IsComposing)
        {
            IsComposing = true;
            CompositionStarted?.Invoke();
        }
        CompositionUpdated?.Invoke(new ImeCompositionUpdate(text, Math.Clamp(caretIndex, 0, text.Length)));
    }

    public void SimulateCompositionCommit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        CompositionCommitted?.Invoke(text);
    }

    public void SimulateCompositionEnd()
    {
        if (IsComposing)
        {
            IsComposing = false;
        }
        CompositionEnded?.Invoke();
    }
}

/// <summary>Platform-neutral plain Unicode text clipboard contract (async-first and Native AOT safe).</summary>
public interface IClipboard
{
    /// <summary>Attempts to read plain Unicode text synchronously from the clipboard.</summary>
    bool TryGetText(out string text);

    /// <summary>Replaces the clipboard contents synchronously with <paramref name="text"/>.</summary>
    bool SetText(string text);

    /// <summary>Clears the clipboard contents synchronously.</summary>
    bool Clear();

    /// <summary>Asynchronously reads plain Unicode text from the clipboard without blocking the UI thread.</summary>
    ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(TryGetText(out var text) ? text : null);
    }

    /// <summary>Asynchronously replaces the clipboard contents without blocking the UI thread.</summary>
    ValueTask<bool> SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(SetText(text));
    }

    /// <summary>Asynchronously clears the clipboard contents without blocking the UI thread.</summary>
    ValueTask<bool> ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Clear());
    }
}

/// <summary>Deterministic in-memory <see cref="IClipboard"/> for headless execution and unit tests.</summary>
public sealed class InMemoryClipboard : IClipboard
{
    private string? _text;

    public bool TryGetText(out string text)
    {
        if (_text is not null)
        {
            text = _text;
            return true;
        }

        text = string.Empty;
        return false;
    }

    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
        return true;
    }

    public bool Clear()
    {
        _text = null;
        return true;
    }
}

public interface IPlatformHost : IDisposable
{
    TargetPlatformKind Platform { get; }
    RenderExecutionMode PreferredExecutionMode { get; }
    WindowMetrics CurrentMetrics { get; }
    IUiDispatcher Dispatcher => DefaultFallbackDispatcher;
    ISystemTrayIcon SystemTray => UnsupportedSystemTrayIcon.Instance;
    INotificationCenter Notifications => UnsupportedNotificationCenter.Instance;
    IFileDialogService FileDialogs => UnsupportedFileDialogService.Instance;
    IRenderBackend CreateRenderBackend();
    void RequestAnimationFrame(Action onFrame);

    private static readonly UiDispatcher DefaultFallbackDispatcher = new();
}
