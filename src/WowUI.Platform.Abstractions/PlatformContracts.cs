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
