using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
#if BROWSER
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
#endif

namespace WowUI.Platform.Browser;

/// <summary>Mutation operation applied to the minimal browser ARIA accessibility mirror DOM.</summary>
public enum BrowserAriaPatchKind : byte
{
    Add = 1,
    Update = 2,
    Remove = 3
}

/// <summary>
/// Minimal accessibility-only DOM patch representing a single node in the browser ARIA mirror tree
/// (zero visual DOM layout/paint; assistive technology only).
/// </summary>
public readonly record struct BrowserAriaPatch(
    BrowserAriaPatchKind Kind,
    uint NodeId,
    uint ParentNodeId,
    string Role,
    string Label,
    string? Value,
    bool? Checked,
    bool Disabled,
    int TabIndex,
    float X,
    float Y,
    float Width,
    float Height);

/// <summary>Serialized metadata for a file chosen via the browser HTML <c>&lt;input type="file"&gt;</c> picker.</summary>
public readonly record struct BrowserSelectedFilePayload(
    string Name,
    long SizeBytes,
    string? ContentType,
    string? Path);

/// <summary>AOT-safe source-generated JSON serialization context for browser JS interop payloads.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BrowserAriaPatch))]
[JsonSerializable(typeof(BrowserAriaPatch[]))]
[JsonSerializable(typeof(IReadOnlyList<BrowserAriaPatch>))]
[JsonSerializable(typeof(BrowserSelectedFilePayload))]
[JsonSerializable(typeof(BrowserSelectedFilePayload[]))]
internal sealed partial class BrowserInteropJsonContext : JsonSerializerContext;

/// <summary>
/// Mockable contract abstracting the browser DOM / JavaScript runtime (<c>wwwroot/wowui-skwasm.js</c>)
/// so all browser platform flows (canvas presentation, rAF scheduling, hidden &lt;input&gt; IME, clipboard,
/// web font fetching, and ARIA mirror diffing) are 100% deterministically testable on desktop hosts.
/// </summary>
public interface IBrowserJsHost : INativeWebGl2GpuBridge
{
    /// <summary>True when running against a live browser WebGL2 canvas (for GPU-accelerated textured quad presentation or Skia GL).</summary>
    bool SupportsWebGl2 { get; }

    /// <inheritdoc />
    bool INativeWebGl2GpuBridge.IsLiveWebGl2Available => SupportsWebGl2;

    /// <inheritdoc />
    bool INativeWebGl2GpuBridge.InitializeWebGl2Pipeline(string vertexShaderGlslEs300, string fragmentShaderGlslEs300) => false;

    /// <inheritdoc />
    void INativeWebGl2GpuBridge.ResizeWebGl2Viewport(int physicalWidth, int physicalHeight, float devicePixelRatio) { }

    /// <inheritdoc />
    void INativeWebGl2GpuBridge.UploadWebGl2Atlas(
        bool isColorRgba,
        int fullWidth,
        int fullHeight,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        uint version)
    {
    }

    /// <inheritdoc />
    ulong INativeWebGl2GpuBridge.UploadWebGl2Texture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888) => 0UL;

    /// <inheritdoc />
    void INativeWebGl2GpuBridge.ReleaseWebGl2Texture(ulong textureHandle) { }

    /// <inheritdoc />
    bool INativeWebGl2GpuBridge.SubmitWebGl2FrameBatches(
        ReadOnlySpan<byte> rootInstancesBytes,
        int rootInstanceCount,
        ReadOnlySpan<byte> batchesBytes,
        int totalBatchCount,
        int rootBatchStart,
        int rootBatchCount,
        ReadOnlySpan<byte> offscreenInstancesBytes,
        int offscreenInstanceCount,
        ReadOnlySpan<byte> offscreenPassesBytes,
        int offscreenPassCount,
        uint clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame,
        out byte[]? capturedRgbaPixels)
    {
        capturedRgbaPixels = null;
        return false;
    }

    /// <summary>
    /// True only when an Emscripten / native WebGL2 GL context has been registered and made current for
    /// SkiaSharp <c>GRContext.CreateGl()</c> calls (false when JS owns the WebGL2 canvas for RGBA quad blitting).
    /// </summary>
    bool HasNativeSkiaGlContext => false;

    /// <summary>Resizes the backing HTML &lt;canvas&gt; for the given logical viewport and <c>devicePixelRatio</c>.</summary>
    void ConfigureCanvas(float logicalWidth, float logicalHeight, float devicePixelRatio);

    /// <summary>Blits a contiguous RGBA8888 frame from WASM linear memory onto the browser &lt;canvas&gt;.</summary>
    void PresentRgbaPixels(ReadOnlySpan<byte> rgbaPixels, int physicalWidth, int physicalHeight);

    /// <summary>Flushes/presents a Skwasm WebGL2 frame rendered directly into the canvas WebGL2 framebuffer.</summary>
    void PresentWebGl2Frame(int physicalWidth, int physicalHeight);

    /// <summary>Schedules a single-threaded <c>window.requestAnimationFrame</c> callback and returns its request handle.</summary>
    int RequestAnimationFrame(Action<double> onFrame);

    /// <summary>Cancels a pending <c>requestAnimationFrame</c> callback.</summary>
    void CancelAnimationFrame(int requestId);

    /// <summary>Updates the CSS cursor style on the host canvas element.</summary>
    void SetCursor(CursorKind cursor);

    /// <summary>Focuses and positions the hidden DOM &lt;input&gt; proxy at <paramref name="caretRect"/> for CJK IME composition.</summary>
    void ShowImeInput(LayoutRect caretRect, string initialText = "");

    /// <summary>Repositions the hidden DOM &lt;input&gt; proxy to track the active text caret.</summary>
    void UpdateImeCaretRect(LayoutRect caretRect);

    /// <summary>Blurs and hides the DOM &lt;input&gt; IME proxy when text input focus ends.</summary>
    void HideImeInput();

    /// <summary>Attempts to read plain Unicode text synchronously from the host clipboard cache/bridge.</summary>
    bool TryReadClipboardText(out string text);

    /// <summary>Writes plain Unicode text to the browser clipboard.</summary>
    bool WriteClipboardText(string text);

    /// <summary>Clears the browser clipboard contents.</summary>
    bool ClearClipboard();

    /// <summary>Asynchronously reads plain Unicode text from the browser clipboard (<c>navigator.clipboard.readText()</c>).</summary>
    ValueTask<string?> ReadClipboardTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(TryReadClipboardText(out var text) ? text : null);
    }

    /// <summary>Asynchronously writes plain Unicode text to the browser clipboard (<c>navigator.clipboard.writeText()</c>).</summary>
    ValueTask<bool> WriteClipboardTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(WriteClipboardText(text));
    }

    /// <summary>Fetches raw font bytes (TTF/OTF/WOFF) asynchronously from a URL via browser <c>fetch()</c>.</summary>
    ValueTask<byte[]?> FetchFontBytesAsync(string url, CancellationToken cancellationToken = default);

    /// <summary>Applies incremental ARIA mirror DOM patches (Add/Update/Remove) to the accessibility container.</summary>
    void ApplyAriaPatches(IReadOnlyList<BrowserAriaPatch> patches);

    /// <summary>Moves DOM accessibility focus to the mirrored ARIA element corresponding to <paramref name="nodeRawId"/>.</summary>
    void FocusAriaNode(uint nodeRawId);

    /// <summary>Returns the current browser Web Notifications permission state.</summary>
    NotificationPermissionStatus GetNotificationPermission() => NotificationPermissionStatus.Unsupported;

    /// <summary>Requests browser Web Notifications permission (<c>Notification.requestPermission()</c>).</summary>
    ValueTask<NotificationPermissionStatus> RequestNotificationPermissionAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult(NotificationPermissionStatus.Unsupported);

    /// <summary>Displays a browser notification via <c>new Notification(title, options)</c>.</summary>
    bool ShowNotification(string id, string title, string body, string? iconUrl, bool silent) => false;

    /// <summary>Closes a browser notification by its tag/ID.</summary>
    bool DismissNotification(string id) => false;

    /// <summary>Closes all active browser notifications tracked by this host.</summary>
    void ClearNotifications() { }

    /// <summary>Updates the PWA/browser app badge via <c>navigator.setAppBadge</c>/<c>clearAppBadge</c>.</summary>
    bool SetAppBadgeCount(int count) => false;

    /// <summary>Opens the browser's native file/directory picker (<c>&lt;input type="file"&gt;</c>).</summary>
    ValueTask<IReadOnlyList<SelectedFileInfo>> OpenFilePickerAsync(
        string accept,
        bool allowMultiple,
        bool selectDirectory,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<SelectedFileInfo>>(Array.Empty<SelectedFileInfo>());

    /// <summary>Triggers a browser file download (<c>&lt;a download&gt;</c>) for save-file flows.</summary>
    bool SaveFileDownload(string suggestedFileName, string? contentType = null, byte[]? contentBytes = null) => false;
}

/// <summary>
/// Deterministic in-memory <see cref="IBrowserJsHost"/> recording all browser runtime calls for unit tests
/// and headless simulation without a live browser or JavaScript engine.
/// </summary>
public sealed class InMemoryBrowserJsHost : IBrowserJsHost
{
    private readonly Dictionary<int, Action<double>> _pendingRafCallbacks = new();
    private readonly Dictionary<string, byte[]> _mockFontResponses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Title, string Body, string? IconUrl, bool Silent)> _activeNotifications = new(StringComparer.Ordinal);
    private readonly List<BrowserAriaPatch[]> _appliedAriaBatches = new();
    private readonly List<LayoutRect> _imeCaretHistory = new();
    private readonly Queue<IReadOnlyList<SelectedFileInfo>> _queuedFilePickerResults = new();
    private readonly List<(string FileName, string? ContentType, byte[]? ContentBytes)> _saveDownloads = new();
    private readonly Dictionary<ulong, (int Width, int Height)> _mockGpuTextures = new();
    private ulong _nextMockGpuTextureHandle;
    private bool _webGl2PipelineInitialized;
    private byte[] _lastPresentedRgba = [];
    private int _nextRafId = 1;
    private string? _clipboardText;
    private NotificationPermissionStatus _notificationPermission = NotificationPermissionStatus.NotDetermined;

    /// <summary>
    /// When true, disables the simulated <see cref="INativeWebGl2GpuBridge"/> on this in-memory host so
    /// <c>WowUI.Rendering.Gpu</c> falls back to <c>HeadlessGpuDevice</c>.
    /// </summary>
    public bool DisableWebGl2GpuBridge { get; set; }

    /// <summary>
    /// When true, disables simulated Canvas2D system typography on this in-memory host so
    /// <c>BrowserCanvasTextEngine</c> falls back to <c>ManagedFallbackTextEngine</c>.
    /// </summary>
    public bool DisableCanvasTypography { get; set; }

    /// <summary>
    /// When true (default), <see cref="INativeWebGl2GpuBridge.SubmitWebGl2FrameBatches"/> supports deterministic
    /// RGBA8888 software preview readback for headless CLI and unit-test verification.
    /// </summary>
    public bool EnableMockWebGl2Readback { get; set; } = true;

    /// <summary>
    /// When true (default), <see cref="RequestAnimationFrame"/> invokes callbacks immediately so synchronous
    /// <see cref="IPlatformHost.RequestAnimationFrame"/> callers execute deterministically. Set to false to test queued rAF pacing.
    /// </summary>
    public bool AutoFlushAnimationFrames { get; set; } = true;

    /// <summary>Simulated current monotonic animation timestamp in milliseconds.</summary>
    public double CurrentTimestampMs { get; set; }

    /// <inheritdoc />
    public bool SupportsWebGl2 { get; set; }

    /// <summary>Most recently configured logical canvas width.</summary>
    public float LastLogicalWidth { get; private set; }

    /// <summary>Most recently configured logical canvas height.</summary>
    public float LastLogicalHeight { get; private set; }

    /// <summary>Most recently configured <c>devicePixelRatio</c>.</summary>
    public float LastDevicePixelRatio { get; private set; } = 1f;

    /// <summary>Number of times <see cref="ConfigureCanvas"/> was invoked.</summary>
    public int CanvasConfigureCount { get; private set; }

    /// <summary>Number of CPU raster RGBA pixel frames presented.</summary>
    public int RgbaPresentedFrameCount { get; private set; }

    /// <summary>Number of WebGL2 GPU frames presented.</summary>
    public int WebGl2PresentedFrameCount { get; private set; }

    /// <summary>Byte length of the most recently presented RGBA8888 pixel frame.</summary>
    public int LastPresentedByteLength { get; private set; }

    /// <summary>Physical width of the most recently presented frame.</summary>
    public int LastPresentedWidth { get; private set; }

    /// <summary>Physical height of the most recently presented frame.</summary>
    public int LastPresentedHeight { get; private set; }

    /// <summary>Most recently requested CSS cursor kind.</summary>
    public CursorKind LastCursor { get; private set; } = CursorKind.Default;

    /// <summary>True while the hidden IME &lt;input&gt; proxy is shown/active.</summary>
    public bool IsImeInputVisible { get; private set; }

    /// <summary>Most recent IME caret rect sent to the hidden &lt;input&gt; proxy.</summary>
    public LayoutRect LastImeCaretRect { get; private set; }

    /// <summary>Full chronological history of IME caret rectangles pushed to JS.</summary>
    public IReadOnlyList<LayoutRect> ImeCaretHistory => _imeCaretHistory;

    /// <summary>Number of queued rAF callbacks waiting to run.</summary>
    public int PendingAnimationFrameCount => _pendingRafCallbacks.Count;

    /// <summary>All ARIA patch batches applied to the accessibility mirror.</summary>
    public IReadOnlyList<BrowserAriaPatch[]> AppliedAriaBatches => _appliedAriaBatches;

    /// <summary>Most recently focused ARIA mirror node ID.</summary>
    public uint LastFocusedAriaNodeId { get; private set; }

    /// <summary>Permission result returned by <see cref="RequestNotificationPermissionAsync"/>.</summary>
    public NotificationPermissionStatus NextNotificationPermissionOutcome { get; set; } = NotificationPermissionStatus.Granted;

    /// <summary>Active browser notifications displayed in this in-memory host.</summary>
    public IReadOnlyDictionary<string, (string Title, string Body, string? IconUrl, bool Silent)> ActiveNotifications => _activeNotifications;

    /// <summary>Most recently applied PWA badge count.</summary>
    public int LastAppBadgeCount { get; private set; }

    /// <summary>Number of file/folder picker invocations.</summary>
    public int FilePickerRequestCount { get; private set; }

    /// <summary>Most recent HTML <c>accept</c> attribute passed to <see cref="OpenFilePickerAsync"/>.</summary>
    public string? LastFilePickerAccept { get; private set; }

    /// <summary>Most recent <c>allowMultiple</c> flag passed to <see cref="OpenFilePickerAsync"/>.</summary>
    public bool LastFilePickerAllowMultiple { get; private set; }

    /// <summary>Most recent <c>selectDirectory</c> flag passed to <see cref="OpenFilePickerAsync"/>.</summary>
    public bool LastFilePickerSelectDirectory { get; private set; }

    /// <summary>All file save downloads triggered via <see cref="SaveFileDownload"/>.</summary>
    public IReadOnlyList<(string FileName, string? ContentType, byte[]? ContentBytes)> SaveDownloads => _saveDownloads;

    /// <summary>True once <see cref="INativeWebGl2GpuBridge.InitializeWebGl2Pipeline"/> has succeeded on this mock host.</summary>
    public bool IsMockWebGl2PipelineInitialized => _webGl2PipelineInitialized;

    /// <summary>Most recently presented or synthesized RGBA8888 frame pixels on this mock host.</summary>
    public ReadOnlySpan<byte> LastPresentedRgbaPixels => _lastPresentedRgba;

    bool INativeWebGl2GpuBridge.IsLiveWebGl2Available => !DisableWebGl2GpuBridge;

    bool INativeWebGl2GpuBridge.SupportsCanvasTypography => !DisableCanvasTypography;

    bool INativeWebGl2GpuBridge.SupportsWebGl2Readback => !DisableWebGl2GpuBridge && EnableMockWebGl2Readback;

    /// <summary>Queues a deterministic file picker result for the next <see cref="OpenFilePickerAsync"/> call.</summary>
    public void EnqueueFilePickerResult(params SelectedFileInfo[] files)
        => _queuedFilePickerResults.Enqueue(files ?? Array.Empty<SelectedFileInfo>());

    /// <summary>Configures the simulated <c>Notification.permission</c> value for tests.</summary>
    public void SetMockNotificationPermission(NotificationPermissionStatus status) => _notificationPermission = status;

    /// <summary>Registers mock font file bytes returned by <see cref="FetchFontBytesAsync"/> for <paramref name="url"/>.</summary>
    public void RegisterMockFontUrl(string url, byte[] fontBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentNullException.ThrowIfNull(fontBytes);
        _mockFontResponses[url] = fontBytes;
    }

    /// <summary>Executes all currently queued <c>requestAnimationFrame</c> callbacks with <paramref name="timestampMs"/>.</summary>
    public int FlushAnimationFrames(double timestampMs)
    {
        CurrentTimestampMs = timestampMs;
        if (_pendingRafCallbacks.Count == 0) return 0;

        var callbacks = _pendingRafCallbacks.Values.ToArray();
        _pendingRafCallbacks.Clear();
        for (var i = 0; i < callbacks.Length; i++)
        {
            callbacks[i](timestampMs);
        }
        return callbacks.Length;
    }

    /// <inheritdoc />
    public void ConfigureCanvas(float logicalWidth, float logicalHeight, float devicePixelRatio)
    {
        LastLogicalWidth = logicalWidth;
        LastLogicalHeight = logicalHeight;
        LastDevicePixelRatio = devicePixelRatio;
        CanvasConfigureCount++;
    }

    /// <inheritdoc />
    public void PresentRgbaPixels(ReadOnlySpan<byte> rgbaPixels, int physicalWidth, int physicalHeight)
    {
        RgbaPresentedFrameCount++;
        LastPresentedByteLength = rgbaPixels.Length;
        LastPresentedWidth = physicalWidth;
        LastPresentedHeight = physicalHeight;
        if (!rgbaPixels.IsEmpty)
        {
            if (_lastPresentedRgba.Length != rgbaPixels.Length)
            {
                _lastPresentedRgba = new byte[rgbaPixels.Length];
            }
            rgbaPixels.CopyTo(_lastPresentedRgba);
        }
    }

    /// <inheritdoc />
    public void PresentWebGl2Frame(int physicalWidth, int physicalHeight)
    {
        WebGl2PresentedFrameCount++;
        LastPresentedWidth = physicalWidth;
        LastPresentedHeight = physicalHeight;
    }

    /// <inheritdoc />
    public int RequestAnimationFrame(Action<double> onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        var id = _nextRafId++;
        if (AutoFlushAnimationFrames)
        {
            CurrentTimestampMs += 16.6667;
            onFrame(CurrentTimestampMs);
            return id;
        }

        _pendingRafCallbacks[id] = onFrame;
        return id;
    }

    /// <inheritdoc />
    public void CancelAnimationFrame(int requestId) => _pendingRafCallbacks.Remove(requestId);

    /// <inheritdoc />
    public void SetCursor(CursorKind cursor) => LastCursor = cursor;

    /// <inheritdoc />
    public void ShowImeInput(LayoutRect caretRect, string initialText = "")
    {
        IsImeInputVisible = true;
        LastImeCaretRect = caretRect;
        _imeCaretHistory.Add(caretRect);
    }

    /// <inheritdoc />
    public void UpdateImeCaretRect(LayoutRect caretRect)
    {
        LastImeCaretRect = caretRect;
        _imeCaretHistory.Add(caretRect);
    }

    /// <inheritdoc />
    public void HideImeInput() => IsImeInputVisible = false;

    /// <inheritdoc />
    public bool TryReadClipboardText(out string text)
    {
        if (_clipboardText is not null)
        {
            text = _clipboardText;
            return true;
        }
        text = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public bool WriteClipboardText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _clipboardText = text;
        return true;
    }

    /// <inheritdoc />
    public bool ClearClipboard()
    {
        _clipboardText = null;
        return true;
    }

    /// <inheritdoc />
    public ValueTask<byte[]?> FetchFontBytesAsync(string url, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_mockFontResponses.TryGetValue(url, out var bytes) ? bytes : null);
    }

    /// <inheritdoc />
    public void ApplyAriaPatches(IReadOnlyList<BrowserAriaPatch> patches)
    {
        ArgumentNullException.ThrowIfNull(patches);
        if (patches.Count == 0) return;

        var copy = new BrowserAriaPatch[patches.Count];
        for (var i = 0; i < patches.Count; i++)
        {
            copy[i] = patches[i];
        }
        _appliedAriaBatches.Add(copy);
    }

    /// <inheritdoc />
    public void FocusAriaNode(uint nodeRawId) => LastFocusedAriaNodeId = nodeRawId;

    /// <inheritdoc />
    public NotificationPermissionStatus GetNotificationPermission() => _notificationPermission;

    /// <inheritdoc />
    public ValueTask<NotificationPermissionStatus> RequestNotificationPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_notificationPermission is NotificationPermissionStatus.Unknown or NotificationPermissionStatus.NotDetermined)
        {
            _notificationPermission = NextNotificationPermissionOutcome;
        }
        return ValueTask.FromResult(_notificationPermission);
    }

    /// <inheritdoc />
    public bool ShowNotification(string id, string title, string body, string? iconUrl, bool silent)
    {
        if (_notificationPermission != NotificationPermissionStatus.Granted) return false;
        _activeNotifications[id] = (title, body, iconUrl, silent);
        return true;
    }

    /// <inheritdoc />
    public bool DismissNotification(string id) => _activeNotifications.Remove(id);

    /// <inheritdoc />
    public void ClearNotifications() => _activeNotifications.Clear();

    /// <inheritdoc />
    public bool SetAppBadgeCount(int count)
    {
        LastAppBadgeCount = Math.Max(0, count);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> OpenFilePickerAsync(
        string accept,
        bool allowMultiple,
        bool selectDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FilePickerRequestCount++;
        LastFilePickerAccept = accept;
        LastFilePickerAllowMultiple = allowMultiple;
        LastFilePickerSelectDirectory = selectDirectory;

        if (_queuedFilePickerResults.Count > 0)
        {
            return ValueTask.FromResult(_queuedFilePickerResults.Dequeue());
        }
        return ValueTask.FromResult<IReadOnlyList<SelectedFileInfo>>(Array.Empty<SelectedFileInfo>());
    }

    /// <inheritdoc />
    public bool SaveFileDownload(string suggestedFileName, string? contentType = null, byte[]? contentBytes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suggestedFileName);
        _saveDownloads.Add((suggestedFileName, contentType, contentBytes));
        return true;
    }

    /// <summary>Serializes <paramref name="patches"/> with the Native AOT-safe source-generated JSON context.</summary>
    public static string SerializeAriaPatchesJson(IReadOnlyList<BrowserAriaPatch> patches)
        => JsonSerializer.Serialize(patches, BrowserInteropJsonContext.Default.IReadOnlyListBrowserAriaPatch);

    bool INativeWebGl2GpuBridge.InitializeWebGl2Pipeline(string vertexShaderGlslEs300, string fragmentShaderGlslEs300)
    {
        if (DisableWebGl2GpuBridge
            || string.IsNullOrWhiteSpace(vertexShaderGlslEs300)
            || string.IsNullOrWhiteSpace(fragmentShaderGlslEs300))
        {
            return false;
        }

        _webGl2PipelineInitialized = true;
        return true;
    }

    void INativeWebGl2GpuBridge.ResizeWebGl2Viewport(int physicalWidth, int physicalHeight, float devicePixelRatio)
    {
        LastDevicePixelRatio = devicePixelRatio > 0f ? devicePixelRatio : 1f;
        if (physicalWidth > 0 && physicalHeight > 0)
        {
            LastPresentedWidth = physicalWidth;
            LastPresentedHeight = physicalHeight;
        }
    }

    void INativeWebGl2GpuBridge.UploadWebGl2Atlas(
        bool isColorRgba,
        int fullWidth,
        int fullHeight,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        uint version)
    {
        _ = isColorRgba;
        _ = fullWidth;
        _ = fullHeight;
        _ = fullPixels;
        _ = dirtyX;
        _ = dirtyY;
        _ = dirtyW;
        _ = dirtyH;
        _ = version;
    }

    ulong INativeWebGl2GpuBridge.UploadWebGl2Texture(
        ulong existingHandle,
        int width,
        int height,
        ReadOnlySpan<byte> premultipliedRgba8888)
    {
        if (DisableWebGl2GpuBridge || width <= 0 || height <= 0 || premultipliedRgba8888.Length < width * height * 4)
        {
            return 0UL;
        }

        var handle = existingHandle != 0UL && _mockGpuTextures.ContainsKey(existingHandle)
            ? existingHandle
            : ++_nextMockGpuTextureHandle;
        _mockGpuTextures[handle] = (width, height);
        return handle;
    }

    void INativeWebGl2GpuBridge.ReleaseWebGl2Texture(ulong textureHandle)
    {
        if (textureHandle != 0UL)
        {
            _ = _mockGpuTextures.Remove(textureHandle);
        }
    }

    bool INativeWebGl2GpuBridge.SubmitWebGl2FrameBatches(
        ReadOnlySpan<byte> rootInstancesBytes,
        int rootInstanceCount,
        ReadOnlySpan<byte> batchesBytes,
        int totalBatchCount,
        int rootBatchStart,
        int rootBatchCount,
        ReadOnlySpan<byte> offscreenInstancesBytes,
        int offscreenInstanceCount,
        ReadOnlySpan<byte> offscreenPassesBytes,
        int offscreenPassCount,
        uint clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame,
        out byte[]? capturedRgbaPixels)
    {
        _ = batchesBytes;
        _ = totalBatchCount;
        _ = rootBatchStart;
        _ = rootBatchCount;
        _ = offscreenInstancesBytes;
        _ = offscreenInstanceCount;
        _ = offscreenPassesBytes;
        _ = offscreenPassCount;

        capturedRgbaPixels = null;
        if (DisableWebGl2GpuBridge || !_webGl2PipelineInitialized || viewportPhysicalWidth <= 0 || viewportPhysicalHeight <= 0)
        {
            return false;
        }

        WebGl2PresentedFrameCount++;
        LastPresentedWidth = viewportPhysicalWidth;
        LastPresentedHeight = viewportPhysicalHeight;

        var needsSoftwarePreview = (captureFrame && EnableMockWebGl2Readback) || !SupportsWebGl2;
        if (needsSoftwarePreview)
        {
            var preview = RasterizeDeterministicPreviewRgba(
                rootInstancesBytes,
                rootInstanceCount,
                clearColorRgba,
                viewportPhysicalWidth,
                viewportPhysicalHeight);

            if (!SupportsWebGl2)
            {
                PresentRgbaPixels(preview, viewportPhysicalWidth, viewportPhysicalHeight);
            }

            if (captureFrame && EnableMockWebGl2Readback)
            {
                capturedRgbaPixels = preview;
            }
        }

        return true;
    }

    void INativeWebGl2GpuBridge.TrimWebGl2Resources() => _mockGpuTextures.TrimExcess();

    float INativeWebGl2GpuBridge.MeasureSystemTextAdvance(
        string text,
        string fontFamily,
        float fontSizePx,
        int fontWeight,
        bool italic)
    {
        _ = italic;
        if (DisableCanvasTypography)
        {
            return -1f;
        }
        if (string.IsNullOrEmpty(text))
        {
            return 0f;
        }

        var size = MathF.Max(1f, fontSizePx);
        var isMono = !string.IsNullOrWhiteSpace(fontFamily)
            && (fontFamily.Contains("mono", StringComparison.OrdinalIgnoreCase)
                || fontFamily.Contains("Consolas", StringComparison.OrdinalIgnoreCase)
                || fontFamily.Contains("Cascadia", StringComparison.OrdinalIgnoreCase));
        var weightScale = fontWeight >= 600 ? 1.04f : 1.0f;

        var total = 0f;
        for (var i = 0; i < text.Length;)
        {
            var emojiLen = FontFallbackResolver.TryReadEmojiClusterLength(text.AsSpan(), i);
            if (emojiLen > 0)
            {
                total += size * 1.05f;
                i += emojiLen;
                continue;
            }

            var c = text[i];
            int cp;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(c, text[i + 1]);
                i += 2;
            }
            else
            {
                cp = c;
                i++;
            }

            if (cp is 0xFE0E or 0xFE0F or 0x200D)
            {
                continue;
            }

            if (isMono)
            {
                total += (cp >= 0x2E80 ? size : size * 0.60f) * weightScale;
            }
            else if ((cp >= 0x2E80 && cp <= 0xFFEF) || (cp >= 0x1F000 && cp <= 0x3FFFF))
            {
                total += size;
            }
            else if (cp is ' ' or 'i' or 'l' or 'I' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' or '`' or 't' or 'f' or 'j' or 'r')
            {
                total += size * 0.35f * weightScale;
            }
            else if (cp is 'W' or 'M' or 'm' or 'w' or '@' or '%')
            {
                total += size * 0.85f * weightScale;
            }
            else
            {
                total += size * 0.58f * weightScale;
            }
        }

        return total;
    }

    bool INativeWebGl2GpuBridge.TryRasterizeSystemGlyph(
        string clusterText,
        string fontFamily,
        float fontSizePhysPx,
        int fontWeight,
        bool italic,
        Span<byte> destinationBuffer,
        out WebGl2SystemGlyphMetrics metrics)
    {
        if (DisableCanvasTypography || string.IsNullOrEmpty(clusterText))
        {
            metrics = default;
            return false;
        }

        var adv = ((INativeWebGl2GpuBridge)this).MeasureSystemTextAdvance(clusterText, fontFamily, fontSizePhysPx, fontWeight, italic);
        if (clusterText.Length == 1 && char.IsWhiteSpace(clusterText[0]))
        {
            metrics = new WebGl2SystemGlyphMetrics(0, 0, 0f, 0f, MathF.Max(0f, adv), IsColorRgba: false);
            return true;
        }

        var isColor = FontFallbackResolver.ContainsEmojiGlyph(clusterText.AsSpan());
        var glyphW = Math.Clamp((int)MathF.Round(MathF.Max(2f, adv)), 2, 128);
        var glyphH = Math.Clamp((int)MathF.Round(MathF.Max(2f, fontSizePhysPx * (isColor ? 0.92f : 0.76f))), 2, 128);
        var bearingY = -MathF.Round(fontSizePhysPx * (isColor ? 0.82f : 0.72f));
        var requiredBytes = isColor ? glyphW * glyphH * 4 : glyphW * glyphH;
        if (destinationBuffer.Length < requiredBytes)
        {
            metrics = default;
            return false;
        }

        var seed = (uint)clusterText[0];
        if (isColor)
        {
            var r = (byte)(80 + (seed * 53u) % 160u);
            var g = (byte)(70 + (seed * 97u) % 160u);
            var b = (byte)(90 + (seed * 131u) % 150u);
            var slice = destinationBuffer[..requiredBytes];
            for (var p = 0; p + 3 < slice.Length; p += 4)
            {
                slice[p] = r;
                slice[p + 1] = g;
                slice[p + 2] = b;
                slice[p + 3] = 255;
            }
        }
        else
        {
            destinationBuffer[..requiredBytes].Fill(216);
        }

        metrics = new WebGl2SystemGlyphMetrics(glyphW, glyphH, BearingXPhys: 0f, BearingYPhys: bearingY, AdvanceXPhys: MathF.Max(0f, adv), isColor);
        return true;
    }

    private static byte[] RasterizeDeterministicPreviewRgba(
        ReadOnlySpan<byte> rootInstancesBytes,
        int rootInstanceCount,
        uint clearColorRgba,
        int width,
        int height)
    {
        var totalBytes = checked(width * height * 4);
        var pixels = new byte[totalBytes];

        var clearA = (byte)((clearColorRgba >> 24) & 0xFFu);
        var clearR = (byte)((clearColorRgba >> 16) & 0xFFu);
        var clearG = (byte)((clearColorRgba >> 8) & 0xFFu);
        var clearB = (byte)(clearColorRgba & 0xFFu);

        for (var i = 0; i + 3 < totalBytes; i += 4)
        {
            pixels[i] = clearR;
            pixels[i + 1] = clearG;
            pixels[i + 2] = clearB;
            pixels[i + 3] = clearA;
        }

        const int InstanceStride = 128;
        var availableCount = Math.Min(rootInstanceCount, rootInstancesBytes.Length / InstanceStride);
        if (availableCount <= 0)
        {
            return pixels;
        }

        var floats = MemoryMarshal.Cast<byte, float>(rootInstancesBytes[..(availableCount * InstanceStride)]);
        for (var inst = 0; inst < availableCount; inst++)
        {
            var baseIdx = inst * 32;
            var lx = floats[baseIdx];
            var ly = floats[baseIdx + 1];
            var lw = floats[baseIdx + 2];
            var lh = floats[baseIdx + 3];
            if (lw <= 0f || lh <= 0f)
            {
                continue;
            }

            var pr = Math.Clamp(floats[baseIdx + 8], 0f, 1f);
            var pg = Math.Clamp(floats[baseIdx + 9], 0f, 1f);
            var pb = Math.Clamp(floats[baseIdx + 10], 0f, 1f);
            var pa = Math.Clamp(floats[baseIdx + 11], 0f, 1f);

            var m11 = floats[baseIdx + 20];
            var m22 = floats[baseIdx + 23];
            var tx = floats[baseIdx + 24];
            var ty = floats[baseIdx + 25];
            var kind = (int)MathF.Round(floats[baseIdx + 26]);

            if (kind == 6)
            {
                // Modulate text glyph mask coverage so text visibly contrasts with background without solid block fill.
                pr *= 0.82f;
                pg *= 0.82f;
                pb *= 0.82f;
                pa *= 0.82f;
            }

            if (pa <= 0.004f)
            {
                continue;
            }

            var clipL = floats[baseIdx + 28];
            var clipT = floats[baseIdx + 29];
            var clipR = floats[baseIdx + 30];
            var clipB = floats[baseIdx + 31];

            var sx = MathF.Abs(m11) > 1e-4f ? m11 : 1f;
            var sy = MathF.Abs(m22) > 1e-4f ? m22 : 1f;
            var px0 = lx * sx + tx;
            var py0 = ly * sy + ty;
            var px1 = (lx + lw) * sx + tx;
            var py1 = (ly + lh) * sy + ty;
            if (px1 < px0) (px0, px1) = (px1, px0);
            if (py1 < py0) (py0, py1) = (py1, py0);

            var x0 = Math.Clamp((int)MathF.Floor(MathF.Max(px0, clipL)), 0, width);
            var y0 = Math.Clamp((int)MathF.Floor(MathF.Max(py0, clipT)), 0, height);
            var x1 = Math.Clamp((int)MathF.Ceiling(MathF.Min(px1, clipR)), x0, width);
            var y1 = Math.Clamp((int)MathF.Ceiling(MathF.Min(py1, clipB)), y0, height);
            if (x1 <= x0 || y1 <= y0)
            {
                continue;
            }

            var srcR = (int)MathF.Round(pr * 255f);
            var srcG = (int)MathF.Round(pg * 255f);
            var srcB = (int)MathF.Round(pb * 255f);
            var srcA = (int)MathF.Round(pa * 255f);
            var invA = 255 - srcA;

            if (kind == 1)
            {
                // Stroked border rectangle: paint only the 4 border edges rather than overwriting interior fill.
                var strokePx = Math.Max(1, (int)MathF.Round(MathF.Max(1f, floats[baseIdx + 16]) * MathF.Abs(sx)));
                for (var y = y0; y < y1; y++)
                {
                    var rowOff = y * width * 4;
                    var isTopOrBottom = y < y0 + strokePx || y >= y1 - strokePx;
                    if (isTopOrBottom)
                    {
                        BlendSpanPremul(pixels, rowOff, x0, x1, srcR, srcG, srcB, srcA, invA);
                    }
                    else
                    {
                        BlendSpanPremul(pixels, rowOff, x0, Math.Min(x1, x0 + strokePx), srcR, srcG, srcB, srcA, invA);
                        BlendSpanPremul(pixels, rowOff, Math.Max(x0 + strokePx, x1 - strokePx), x1, srcR, srcG, srcB, srcA, invA);
                    }
                }
                continue;
            }

            for (var y = y0; y < y1; y++)
            {
                var rowOff = y * width * 4;
                BlendSpanPremul(pixels, rowOff, x0, x1, srcR, srcG, srcB, srcA, invA);
            }
        }

        return pixels;
    }

    private static void BlendSpanPremul(
        byte[] pixels,
        int rowByteOffset,
        int x0,
        int x1,
        int srcR,
        int srcG,
        int srcB,
        int srcA,
        int invA)
    {
        if (invA <= 0)
        {
            var r = (byte)Math.Clamp(srcR, 0, 255);
            var g = (byte)Math.Clamp(srcG, 0, 255);
            var b = (byte)Math.Clamp(srcB, 0, 255);
            for (var x = x0; x < x1; x++)
            {
                var di = rowByteOffset + x * 4;
                pixels[di] = r;
                pixels[di + 1] = g;
                pixels[di + 2] = b;
                pixels[di + 3] = 255;
            }
            return;
        }

        for (var x = x0; x < x1; x++)
        {
            var di = rowByteOffset + x * 4;
            pixels[di] = (byte)Math.Min(255, srcR + ((pixels[di] * invA + 127) / 255));
            pixels[di + 1] = (byte)Math.Min(255, srcG + ((pixels[di + 1] * invA + 127) / 255));
            pixels[di + 2] = (byte)Math.Min(255, srcB + ((pixels[di + 2] * invA + 127) / 255));
            pixels[di + 3] = (byte)Math.Min(255, srcA + ((pixels[di + 3] * invA + 127) / 255));
        }
    }
}

/// <summary>
/// Token-keyed single-threaded <c>requestAnimationFrame</c> scheduler shared by <c>WasmBrowserJsHost</c>
/// and deterministic unit tests. Coalesces multiple managed requests onto a single native browser rAF handle,
/// removes only the cancelled token on <see cref="Cancel"/>, and cancels the native browser rAF only when
/// zero active callbacks remain.
/// </summary>
public sealed class BrowserRafScheduler
{
    private readonly Func<int> _scheduleNative;
    private readonly Action<int> _cancelNative;
    private readonly Dictionary<int, Action<double>> _callbacks = new();
    private int _nextToken = 1;
    private int _nativeRafId;

    /// <summary>Creates a rAF scheduler wrapping native schedule/cancel hooks.</summary>
    public BrowserRafScheduler(Func<int> scheduleNative, Action<int> cancelNative)
    {
        ArgumentNullException.ThrowIfNull(scheduleNative);
        ArgumentNullException.ThrowIfNull(cancelNative);
        _scheduleNative = scheduleNative;
        _cancelNative = cancelNative;
    }

    /// <summary>Number of active uncancelled callbacks waiting for the next animation frame.</summary>
    public int PendingCount => _callbacks.Count;

    /// <summary>Current native browser rAF handle, or <c>0</c> when idle.</summary>
    public int ActiveNativeHandle => _nativeRafId;

    /// <summary>Registers <paramref name="callback"/> under a unique token and ensures one native rAF is scheduled.</summary>
    public int Schedule(Action<double> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var token = _nextToken++;
        _callbacks[token] = callback;
        if (_nativeRafId == 0)
        {
            _nativeRafId = _scheduleNative();
        }
        return token;
    }

    /// <summary>
    /// Cancels only the callback registered under <paramref name="token"/>.
    /// Cancels the underlying native browser rAF only when zero pending callbacks remain.
    /// </summary>
    public bool Cancel(int token)
    {
        if (!_callbacks.Remove(token))
        {
            return false;
        }

        if (_callbacks.Count == 0 && _nativeRafId != 0)
        {
            var handle = _nativeRafId;
            _nativeRafId = 0;
            _cancelNative(handle);
        }
        return true;
    }

    /// <summary>Dispatches all currently active callbacks for the arriving native animation frame.</summary>
    public int DispatchFrame(double timestampMs)
    {
        _nativeRafId = 0;
        if (_callbacks.Count == 0)
        {
            return 0;
        }

        var snapshot = _callbacks.Values.ToArray();
        _callbacks.Clear();
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i](timestampMs);
        }
        return snapshot.Length;
    }
}

#if BROWSER
/// <summary>
/// Live WebAssembly [JSImport] / [JSExport] bridge binding managed <see cref="BrowserPlatformHost"/>
/// directly to the <c>wowuiSkwasm</c> ES module (<c>wwwroot/wowui-skwasm.js</c>).
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class BrowserWasmJsNative
{
    internal const string ModuleName = "wowuiSkwasm";

    [JSImport("configureCanvas", ModuleName)]
    internal static partial void ConfigureCanvas(double logicalWidth, double logicalHeight, double devicePixelRatio);

    [JSImport("presentRgbaPixels", ModuleName)]
    internal static partial void PresentRgbaPixels(
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> rgbaBytes,
        int physicalWidth,
        int physicalHeight);

    [JSImport("presentWebGl2Frame", ModuleName)]
    internal static partial void PresentWebGl2Frame(int physicalWidth, int physicalHeight);

    [JSImport("scheduleAnimationFrame", ModuleName)]
    internal static partial int ScheduleAnimationFrame();

    [JSImport("cancelAnimationFrame", ModuleName)]
    internal static partial void CancelAnimationFrame(int requestId);

    [JSImport("setCursor", ModuleName)]
    internal static partial void SetCursor(string cssCursor);

    [JSImport("showImeInput", ModuleName)]
    internal static partial void ShowImeInput(double x, double y, double width, double height, string initialText);

    [JSImport("updateImeCaretRect", ModuleName)]
    internal static partial void UpdateImeCaretRect(double x, double y, double width, double height);

    [JSImport("hideImeInput", ModuleName)]
    internal static partial void HideImeInput();

    [JSImport("writeClipboardText", ModuleName)]
    internal static partial bool WriteClipboardText(string text);

    [JSImport("readClipboardTextSync", ModuleName)]
    internal static partial string? ReadClipboardTextSync();

    [JSImport("readClipboardTextAsync", ModuleName)]
    internal static partial Task<string?> ReadClipboardTextAsync();

    [JSImport("writeClipboardTextAsync", ModuleName)]
    internal static partial Task<bool> WriteClipboardTextAsync(string text);

    [JSImport("fetchFontBytesToSlot", ModuleName)]
    internal static partial Task<int> FetchFontBytesToSlotAsync(int requestId, string url);

    [JSImport("copyFetchedFontBytes", ModuleName)]
    internal static partial int CopyFetchedFontBytes(
        int requestId,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> destination);

    [JSImport("applyAriaPatchJson", ModuleName)]
    internal static partial void ApplyAriaPatchJson(string patchArrayJson);

    [JSImport("focusAriaNode", ModuleName)]
    internal static partial void FocusAriaNode(double nodeRawId);

    [JSImport("supportsWebGl2", ModuleName)]
    internal static partial bool SupportsWebGl2();

    [JSImport("getViewportWidth", ModuleName)]
    internal static partial double GetViewportWidth();

    [JSImport("getViewportHeight", ModuleName)]
    internal static partial double GetViewportHeight();

    [JSImport("getDevicePixelRatio", ModuleName)]
    internal static partial double GetDevicePixelRatio();

    [JSImport("setStatusText", ModuleName)]
    internal static partial void SetStatusText(string text);

    [JSImport("getNotificationPermission", ModuleName)]
    internal static partial string GetNotificationPermission();

    [JSImport("requestNotificationPermission", ModuleName)]
    internal static partial Task<string> RequestNotificationPermissionAsync();

    [JSImport("showNotification", ModuleName)]
    internal static partial bool ShowNotification(string id, string title, string body, string iconUrl, bool silent);

    [JSImport("dismissNotification", ModuleName)]
    internal static partial bool DismissNotification(string id);

    [JSImport("clearNotifications", ModuleName)]
    internal static partial void ClearNotifications();

    [JSImport("setAppBadgeCount", ModuleName)]
    internal static partial bool SetAppBadgeCount(int count);

    [JSImport("openFilePicker", ModuleName)]
    internal static partial Task<string?> OpenFilePickerAsync(string accept, bool allowMultiple, bool selectDirectory);

    [JSImport("saveFileDownload", ModuleName)]
    internal static partial bool SaveFileDownload(string suggestedFileName, string contentType, string base64Content);

    [JSImport("supportsWebGl2Readback", ModuleName)]
    internal static partial bool SupportsWebGl2Readback();

    [JSImport("supportsCanvasTypography", ModuleName)]
    internal static partial bool SupportsCanvasTypography();

    [JSImport("measureSystemText", ModuleName)]
    internal static partial double MeasureSystemText(string text, string fontFamily, double fontSizePx, int fontWeight, bool italic);

    [JSImport("rasterizeSystemGlyphToSlot", ModuleName)]
    internal static partial int RasterizeSystemGlyphToSlot(
        string clusterText,
        string fontFamily,
        double fontSizePhysPx,
        int fontWeight,
        bool italic,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> metricsDestination,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> pixelsDestination);

    [JSImport("initGpuSdfPipeline", ModuleName)]
    internal static partial bool InitGpuSdfPipeline(string vertexShaderGlslEs300, string fragmentShaderGlslEs300);

    [JSImport("resizeWebGl2Viewport", ModuleName)]
    internal static partial void ResizeWebGl2Viewport(int physicalWidth, int physicalHeight, double devicePixelRatio);

    [JSImport("uploadGpuAtlas", ModuleName)]
    internal static partial void UploadGpuAtlas(
        bool isColorRgba,
        int fullWidth,
        int fullHeight,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> pixelBytes,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        int version);

    [JSImport("uploadGpuTexture", ModuleName)]
    internal static partial int UploadGpuTexture(
        int existingHandle,
        int width,
        int height,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> premultipliedRgbaBytes);

    [JSImport("releaseGpuTexture", ModuleName)]
    internal static partial void ReleaseGpuTexture(int textureHandle);

    [JSImport("submitGpuSdfFrame", ModuleName)]
    internal static partial int SubmitGpuSdfFrame(
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> rootInstancesBytes,
        int rootInstanceCount,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> batchesBytes,
        int totalBatchCount,
        int rootBatchStart,
        int rootBatchCount,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> offscreenInstancesBytes,
        int offscreenInstanceCount,
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> offscreenPassesBytes,
        int offscreenPassCount,
        int clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame);

    [JSImport("copyCapturedGpuFrame", ModuleName)]
    internal static partial int CopyCapturedGpuFrame(
        [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> destination);

    [JSImport("trimGpuSdfResources", ModuleName)]
    internal static partial void TrimGpuSdfResources();

    internal static BrowserPlatformHost? ActiveHost { get; set; }

    /// <summary>JS-exported callback invoked by <c>window.requestAnimationFrame</c>.</summary>
    [JSExport]
    public static void OnAnimationFrame(double timestampMs)
        => ActiveHost?.DispatchAnimationFrameFromJs(timestampMs);

    /// <summary>JS-exported callback invoked on browser viewport or <c>devicePixelRatio</c> resize.</summary>
    [JSExport]
    public static void OnViewportResize(double logicalWidth, double logicalHeight, double devicePixelRatio)
        => ActiveHost?.OnViewportResized((float)logicalWidth, (float)logicalHeight, (float)devicePixelRatio);

    /// <summary>JS-exported callback invoked on normalized DOM pointer events.</summary>
    [JSExport]
    public static void OnPointerEvent(int kind, int pointerId, double logicalX, double logicalY, int clickCount, int modifiers)
        => ActiveHost?.Events.HandlePointerEvent((BrowserPointerEventKind)kind, pointerId, (float)logicalX, (float)logicalY, clickCount, (KeyModifiers)modifiers);

    /// <summary>JS-exported callback invoked on normalized DOM wheel events.</summary>
    [JSExport]
    public static void OnWheelEvent(double logicalX, double logicalY, double deltaX, double deltaY)
        => ActiveHost?.Events.HandleWheelEvent((float)logicalX, (float)logicalY, (float)deltaX, (float)deltaY);

    /// <summary>JS-exported callback invoked on normalized DOM keyboard events.</summary>
    [JSExport]
    public static void OnKeyEvent(bool isDown, string code, string key, int modifiers)
        => ActiveHost?.Events.HandleKeyEvent(isDown, code, key, (KeyModifiers)modifiers);

    /// <summary>JS-exported callback invoked on hidden &lt;input&gt; <c>compositionstart</c>.</summary>
    [JSExport]
    public static void OnImeCompositionStart()
        => ActiveHost?.ImeBridge.HandleCompositionStart();

    /// <summary>JS-exported callback invoked on hidden &lt;input&gt; <c>compositionupdate</c>.</summary>
    [JSExport]
    public static void OnImeCompositionUpdate(string text, int caretIndex)
        => ActiveHost?.ImeBridge.HandleCompositionUpdate(text, caretIndex);

    /// <summary>JS-exported callback invoked on hidden &lt;input&gt; <c>compositionend</c>.</summary>
    [JSExport]
    public static void OnImeCompositionEnd(string committedText)
        => ActiveHost?.ImeBridge.HandleCompositionEnd(committedText);

    /// <summary>JS-exported callback invoked on non-composing DOM <c>input</c> text insertion.</summary>
    [JSExport]
    public static void OnImeDirectInput(string text)
        => ActiveHost?.ImeBridge.HandleDirectInput(text);

    /// <summary>JS-exported callback invoked when assistive technology activates an ARIA mirror element.</summary>
    [JSExport]
    public static bool OnAriaInvoke(double nodeRawId)
    {
        if (!double.IsFinite(nodeRawId) || nodeRawId < 0d || nodeRawId > uint.MaxValue)
        {
            return false;
        }
        return ActiveHost?.AriaBridge.TryInvokeNode((uint)nodeRawId) ?? false;
    }

    /// <summary>JS-exported callback invoked when a user clicks a delivered browser Notification.</summary>
    [JSExport]
    public static void OnNotificationActivated(string notificationId, string actionId)
        => ActiveHost?.Notifications.HandleJsActivated(notificationId, string.IsNullOrEmpty(actionId) ? null : actionId);

    /// <summary>JS-exported callback invoked when a delivered browser Notification closes.</summary>
    [JSExport]
    public static void OnNotificationDismissed(string notificationId)
        => ActiveHost?.Notifications.HandleJsDismissed(notificationId);

    /// <summary>JS-exported callback invoked on DOM <c>dragenter</c>, <c>dragover</c>, <c>dragleave</c>, and <c>drop</c> events.</summary>
    [JSExport]
    public static int OnDragDropEvent(int phase, double logicalX, double logicalY, int modifiers, string filesJson, string text)
    {
        if (ActiveHost is null) return (int)DragDropEffect.None;
        var effect = ActiveHost.Events.HandleExternalDragDropJson(
            (ExternalDragPhase)phase,
            (float)logicalX,
            (float)logicalY,
            (KeyModifiers)modifiers,
            filesJson,
            text);
        return (int)effect;
    }
}

/// <summary>Live WebAssembly <see cref="IBrowserJsHost"/> forwarding calls to <c>wwwroot/wowui-skwasm.js</c>.</summary>
[SupportedOSPlatform("browser")]
public sealed class WasmBrowserJsHost : IBrowserJsHost
{
    private readonly BrowserRafScheduler _rafScheduler = new(
        BrowserWasmJsNative.ScheduleAnimationFrame,
        BrowserWasmJsNative.CancelAnimationFrame);
    private readonly byte[] _glyphMetricsScratch = new byte[24];
    private byte[] _presentScratch = [];
    private byte[] _atlasUploadScratch = [];
    private byte[] _textureUploadScratch = [];
    private byte[] _glyphPixelsScratch = [];
    private byte[] _rootInstancesScratch = [];
    private byte[] _batchesScratch = [];
    private byte[] _offscreenInstancesScratch = [];
    private byte[] _offscreenPassesScratch = [];
    private int _nextFontFetchId = 1;

    /// <inheritdoc />
    public bool SupportsWebGl2 => BrowserWasmJsNative.SupportsWebGl2();

    bool INativeWebGl2GpuBridge.IsLiveWebGl2Available => SupportsWebGl2;

    bool INativeWebGl2GpuBridge.SupportsCanvasTypography => BrowserWasmJsNative.SupportsCanvasTypography();

    bool INativeWebGl2GpuBridge.SupportsWebGl2Readback => BrowserWasmJsNative.SupportsWebGl2Readback();

    /// <summary>Reads the initial browser canvas logical width, logical height, and devicePixelRatio from JS.</summary>
    public static (float Width, float Height, float DevicePixelRatio) ReadInitialViewport()
    {
        var w = (float)BrowserWasmJsNative.GetViewportWidth();
        var h = (float)BrowserWasmJsNative.GetViewportHeight();
        var dpr = (float)BrowserWasmJsNative.GetDevicePixelRatio();
        return (w > 1f ? w : 1280f, h > 1f ? h : 720f, dpr >= 0.5f ? dpr : 1f);
    }

    /// <summary>Updates the host page status badge text (if mounted by the browser shell).</summary>
    public static void SetHostStatusText(string text)
        => BrowserWasmJsNative.SetStatusText(text ?? string.Empty);

    /// <inheritdoc />
    public void ConfigureCanvas(float logicalWidth, float logicalHeight, float devicePixelRatio)
        => BrowserWasmJsNative.ConfigureCanvas(logicalWidth, logicalHeight, devicePixelRatio);

    /// <inheritdoc />
    public void PresentRgbaPixels(ReadOnlySpan<byte> rgbaPixels, int physicalWidth, int physicalHeight)
    {
        if (rgbaPixels.IsEmpty) return;
        if (_presentScratch.Length < rgbaPixels.Length)
        {
            _presentScratch = new byte[rgbaPixels.Length];
        }
        rgbaPixels.CopyTo(_presentScratch);
        BrowserWasmJsNative.PresentRgbaPixels(new ArraySegment<byte>(_presentScratch, 0, rgbaPixels.Length), physicalWidth, physicalHeight);
    }

    /// <inheritdoc />
    public void PresentWebGl2Frame(int physicalWidth, int physicalHeight)
        => BrowserWasmJsNative.PresentWebGl2Frame(physicalWidth, physicalHeight);

    /// <inheritdoc />
    public int RequestAnimationFrame(Action<double> onFrame)
        => _rafScheduler.Schedule(onFrame);

    /// <inheritdoc />
    public void CancelAnimationFrame(int requestId)
        => _ = _rafScheduler.Cancel(requestId);

    internal void DispatchAnimationFrame(double timestampMs)
        => _ = _rafScheduler.DispatchFrame(timestampMs);

    /// <inheritdoc />
    public void SetCursor(CursorKind cursor) => BrowserWasmJsNative.SetCursor(ToCssCursor(cursor));

    /// <inheritdoc />
    public void ShowImeInput(LayoutRect caretRect, string initialText = "")
        => BrowserWasmJsNative.ShowImeInput(caretRect.X, caretRect.Y, caretRect.Width, caretRect.Height, initialText);

    /// <inheritdoc />
    public void UpdateImeCaretRect(LayoutRect caretRect)
        => BrowserWasmJsNative.UpdateImeCaretRect(caretRect.X, caretRect.Y, caretRect.Width, caretRect.Height);

    /// <inheritdoc />
    public void HideImeInput() => BrowserWasmJsNative.HideImeInput();

    /// <inheritdoc />
    public bool TryReadClipboardText(out string text)
    {
        var value = BrowserWasmJsNative.ReadClipboardTextSync();
        if (value is not null)
        {
            text = value;
            return true;
        }
        text = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public bool WriteClipboardText(string text) => BrowserWasmJsNative.WriteClipboardText(text);

    /// <inheritdoc />
    public bool ClearClipboard() => BrowserWasmJsNative.WriteClipboardText(string.Empty);

    /// <inheritdoc />
    public async ValueTask<string?> ReadClipboardTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await BrowserWasmJsNative.ReadClipboardTextAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> WriteClipboardTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        return await BrowserWasmJsNative.WriteClipboardTextAsync(text).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<byte[]?> FetchFontBytesAsync(string url, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var requestId = _nextFontFetchId++;
        var byteLength = await BrowserWasmJsNative.FetchFontBytesToSlotAsync(requestId, url).ConfigureAwait(false);
        if (byteLength <= 0)
        {
            return null;
        }

        var buffer = new byte[byteLength];
        var copied = BrowserWasmJsNative.CopyFetchedFontBytes(requestId, new ArraySegment<byte>(buffer, 0, byteLength));
        return copied == byteLength ? buffer : null;
    }

    /// <inheritdoc />
    public void ApplyAriaPatches(IReadOnlyList<BrowserAriaPatch> patches)
    {
        if (patches.Count == 0) return;
        var json = InMemoryBrowserJsHost.SerializeAriaPatchesJson(patches);
        BrowserWasmJsNative.ApplyAriaPatchJson(json);
    }

    /// <inheritdoc />
    public void FocusAriaNode(uint nodeRawId) => BrowserWasmJsNative.FocusAriaNode(nodeRawId);

    /// <inheritdoc />
    public NotificationPermissionStatus GetNotificationPermission()
        => ParseBrowserPermission(BrowserWasmJsNative.GetNotificationPermission());

    /// <inheritdoc />
    public async ValueTask<NotificationPermissionStatus> RequestNotificationPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var raw = await BrowserWasmJsNative.RequestNotificationPermissionAsync().ConfigureAwait(false);
        return ParseBrowserPermission(raw);
    }

    /// <inheritdoc />
    public bool ShowNotification(string id, string title, string body, string? iconUrl, bool silent)
        => BrowserWasmJsNative.ShowNotification(id, title, body, iconUrl ?? string.Empty, silent);

    /// <inheritdoc />
    public bool DismissNotification(string id)
        => BrowserWasmJsNative.DismissNotification(id);

    /// <inheritdoc />
    public void ClearNotifications()
        => BrowserWasmJsNative.ClearNotifications();

    /// <inheritdoc />
    public bool SetAppBadgeCount(int count)
        => BrowserWasmJsNative.SetAppBadgeCount(Math.Max(0, count));

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<SelectedFileInfo>> OpenFilePickerAsync(
        string accept,
        bool allowMultiple,
        bool selectDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = await BrowserWasmJsNative.OpenFilePickerAsync(accept ?? string.Empty, allowMultiple, selectDirectory)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<SelectedFileInfo>();
        }

        var payloads = JsonSerializer.Deserialize(json, BrowserInteropJsonContext.Default.BrowserSelectedFilePayloadArray);
        if (payloads is not { Length: > 0 })
        {
            return Array.Empty<SelectedFileInfo>();
        }

        var results = new SelectedFileInfo[payloads.Length];
        for (var i = 0; i < payloads.Length; i++)
        {
            var item = payloads[i];
            var path = string.IsNullOrWhiteSpace(item.Path) ? item.Name : item.Path;
            results[i] = new SelectedFileInfo(path, item.Name, item.SizeBytes);
        }
        return results;
    }

    /// <inheritdoc />
    public bool SaveFileDownload(string suggestedFileName, string? contentType = null, byte[]? contentBytes = null)
    {
        if (string.IsNullOrWhiteSpace(suggestedFileName)) return false;
        var base64 = contentBytes is { Length: > 0 } ? Convert.ToBase64String(contentBytes) : string.Empty;
        return BrowserWasmJsNative.SaveFileDownload(suggestedFileName, contentType ?? "application/octet-stream", base64);
    }

    bool INativeWebGl2GpuBridge.InitializeWebGl2Pipeline(string vertexShaderGlslEs300, string fragmentShaderGlslEs300)
        => BrowserWasmJsNative.InitGpuSdfPipeline(vertexShaderGlslEs300, fragmentShaderGlslEs300);

    void INativeWebGl2GpuBridge.ResizeWebGl2Viewport(int physicalWidth, int physicalHeight, float devicePixelRatio)
        => BrowserWasmJsNative.ResizeWebGl2Viewport(physicalWidth, physicalHeight, devicePixelRatio);

    void INativeWebGl2GpuBridge.UploadWebGl2Atlas(
        bool isColorRgba,
        int fullWidth,
        int fullHeight,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        uint version)
    {
        if (fullWidth <= 0 || fullHeight <= 0 || fullPixels.IsEmpty) return;

        var bpp = isColorRgba ? 4 : 1;
        var fullByteLen = fullWidth * fullHeight * bpp;
        if (fullPixels.Length < fullByteLen) return;

        var isFullUpload = dirtyX == 0 && dirtyY == 0 && dirtyW == fullWidth && dirtyH == fullHeight;
        if (isFullUpload)
        {
            var seg = CopySpanToScratch(ref _atlasUploadScratch, fullPixels[..fullByteLen]);
            BrowserWasmJsNative.UploadGpuAtlas(isColorRgba, fullWidth, fullHeight, seg, 0, 0, fullWidth, fullHeight, unchecked((int)version));
            return;
        }

        if (dirtyW <= 0 || dirtyH <= 0) return;
        var x0 = Math.Clamp(dirtyX, 0, fullWidth);
        var y0 = Math.Clamp(dirtyY, 0, fullHeight);
        var w = Math.Clamp(dirtyW, 0, fullWidth - x0);
        var h = Math.Clamp(dirtyH, 0, fullHeight - y0);
        if (w <= 0 || h <= 0) return;

        var subRowBytes = w * bpp;
        var subTotalBytes = subRowBytes * h;
        if (_atlasUploadScratch.Length < subTotalBytes)
        {
            _atlasUploadScratch = new byte[subTotalBytes];
        }

        var fullStride = fullWidth * bpp;
        for (var row = 0; row < h; row++)
        {
            fullPixels.Slice((y0 + row) * fullStride + x0 * bpp, subRowBytes)
                .CopyTo(_atlasUploadScratch.AsSpan(row * subRowBytes, subRowBytes));
        }

        BrowserWasmJsNative.UploadGpuAtlas(
            isColorRgba,
            fullWidth,
            fullHeight,
            new ArraySegment<byte>(_atlasUploadScratch, 0, subTotalBytes),
            x0,
            y0,
            w,
            h,
            unchecked((int)version));
    }

    ulong INativeWebGl2GpuBridge.UploadWebGl2Texture(
        ulong existingHandle,
        int width,
        int height,
        ReadOnlySpan<byte> premultipliedRgba8888)
    {
        if (width <= 0 || height <= 0) return 0UL;
        var byteLen = width * height * 4;
        if (premultipliedRgba8888.Length < byteLen) return 0UL;

        var seg = CopySpanToScratch(ref _textureUploadScratch, premultipliedRgba8888[..byteLen]);
        var created = BrowserWasmJsNative.UploadGpuTexture((int)existingHandle, width, height, seg);
        return created > 0 ? (ulong)created : 0UL;
    }

    void INativeWebGl2GpuBridge.ReleaseWebGl2Texture(ulong textureHandle)
    {
        if (textureHandle > 0UL && textureHandle <= int.MaxValue)
        {
            BrowserWasmJsNative.ReleaseGpuTexture((int)textureHandle);
        }
    }

    bool INativeWebGl2GpuBridge.SubmitWebGl2FrameBatches(
        ReadOnlySpan<byte> rootInstancesBytes,
        int rootInstanceCount,
        ReadOnlySpan<byte> batchesBytes,
        int totalBatchCount,
        int rootBatchStart,
        int rootBatchCount,
        ReadOnlySpan<byte> offscreenInstancesBytes,
        int offscreenInstanceCount,
        ReadOnlySpan<byte> offscreenPassesBytes,
        int offscreenPassCount,
        uint clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame,
        out byte[]? capturedRgbaPixels)
    {
        capturedRgbaPixels = null;
        var rootSeg = CopySpanToScratch(ref _rootInstancesScratch, rootInstancesBytes);
        var batchesSeg = CopySpanToScratch(ref _batchesScratch, batchesBytes);
        var offInstSeg = CopySpanToScratch(ref _offscreenInstancesScratch, offscreenInstancesBytes);
        var offPassesSeg = CopySpanToScratch(ref _offscreenPassesScratch, offscreenPassesBytes);

        var status = BrowserWasmJsNative.SubmitGpuSdfFrame(
            rootSeg,
            rootInstanceCount,
            batchesSeg,
            totalBatchCount,
            rootBatchStart,
            rootBatchCount,
            offInstSeg,
            offscreenInstanceCount,
            offPassesSeg,
            offscreenPassCount,
            unchecked((int)clearColorRgba),
            viewportPhysicalWidth,
            viewportPhysicalHeight,
            captureFrame);

        if (status <= 0)
        {
            return false;
        }

        var expectedBytes = viewportPhysicalWidth * viewportPhysicalHeight * 4;
        if (captureFrame && status >= expectedBytes && expectedBytes > 0)
        {
            var captured = new byte[status];
            var copied = BrowserWasmJsNative.CopyCapturedGpuFrame(new ArraySegment<byte>(captured, 0, status));
            if (copied == status)
            {
                capturedRgbaPixels = captured;
            }
        }

        return true;
    }

    void INativeWebGl2GpuBridge.TrimWebGl2Resources()
    {
        _atlasUploadScratch = [];
        _textureUploadScratch = [];
        _glyphPixelsScratch = [];
        _rootInstancesScratch = [];
        _batchesScratch = [];
        _offscreenInstancesScratch = [];
        _offscreenPassesScratch = [];
        BrowserWasmJsNative.TrimGpuSdfResources();
    }

    float INativeWebGl2GpuBridge.MeasureSystemTextAdvance(
        string text,
        string fontFamily,
        float fontSizePx,
        int fontWeight,
        bool italic)
        => (float)BrowserWasmJsNative.MeasureSystemText(text ?? string.Empty, fontFamily ?? string.Empty, fontSizePx, fontWeight, italic);

    bool INativeWebGl2GpuBridge.TryRasterizeSystemGlyph(
        string clusterText,
        string fontFamily,
        float fontSizePhysPx,
        int fontWeight,
        bool italic,
        Span<byte> destinationBuffer,
        out WebGl2SystemGlyphMetrics metrics)
    {
        metrics = default;
        if (string.IsNullOrEmpty(clusterText) || destinationBuffer.IsEmpty)
        {
            return false;
        }

        if (_glyphPixelsScratch.Length < destinationBuffer.Length)
        {
            _glyphPixelsScratch = new byte[destinationBuffer.Length];
        }

        var written = BrowserWasmJsNative.RasterizeSystemGlyphToSlot(
            clusterText,
            fontFamily ?? string.Empty,
            fontSizePhysPx,
            fontWeight,
            italic,
            new ArraySegment<byte>(_glyphMetricsScratch, 0, 24),
            new ArraySegment<byte>(_glyphPixelsScratch, 0, destinationBuffer.Length));

        if (written < 0 || written > destinationBuffer.Length)
        {
            return false;
        }

        var hdr = _glyphMetricsScratch.AsSpan(0, 24);
        var pixelW = BinaryPrimitives.ReadInt32LittleEndian(hdr[..4]);
        var pixelH = BinaryPrimitives.ReadInt32LittleEndian(hdr.Slice(4, 4));
        var bearingX = BinaryPrimitives.ReadSingleLittleEndian(hdr.Slice(8, 4));
        var bearingY = BinaryPrimitives.ReadSingleLittleEndian(hdr.Slice(12, 4));
        var advanceX = BinaryPrimitives.ReadSingleLittleEndian(hdr.Slice(16, 4));
        var isColor = BinaryPrimitives.ReadInt32LittleEndian(hdr.Slice(20, 4)) != 0;

        if (written > 0)
        {
            _glyphPixelsScratch.AsSpan(0, written).CopyTo(destinationBuffer);
        }

        metrics = new WebGl2SystemGlyphMetrics(pixelW, pixelH, bearingX, bearingY, advanceX, isColor);
        return true;
    }

    private static ArraySegment<byte> CopySpanToScratch(ref byte[] scratch, ReadOnlySpan<byte> source)
    {
        if (source.IsEmpty)
        {
            return new ArraySegment<byte>(Array.Empty<byte>(), 0, 0);
        }

        if (scratch.Length < source.Length)
        {
            scratch = new byte[source.Length];
        }
        source.CopyTo(scratch);
        return new ArraySegment<byte>(scratch, 0, source.Length);
    }

    private static NotificationPermissionStatus ParseBrowserPermission(string? permission) => permission switch
    {
        "granted" => NotificationPermissionStatus.Granted,
        "denied" => NotificationPermissionStatus.Denied,
        "default" => NotificationPermissionStatus.NotDetermined,
        _ => NotificationPermissionStatus.Unsupported
    };

    private static string ToCssCursor(CursorKind cursor) => cursor switch
    {
        CursorKind.Hand => "pointer",
        CursorKind.Text => "text",
        CursorKind.Crosshair => "crosshair",
        CursorKind.Wait => "wait",
        CursorKind.NotAllowed => "not-allowed",
        CursorKind.ResizeNS => "ns-resize",
        CursorKind.ResizeEW => "ew-resize",
        CursorKind.ResizeNESW => "nesw-resize",
        CursorKind.ResizeNWSE => "nwse-resize",
        CursorKind.Move => "move",
        _ => "default"
    };
}
#endif
