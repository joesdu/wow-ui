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

public interface IImeBridge
{
    void BeginTextInput(LayoutRect caretRect);
    void EndTextInput();
    void UpdateCaretRect(LayoutRect caretRect);
}

public interface IPlatformHost : IDisposable
{
    TargetPlatformKind Platform { get; }
    RenderExecutionMode PreferredExecutionMode { get; }
    WindowMetrics CurrentMetrics { get; }
    IRenderBackend CreateRenderBackend();
    void RequestAnimationFrame(Action onFrame);
}
