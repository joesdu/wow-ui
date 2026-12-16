using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;

namespace WowUI.Platform.Browser;

/// <summary>
/// WebAssembly platform host scaffold using single-threaded requestAnimationFrame,
/// [JSImport] Canvas WebGPU/WebGL2 batching, hidden &lt;input&gt; IME bridge, and ARIA semantics projection.
/// </summary>
public sealed class BrowserPlatformHost(float width = 1280f, float height = 720f, float devicePixelRatio = 1f) : IPlatformHost
{
    public TargetPlatformKind Platform => TargetPlatformKind.WebAssembly;
    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.SingleThreaded;

    public WindowMetrics CurrentMetrics { get; private set; } =
        new(width, height, devicePixelRatio, new SafeAreaInsets(0, 0, 0, 0));

    public IRenderBackend CreateRenderBackend() => new WebGpuRenderBackend();
    public void RequestAnimationFrame(Action onFrame) => onFrame();
    public void Dispose() { }
}
