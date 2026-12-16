using System.Text.Json;
using System.Text.Json.Serialization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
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

/// <summary>AOT-safe source-generated JSON serialization context for browser JS interop payloads.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BrowserAriaPatch))]
[JsonSerializable(typeof(BrowserAriaPatch[]))]
[JsonSerializable(typeof(IReadOnlyList<BrowserAriaPatch>))]
internal sealed partial class BrowserInteropJsonContext : JsonSerializerContext;

/// <summary>
/// Mockable contract abstracting the browser DOM / JavaScript runtime (<c>wwwroot/wowui-skwasm.js</c>)
/// so all browser platform flows (canvas presentation, rAF scheduling, hidden &lt;input&gt; IME, clipboard,
/// web font fetching, and ARIA mirror diffing) are 100% deterministically testable on desktop hosts.
/// </summary>
public interface IBrowserJsHost
{
    /// <summary>True when running against a live browser WebGL2 surface.</summary>
    bool SupportsWebGl2 { get; }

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

    /// <summary>Fetches raw font bytes (TTF/OTF/WOFF) asynchronously from a URL via browser <c>fetch()</c>.</summary>
    ValueTask<byte[]?> FetchFontBytesAsync(string url, CancellationToken cancellationToken = default);

    /// <summary>Applies incremental ARIA mirror DOM patches (Add/Update/Remove) to the accessibility container.</summary>
    void ApplyAriaPatches(IReadOnlyList<BrowserAriaPatch> patches);

    /// <summary>Moves DOM accessibility focus to the mirrored ARIA element corresponding to <paramref name="nodeRawId"/>.</summary>
    void FocusAriaNode(uint nodeRawId);
}

/// <summary>
/// Deterministic in-memory <see cref="IBrowserJsHost"/> recording all browser runtime calls for unit tests
/// and headless simulation without a live browser or JavaScript engine.
/// </summary>
public sealed class InMemoryBrowserJsHost : IBrowserJsHost
{
    private readonly Dictionary<int, Action<double>> _pendingRafCallbacks = new();
    private readonly Dictionary<string, byte[]> _mockFontResponses = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BrowserAriaPatch[]> _appliedAriaBatches = new();
    private readonly List<LayoutRect> _imeCaretHistory = new();
    private int _nextRafId = 1;
    private string? _clipboardText;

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

    /// <summary>Serializes <paramref name="patches"/> with the Native AOT-safe source-generated JSON context.</summary>
    public static string SerializeAriaPatchesJson(IReadOnlyList<BrowserAriaPatch> patches)
        => JsonSerializer.Serialize(patches, BrowserInteropJsonContext.Default.IReadOnlyListBrowserAriaPatch);
}

#if BROWSER
/// <summary>
/// Live WebAssembly [JSImport] / [JSExport] bridge binding managed <see cref="BrowserPlatformHost"/>
/// directly to the <c>wowuiSkwasm</c> ES module (<c>wwwroot/wowui-skwasm.js</c>).
/// </summary>
[SupportedOSPlatform("browser")]
internal static partial class BrowserWasmJsNative
{
    public const string ModuleName = "wowuiSkwasm";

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

    [JSImport("fetchFontBytes", ModuleName)]
    internal static partial Task<byte[]?> FetchFontBytesAsync(string url);

    [JSImport("applyAriaPatchJson", ModuleName)]
    internal static partial void ApplyAriaPatchJson(string patchArrayJson);

    [JSImport("focusAriaNode", ModuleName)]
    internal static partial void FocusAriaNode(int nodeRawId);

    [JSImport("supportsWebGl2", ModuleName)]
    internal static partial bool SupportsWebGl2();

    internal static BrowserPlatformHost? ActiveHost { get; set; }

    [JSExport]
    internal static void OnAnimationFrame(double timestampMs)
        => ActiveHost?.DispatchAnimationFrameFromJs(timestampMs);

    [JSExport]
    internal static void OnViewportResize(double logicalWidth, double logicalHeight, double devicePixelRatio)
        => ActiveHost?.OnViewportResized((float)logicalWidth, (float)logicalHeight, (float)devicePixelRatio);

    [JSExport]
    internal static void OnPointerEvent(int kind, int pointerId, double logicalX, double logicalY, int clickCount, int modifiers)
        => ActiveHost?.Events.HandlePointerEvent((BrowserPointerEventKind)kind, pointerId, (float)logicalX, (float)logicalY, clickCount, (KeyModifiers)modifiers);

    [JSExport]
    internal static void OnWheelEvent(double logicalX, double logicalY, double deltaX, double deltaY)
        => ActiveHost?.Events.HandleWheelEvent((float)logicalX, (float)logicalY, (float)deltaX, (float)deltaY);

    [JSExport]
    internal static void OnKeyEvent(bool isDown, string code, string key, int modifiers)
        => ActiveHost?.Events.HandleKeyEvent(isDown, code, key, (KeyModifiers)modifiers);

    [JSExport]
    internal static void OnImeCompositionStart()
        => ActiveHost?.ImeBridge.HandleCompositionStart();

    [JSExport]
    internal static void OnImeCompositionUpdate(string text, int caretIndex)
        => ActiveHost?.ImeBridge.HandleCompositionUpdate(text, caretIndex);

    [JSExport]
    internal static void OnImeCompositionEnd(string committedText)
        => ActiveHost?.ImeBridge.HandleCompositionEnd(committedText);

    [JSExport]
    internal static void OnImeDirectInput(string text)
        => ActiveHost?.ImeBridge.HandleDirectInput(text);

    [JSExport]
    internal static bool OnAriaInvoke(int nodeRawId)
        => ActiveHost?.AriaBridge.TryInvokeNode(unchecked((uint)nodeRawId)) ?? false;
}

/// <summary>Live WebAssembly <see cref="IBrowserJsHost"/> forwarding calls to <c>wwwroot/wowui-skwasm.js</c>.</summary>
[SupportedOSPlatform("browser")]
public sealed class WasmBrowserJsHost : IBrowserJsHost
{
    private readonly Queue<Action<double>> _rafQueue = new();
    private byte[] _presentScratch = [];

    /// <inheritdoc />
    public bool SupportsWebGl2 => BrowserWasmJsNative.SupportsWebGl2();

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
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        _rafQueue.Enqueue(onFrame);
        return BrowserWasmJsNative.ScheduleAnimationFrame();
    }

    /// <inheritdoc />
    public void CancelAnimationFrame(int requestId) => BrowserWasmJsNative.CancelAnimationFrame(requestId);

    internal void DispatchAnimationFrame(double timestampMs)
    {
        var count = _rafQueue.Count;
        for (var i = 0; i < count; i++)
        {
            var cb = _rafQueue.Dequeue();
            cb(timestampMs);
        }
    }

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
    public async ValueTask<byte[]?> FetchFontBytesAsync(string url, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await BrowserWasmJsNative.FetchFontBytesAsync(url).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ApplyAriaPatches(IReadOnlyList<BrowserAriaPatch> patches)
    {
        if (patches.Count == 0) return;
        var json = InMemoryBrowserJsHost.SerializeAriaPatchesJson(patches);
        BrowserWasmJsNative.ApplyAriaPatchJson(json);
    }

    /// <inheritdoc />
    public void FocusAriaNode(uint nodeRawId) => BrowserWasmJsNative.FocusAriaNode(unchecked((int)nodeRawId));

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
