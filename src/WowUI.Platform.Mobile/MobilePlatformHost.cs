using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;

namespace WowUI.Platform.Mobile;

/// <summary>
/// Mobile platform host scaffold for Android (SurfaceView/ANativeWindow + Choreographer + Vulkan/GLES)
/// and iOS (UIView/CAMetalLayer + CADisplayLink + Metal static libimpeller.a).
/// </summary>
public sealed class MobilePlatformHost(
    TargetPlatformKind platform = TargetPlatformKind.Android,
    SafeAreaInsets? safeArea = null) : IPlatformHost
{
    public TargetPlatformKind Platform { get; } = platform;
    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.DualThreadPipelined;

    public WindowMetrics CurrentMetrics { get; private set; } = new(
        390f, 844f, 3f,
        safeArea ?? new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f));

    public event Action? SurfaceDestroyed;
    public event Action? SurfaceRecreated;

    public IRenderBackend CreateRenderBackend()
    {
        var api = Platform == TargetPlatformKind.IOS ? ImpellerGraphicsApi.Metal : ImpellerGraphicsApi.Vulkan;
        return new ImpellerRenderBackend(api, PreferredExecutionMode);
    }

    public void NotifyAndroidSurfaceLost() => SurfaceDestroyed?.Invoke();
    public void NotifyAndroidSurfaceCreated() => SurfaceRecreated?.Invoke();

    public void RequestAnimationFrame(Action onFrame) => onFrame();
    public void Dispose() { }
}
