using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.HotReload;

/// <summary>Classifies which Hot Reload execution path applied an update.</summary>
public enum HotReloadKind : byte
{
    /// <summary>Full component tree remount triggered by .NET MetadataUpdateHandler or manual reload.</summary>
    FullRemount = 1,

    /// <summary>Sub-100ms stylesheet-only hot swap without destroying nodes or losing local component state.</summary>
    StyleFastPath = 2,

    /// <summary>Sub-100ms in-place template static text/class hot patch without destroying nodes or losing component state.</summary>
    TemplateFastPath = 3
}

/// <summary>Immutable telemetry record emitted after each Hot Reload attempt.</summary>
public readonly record struct HotReloadResult(
    string MountKey,
    HotReloadKind Kind,
    int Generation,
    double ElapsedMs,
    bool Succeeded,
    string? ErrorMessage,
    IReadOnlyList<Type>? UpdatedTypes);

/// <summary>
/// Strongly typed, zero-reflection configuration for mounting a component under <see cref="HotReloadHost"/>.
/// </summary>
/// <typeparam name="TComponent">Concrete component type constructed via <see cref="Factory"/>.</typeparam>
public sealed class HotReloadMountOptions<TComponent> where TComponent : WowComponent
{
    /// <summary>Stable key identifying this mounted component root.</summary>
    public required string Key { get; init; }

    /// <summary>Node arena hosting the mounted component tree.</summary>
    public required NodeArena Arena { get; init; }

    /// <summary>Parent node under which the component's root node is attached.</summary>
    public required NodeId ParentNode { get; init; }

    /// <summary>UI frame reactive scheduler used to marshal reloads onto the UI thread.</summary>
    public required ReactiveScheduler Scheduler { get; init; }

    /// <summary>Zero-reflection factory creating a fresh component instance on initial mount and each remount.</summary>
    public required Func<TComponent> Factory { get; init; }

    /// <summary>Optional initial style sheet cache (a fresh cache is created automatically when omitted or invalidated).</summary>
    public StyleSheetCache? InitialStyleCache { get; init; }

    /// <summary>
    /// Callback invoked immediately after mount (initial and every remount) to wire host callbacks
    /// and apply the active Ant Design theme using the provided <see cref="StyleSheetCache"/>.
    /// </summary>
    public Action<TComponent, NodeArena, StyleSheetCache>? ConfigureAndApplyTheme { get; init; }

    /// <summary>
    /// Optional external state capture delegate invoked before unmount in addition to <see cref="IHotReloadState"/>.
    /// </summary>
    public Action<TComponent, HotReloadStateBag>? CaptureState { get; init; }

    /// <summary>
    /// Optional external state restore delegate invoked before mount in addition to <see cref="IHotReloadState"/>.
    /// </summary>
    public Action<TComponent, HotReloadStateBag>? RestoreState { get; init; }

    /// <summary>
    /// Optional hook invoked right before the previous subtree is destroyed so hosts can clear transient node handles
    /// such as hovered or pressed nodes.
    /// </summary>
    public Action? BeforeUnmount { get; init; }

    /// <summary>Optional error callback invoked when a remount fails while keeping the existing subtree alive.</summary>
    public Action<Exception>? OnError { get; init; }

    /// <summary>
    /// Optional thread-safe wake callback (e.g. <c>window.PostWakeUp</c>) invoked after scheduling a UI-thread remount
    /// so an idle on-demand event loop wakes immediately.
    /// </summary>
    public Action? WakeUiLoop { get; init; }

    /// <summary>Optional explicit session (defaults to <see cref="HotReloadSession.Default"/>).</summary>
    public HotReloadSession? Session { get; init; }

    /// <summary>Optional time provider used for duplicate-remount suppression windows (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider? TimeProvider { get; init; }
}
