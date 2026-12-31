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

    /// <summary>Soft-keyboard and IME configuration active for the current text input session.</summary>
    TextInputOptions ActiveOptions => default;

    /// <summary>Raised when the platform IME begins a composition session.</summary>
    event Action? CompositionStarted;

    /// <summary>Raised whenever the live preedit string or preedit cursor changes.</summary>
    event Action<ImeCompositionUpdate>? CompositionUpdated;

    /// <summary>Raised when the IME commits finalized text (e.g. CJK phrase).</summary>
    event Action<string>? CompositionCommitted;

    /// <summary>Raised when the platform IME ends or cancels the current composition session.</summary>
    event Action? CompositionEnded;

    void BeginTextInput(LayoutRect caretRect);

    /// <summary>
    /// Begins or updates an IME text input session with initial surrounding text, caret index, and
    /// <see cref="TextInputOptions"/> (keyboard layout, return action, auto-capitalize/correct, password privacy).
    /// </summary>
    void BeginTextInput(
        LayoutRect caretRect,
        string initialText = "",
        int caretIndex = 0,
        TextInputOptions options = default)
        => BeginTextInput(caretRect);

    /// <summary>Updates <see cref="ActiveOptions"/> for an already-active text input session when options change dynamically.</summary>
    void UpdateOptions(TextInputOptions options) { }

    void EndTextInput();
    void UpdateCaretRect(LayoutRect caretRect);
}

/// <summary>Deterministic headless <see cref="IImeBridge"/> for unit testing IME composition flows without an OS window.</summary>
public sealed class InMemoryImeBridge : IImeBridge
{
    public bool IsTextInputActive { get; private set; }
    public bool IsComposing { get; private set; }
    public LayoutRect CaretRect { get; private set; }
    public TextInputOptions ActiveOptions { get; private set; } = TextInputOptions.Default;
    public string InitialText { get; private set; } = string.Empty;
    public int CaretIndex { get; private set; }

    /// <summary>Number of times <see cref="UpdateCaretRect"/> or <see cref="BeginTextInput(LayoutRect)"/> positioned the IME caret.</summary>
    public int CaretRectUpdateCount { get; private set; }

    public event Action? CompositionStarted;
    public event Action<ImeCompositionUpdate>? CompositionUpdated;
    public event Action<string>? CompositionCommitted;
    public event Action? CompositionEnded;

    public void BeginTextInput(LayoutRect caretRect)
        => BeginTextInput(caretRect, string.Empty, 0, TextInputOptions.Default);

    public void BeginTextInput(
        LayoutRect caretRect,
        string initialText = "",
        int caretIndex = 0,
        TextInputOptions options = default)
    {
        InitialText = initialText ?? string.Empty;
        CaretIndex = Math.Clamp(caretIndex, 0, InitialText.Length);
        ActiveOptions = options;
        CaretRect = caretRect;
        CaretRectUpdateCount++;
        if (options.IsReadOnly)
        {
            IsTextInputActive = false;
            return;
        }

        IsTextInputActive = true;
    }

    public void UpdateOptions(TextInputOptions options)
    {
        ActiveOptions = options;
        if (options.IsReadOnly && IsTextInputActive)
        {
            EndTextInput();
        }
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

/// <summary>Platform-neutral clipboard contract supporting plain Unicode text and optional async image payloads (Native AOT safe).</summary>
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

    /// <summary>
    /// True when this clipboard implementation supports reading and writing image payloads on the active platform/backend.
    /// Defaults to <see langword="false"/> so text-only and legacy <see cref="IClipboard"/> implementations degrade gracefully.
    /// </summary>
    bool IsImageSupported => false;

    /// <summary>
    /// Asynchronously queries whether the clipboard currently holds an image payload readable via <see cref="GetImageAsync"/>.
    /// Returns <see langword="false"/> when image support is unavailable or when the clipboard holds only text/empty content.
    /// </summary>
    ValueTask<bool> HasImageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(false);
    }

    /// <summary>
    /// Asynchronously reads an image payload (prioritizing PNG) from the clipboard.
    /// Distinguish <see cref="ClipboardImageStatus.Success"/>, <see cref="ClipboardImageStatus.NoImage"/>,
    /// <see cref="ClipboardImageStatus.Unsupported"/>, <see cref="ClipboardImageStatus.Cancelled"/>, and
    /// <see cref="ClipboardImageStatus.Failed"/> via the returned <see cref="ClipboardImageReadResult"/>.
    /// </summary>
    ValueTask<ClipboardImageReadResult> GetImageAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Cancelled());
        }

        return ValueTask.FromResult(
            ClipboardImageReadResult.Unsupported("This clipboard implementation does not support image reading."));
    }

    /// <summary>
    /// Asynchronously writes an image payload to the clipboard, replacing existing clipboard contents.
    /// Distinguish <see cref="ClipboardImageStatus.Success"/>, <see cref="ClipboardImageStatus.Unsupported"/>,
    /// <see cref="ClipboardImageStatus.Cancelled"/>, and <see cref="ClipboardImageStatus.Failed"/> via the returned
    /// <see cref="ClipboardImageWriteResult"/>.
    /// </summary>
    ValueTask<ClipboardImageWriteResult> SetImageAsync(ClipboardImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Cancelled());
        }

        return ValueTask.FromResult(
            ClipboardImageWriteResult.Unsupported("This clipboard implementation does not support image writing."));
    }
}

/// <summary>Deterministic in-memory <see cref="IClipboard"/> supporting text, images, mutual exclusion, and fault injection for headless tests.</summary>
public sealed class InMemoryClipboard : IClipboard
{
    // Text and image are mutually exclusive; a single atomic reference holds string, ClipboardImage, or null.
    private object? _content;
    private volatile bool _isImageSupported = true;
    private volatile string? _simulatedImageReadFailure;
    private volatile string? _simulatedImageWriteFailure;
    private int _imageReadCount;
    private int _imageWriteCount;

    /// <summary>Controls whether image operations are reported as supported (defaults to <see langword="true"/>).</summary>
    public bool IsImageSupported
    {
        get => _isImageSupported;
        set => _isImageSupported = value;
    }

    /// <summary>When non-null, <see cref="GetImageAsync"/> returns <see cref="ClipboardImageStatus.Failed"/> with this message.</summary>
    public string? SimulatedImageReadFailure
    {
        get => _simulatedImageReadFailure;
        set => _simulatedImageReadFailure = value;
    }

    /// <summary>When non-null, <see cref="SetImageAsync"/> returns <see cref="ClipboardImageStatus.Failed"/> with this message.</summary>
    public string? SimulatedImageWriteFailure
    {
        get => _simulatedImageWriteFailure;
        set => _simulatedImageWriteFailure = value;
    }

    /// <summary>Number of non-cancelled <see cref="GetImageAsync"/> calls observed by this instance.</summary>
    public int ImageReadCount => Volatile.Read(ref _imageReadCount);

    /// <summary>Number of non-cancelled <see cref="SetImageAsync"/> calls observed by this instance.</summary>
    public int ImageWriteCount => Volatile.Read(ref _imageWriteCount);

    public bool TryGetText(out string text)
    {
        if (Volatile.Read(ref _content) is string currentText)
        {
            text = currentText;
            return true;
        }

        text = string.Empty;
        return false;
    }

    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Volatile.Write(ref _content, text);
        return true;
    }

    public bool Clear()
    {
        Volatile.Write(ref _content, null);
        return true;
    }

    public ValueTask<bool> HasImageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_isImageSupported && Volatile.Read(ref _content) is ClipboardImage);
    }

    public ValueTask<ClipboardImageReadResult> GetImageAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Cancelled());
        }

        Interlocked.Increment(ref _imageReadCount);
        if (!_isImageSupported)
        {
            return ValueTask.FromResult(
                ClipboardImageReadResult.Unsupported("Image operations are disabled on this InMemoryClipboard."));
        }

        var failure = _simulatedImageReadFailure;
        if (failure is not null)
        {
            return ValueTask.FromResult(ClipboardImageReadResult.Failed(failure));
        }

        if (Volatile.Read(ref _content) is not ClipboardImage image)
        {
            return ValueTask.FromResult(ClipboardImageReadResult.NoImage());
        }

        return ValueTask.FromResult(ClipboardImageReadResult.Ok(image));
    }

    public ValueTask<ClipboardImageWriteResult> SetImageAsync(ClipboardImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Cancelled());
        }

        Interlocked.Increment(ref _imageWriteCount);
        if (!_isImageSupported)
        {
            return ValueTask.FromResult(
                ClipboardImageWriteResult.Unsupported("Image operations are disabled on this InMemoryClipboard."));
        }

        var failure = _simulatedImageWriteFailure;
        if (failure is not null)
        {
            return ValueTask.FromResult(ClipboardImageWriteResult.Failed(failure));
        }

        Volatile.Write(ref _content, image);
        return ValueTask.FromResult(ClipboardImageWriteResult.Ok());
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
    ISecureStorage SecureStorage => UnsupportedSecureStorage.Instance;
    IRenderBackend CreateRenderBackend();
    void RequestAnimationFrame(Action onFrame);

    private static readonly UiDispatcher DefaultFallbackDispatcher = new();
}
