using WowUI.Platform.Browser;
using WowUI.Rendering.Abstractions;

namespace WowUI.Browser;

/// <summary>
/// Configuration options for <see cref="WowUIBrowserApplication"/> and its <see cref="WowUIBrowserSession"/>.
/// </summary>
public sealed class WowUIBrowserOptions
{
    /// <summary>Initial logical canvas width (overridden by live browser viewport when running in WebAssembly unless <see cref="UseLiveBrowserViewport"/> is false).</summary>
    public float Width { get; set; } = 1280f;

    /// <summary>Initial logical canvas height.</summary>
    public float Height { get; set; } = 720f;

    /// <summary>Initial <c>devicePixelRatio</c>.</summary>
    public float DevicePixelRatio { get; set; } = 1f;

    /// <summary>When <see langword="true"/> (default) and running inside a live browser WASM runtime, reads initial dimensions from <c>window</c>/<c>canvas</c>.</summary>
    public bool UseLiveBrowserViewport { get; set; } = true;

    /// <summary>Accessible document/root title synced into the browser ARIA mirror tree.</summary>
    public string AccessibilityTitle { get; set; } = "WowUI Browser Application";

    /// <summary>Stretches the mounted root component to the canvas viewport dimensions. Default <see langword="true"/>.</summary>
    public bool StretchRootToViewport { get; set; } = true;

    /// <summary>Attaches <see cref="BrowserPlatformHost.Events"/> scene routing automatically. Default <see langword="true"/>.</summary>
    public bool EnableEventRouting { get; set; } = true;

    /// <summary>Syncs incremental ARIA accessibility mirror patches after rendered frames. Default <see langword="true"/>.</summary>
    public bool EnableAriaSync { get; set; } = true;

    /// <summary>Optional custom or mock <see cref="IBrowserJsHost"/> (defaults to <c>WasmBrowserJsHost</c> in browser or <c>InMemoryBrowserJsHost</c> on desktop).</summary>
    public IBrowserJsHost? JsHost { get; set; }

    /// <summary>Optional font registry options passed to <see cref="WowUI.Rendering.Web.SkiaWasmRenderBackend"/>.</summary>
    public FontRegistryOptions? Fonts { get; set; }
}
