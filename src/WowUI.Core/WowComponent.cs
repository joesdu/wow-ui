using System.Runtime.ExceptionServices;

namespace WowUI.Core;

/// <summary>
/// Lightweight component-scoped subscription bag automatically disposed on component unmount.
/// </summary>
public struct DisposableBag : IDisposable
{
    private List<IDisposable>? _items;

    public int Count => _items?.Count ?? 0;

    public void Add(IDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        _items ??= [with(4)];
        _items.Add(disposable);
    }

    public void Dispose()
    {
        if (_items is null || _items.Count == 0)
        {
            return;
        }

        List<Exception>? exceptions = null;
        while (_items.Count > 0)
        {
            var lastIndex = _items.Count - 1;
            var item = _items[lastIndex];
            _items.RemoveAt(lastIndex);
            try
            {
                item.Dispose();
            }
            catch (Exception ex)
            {
                exceptions ??= [with(1)];
                exceptions.Add(ex);
            }
        }

        ThrowCollectedExceptions(exceptions);
    }

    internal static void ThrowCollectedExceptions(List<Exception>? exceptions)
    {
        if (exceptions is null || exceptions.Count == 0)
        {
            return;
        }

        if (exceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
        }

        throw new AggregateException(exceptions);
    }
}

public readonly record struct ActionDisposable(Action OnDispose) : IDisposable
{
    public void Dispose() => OnDispose();
}

/// <summary>
/// Zero-reflection slot content delegate used for React-style component children, named <c>&lt;slot&gt;</c>
/// projection, and conditional template branches.
/// </summary>
public delegate void WowSlot(
    ref ComponentMountContext ctx,
    NodeId parent,
    NodeId insertBefore,
    ref DisposableBag disposables);

/// <summary>
/// Base class for both .wowui compiled components and pure C# declarative components.
/// </summary>
public abstract class WowComponent : IDisposable
{
    private DisposableBag _disposables;
    private List<WowComponent>? _mountedChildren;
    private Dictionary<string, WowSlot>? _namedSlots;
    private CancellationTokenSource? _unmountCts;

    /// <summary>Root node owned by this component in the active <see cref="NodeArena"/>, or <see cref="NodeId.None"/> when unmounted.</summary>
    public NodeId RootNode { get; private set; } = NodeId.None;

    /// <summary>Active <see cref="NodeArena"/> in which this component is currently mounted, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? HostNodeArena { get; private set; }

    /// <summary>
    /// Registers <paramref name="disposable"/> with this component's lifetime bag so it is automatically
    /// disposed in LIFO order when the component unmounts or disposes.
    /// </summary>
    public void AddDisposable(IDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        _disposables.Add(disposable);
    }

    /// <summary>
    /// Component-scoped <see cref="CancellationToken"/> automatically canceled when this component unmounts or disposes.
    /// Lazily allocated on first access so purely synchronous components incur zero overhead.
    /// </summary>
    protected CancellationToken UnmountToken
    {
        get
        {
            _unmountCts ??= new CancellationTokenSource();
            return _unmountCts.Token;
        }
    }

    /// <summary>Default (unnamed) slot content supplied by a parent component (equivalent to React <c>children</c> / <c>&lt;slot /&gt;</c>).</summary>
    public WowSlot? DefaultSlot { get; set; }

    /// <summary>Direct child components currently owned by this component via <see cref="MountChild{T}"/>.</summary>
    public IReadOnlyList<WowComponent> MountedChildren => _mountedChildren is not null ? _mountedChildren : Array.Empty<WowComponent>();

    /// <summary>Mounts this component as the last child of <paramref name="parent"/> (or detached when <paramref name="parent"/> is <see cref="NodeId.None"/>).</summary>
    public NodeId Mount(NodeArena arena, NodeId parent)
        => Mount(arena, parent, NodeId.None);

    /// <summary>
    /// Mounts this component under <paramref name="parent"/> immediately before <paramref name="insertBefore"/>
    /// (or at the end when <paramref name="insertBefore"/> is <see cref="NodeId.None"/>).
    /// </summary>
    public NodeId Mount(NodeArena arena, NodeId parent, NodeId insertBefore)
    {
        ArgumentNullException.ThrowIfNull(arena);
        HostNodeArena = arena;
        var ctx = new ComponentMountContext(arena);
        RootNode = Build(ref ctx, ref _disposables);
        if (!parent.IsNone && !RootNode.IsNone)
        {
            arena.InsertBefore(parent, RootNode, insertBefore);
        }
        arena.NotifyComponentMounted(this);
        OnMounted();
        InvokeOnMountedAsync();
        return RootNode;
    }

    /// <summary>
    /// Mounts this component while recording all nodes allocated through <see cref="ComponentMountContext"/> into
    /// <paramref name="createdNodes"/> so callers (such as Debug Hot Reload) can roll back partial allocations if
    /// <see cref="Build"/> throws before returning a root node.
    /// </summary>
    public NodeId MountTracked(NodeArena arena, NodeId parent, List<NodeId> createdNodes)
        => MountTracked(arena, parent, createdNodes, NodeId.None);

    /// <summary>
    /// Mounts this component before <paramref name="insertBefore"/> while recording all nodes allocated through
    /// <see cref="ComponentMountContext"/> into <paramref name="createdNodes"/>.
    /// </summary>
    public NodeId MountTracked(NodeArena arena, NodeId parent, List<NodeId> createdNodes, NodeId insertBefore)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(createdNodes);

        HostNodeArena = arena;
        var ctx = new ComponentMountContext(arena, createdNodes);
        RootNode = Build(ref ctx, ref _disposables);
        if (!parent.IsNone && !RootNode.IsNone)
        {
            arena.InsertBefore(parent, RootNode, insertBefore);
        }
        arena.NotifyComponentMounted(this);
        OnMounted();
        InvokeOnMountedAsync();
        return RootNode;
    }

    /// <summary>
    /// Mounts <paramref name="child"/> under <paramref name="parent"/> immediately before <paramref name="insertBefore"/>
    /// and transfers ownership to this parent component so <see cref="Unmount"/> cascades deterministically in LIFO order.
    /// Rolls back all created nodes and subscriptions if <see cref="Build"/> throws.
    /// </summary>
    public T MountChild<T>(T child, NodeArena arena, NodeId parent, NodeId insertBefore = default)
        where T : WowComponent
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(arena);

        MountChildTrackedCore(child, arena, parent, insertBefore, outerTrackedNodes: null);
        _mountedChildren ??= [with(4)];
        _mountedChildren.Add(child);
        return child;
    }

    /// <summary>
    /// Unmounts and disposes a direct child component owned by this parent, removing it from ownership.
    /// Returns <see langword="false"/> without mutating <paramref name="child"/> when it is not owned by this parent.
    /// </summary>
    public bool UnmountChild(WowComponent child, NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(arena);

        if (_mountedChildren is null)
        {
            return false;
        }

        var ownedIndex = -1;
        for (var i = _mountedChildren.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_mountedChildren[i], child))
            {
                ownedIndex = i;
                break;
            }
        }

        if (ownedIndex < 0)
        {
            return false;
        }

        _mountedChildren.RemoveAt(ownedIndex);
        try
        {
            child.Unmount(arena);
        }
        finally
        {
            child.Dispose();
        }
        return true;
    }

    /// <summary>
    /// Mounts <paramref name="child"/> under <paramref name="parent"/> before <paramref name="insertBefore"/> and binds
    /// its unmount/dispose lifecycle to <paramref name="disposables"/> (for conditional branches, list items, and slots).
    /// Rolls back all created nodes and subscriptions if <see cref="Build"/> throws.
    /// </summary>
    public static T MountScopedChild<T>(
        T child,
        NodeArena arena,
        NodeId parent,
        ref DisposableBag disposables,
        NodeId insertBefore = default)
        where T : WowComponent
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(arena);

        MountChildTrackedCore(child, arena, parent, insertBefore, outerTrackedNodes: null);
        disposables.Add(new ActionDisposable(() =>
        {
            try
            {
                child.Unmount(arena);
            }
            finally
            {
                child.Dispose();
            }
        }));
        return child;
    }

    internal static void MountChildTrackedCore<T>(
        T child,
        NodeArena arena,
        NodeId parent,
        NodeId insertBefore,
        List<NodeId>? outerTrackedNodes)
        where T : WowComponent
    {
        var createdNodes = outerTrackedNodes ?? [with(4)];
        var startIndex = createdNodes.Count;
        var mounted = false;
        try
        {
            child.MountTracked(arena, parent, createdNodes, insertBefore);
            mounted = true;
        }
        finally
        {
            if (!mounted)
            {
                try
                {
                    child.Unmount(arena);
                }
                finally
                {
                    try
                    {
                        child.Dispose();
                    }
                    finally
                    {
                        for (var i = createdNodes.Count - 1; i >= startIndex; i--)
                        {
                            var orphan = createdNodes[i];
                            if (arena.IsAlive(orphan))
                            {
                                arena.DestroySubtree(orphan);
                            }
                        }

                        if (outerTrackedNodes is not null && createdNodes.Count > startIndex)
                        {
                            createdNodes.RemoveRange(startIndex, createdNodes.Count - startIndex);
                        }
                    }
                }
            }
        }
    }

    /// <summary>Gets the slot delegate registered under <paramref name="name"/> (<see langword="null"/>, empty, or <c>"default"</c> returns <see cref="DefaultSlot"/>).</summary>
    public WowSlot? GetSlot(string? name = null)
    {
        if (IsDefaultSlotName(name))
        {
            return DefaultSlot;
        }
        return _namedSlots is not null && _namedSlots.TryGetValue(name!, out var slot) ? slot : null;
    }

    /// <summary>Assigns or clears a named slot delegate (<see langword="null"/>, empty, or <c>"default"</c> assigns <see cref="DefaultSlot"/>).</summary>
    public void SetSlot(string name, WowSlot? slot)
    {
        if (IsDefaultSlotName(name))
        {
            DefaultSlot = slot;
            return;
        }

        if (slot is null)
        {
            _namedSlots?.Remove(name);
            return;
        }

        _namedSlots ??= [with(StringComparer.Ordinal)];
        _namedSlots[name] = slot;
    }

    /// <summary>Returns <see langword="true"/> when a slot delegate is registered for <paramref name="name"/>.</summary>
    public bool HasSlot(string? name = null) => GetSlot(name) is not null;

    /// <summary>
    /// Mounts the default slot into <paramref name="parent"/> before <paramref name="insertBefore"/>, or renders
    /// <paramref name="fallback"/> when no default slot was provided. Returns <see langword="true"/> if caller-supplied
    /// slot content was rendered, or <see langword="false"/> otherwise.
    /// </summary>
    public bool MountSlot(
        ref ComponentMountContext ctx,
        NodeId parent,
        ref DisposableBag disposables,
        NodeId insertBefore = default,
        WowSlot? fallback = null)
        => MountSlot(null, ref ctx, parent, ref disposables, insertBefore, fallback);

    /// <summary>
    /// Mounts the slot identified by <paramref name="name"/> into <paramref name="parent"/> before
    /// <paramref name="insertBefore"/>, or renders <paramref name="fallback"/> when absent. Returns
    /// <see langword="true"/> if caller-supplied slot content was rendered, or <see langword="false"/> otherwise.
    /// </summary>
    public bool MountSlot(
        string? name,
        ref ComponentMountContext ctx,
        NodeId parent,
        ref DisposableBag disposables,
        NodeId insertBefore = default,
        WowSlot? fallback = null)
    {
        var slot = GetSlot(name);
        if (slot is not null)
        {
            slot(ref ctx, parent, insertBefore, ref disposables);
            return true;
        }

        if (fallback is not null)
        {
            fallback(ref ctx, parent, insertBefore, ref disposables);
        }
        return false;
    }

    /// <summary>
    /// Unmounts this component from <paramref name="arena"/>, invoking <see cref="OnUnmounting"/>,
    /// cascading LIFO unmount/dispose to all owned child components, releasing component-scoped subscriptions,
    /// and destroying its retained node subtree.
    /// </summary>
    public void Unmount(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var root = RootNode;
        CancelUnmountToken();
        if (root.IsNone)
        {
            try
            {
                UnmountChildrenLifo(arena);
            }
            finally
            {
                try
                {
                    _disposables.Dispose();
                }
                finally
                {
                    arena.NotifyComponentUnmounting(this);
                }
            }
            return;
        }

        try
        {
            OnUnmounting();
        }
        finally
        {
            try
            {
                UnmountChildrenLifo(arena);
            }
            finally
            {
                try
                {
                    _disposables.Dispose();
                }
                finally
                {
                    arena.NotifyComponentUnmounting(this);
                    RootNode = NodeId.None;
                    HostNodeArena = null;
                    arena.DestroySubtree(root);
                }
            }
        }
    }

    protected abstract NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables);

    /// <summary>Lifecycle hook invoked immediately after this component mounts its subtree.</summary>
    protected virtual void OnMounted()
    {
    }

    /// <summary>
    /// Async lifecycle hook invoked immediately after <see cref="OnMounted"/> with a cancellation token
    /// automatically canceled on unmount/dispose. Zero-allocation when not overridden.
    /// </summary>
    protected virtual ValueTask OnMountedAsync(CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    /// <summary>Runs a component-scoped async workflow automatically canceled when the component unmounts.</summary>
    protected void RunAsync(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var token = UnmountToken;
        UiAsyncRuntime.RunFireAndForget(() => work(token));
    }

    /// <summary>Runs a component-scoped <see cref="ValueTask"/> workflow automatically canceled when the component unmounts.</summary>
    protected void RunAsync(Func<CancellationToken, ValueTask> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var token = UnmountToken;
        UiAsyncRuntime.RunFireAndForget(() => work(token));
    }

    private void InvokeOnMountedAsync()
    {
        try
        {
            var vt = OnMountedAsync(UnmountToken);
            if (!vt.IsCompletedSuccessfully)
            {
                UiAsyncRuntime.ObserveValueTask(vt);
            }
        }
        catch (Exception ex)
        {
            UiAsyncRuntime.ReportUnhandledException(ex);
        }
    }

    private void CancelUnmountToken()
    {
        var cts = Interlocked.Exchange(ref _unmountCts, null);
        if (cts is null) return;
        try
        {
            cts.Cancel();
        }
        finally
        {
            cts.Dispose();
        }
    }

    /// <summary>Lifecycle hook invoked after a parent pushes updated parameter values into a mounted component.</summary>
    public virtual void OnParametersUpdated()
    {
    }

    /// <summary>Lifecycle hook invoked immediately before this component unmounts its subtree.</summary>
    protected virtual void OnUnmounting()
    {
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases component-scoped subscriptions and disposes any remaining owned child components.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelUnmountToken();
            try
            {
                DisposeChildrenLifo();
            }
            finally
            {
                _disposables.Dispose();
            }
        }
    }

    private static bool IsDefaultSlotName(string? name)
        => string.IsNullOrEmpty(name) || string.Equals(name, "default", StringComparison.Ordinal);

    private void UnmountChildrenLifo(NodeArena arena)
    {
        if (_mountedChildren is null || _mountedChildren.Count == 0)
        {
            return;
        }

        List<Exception>? exceptions = null;
        while (_mountedChildren.Count > 0)
        {
            var lastIndex = _mountedChildren.Count - 1;
            var child = _mountedChildren[lastIndex];
            _mountedChildren.RemoveAt(lastIndex);
            try
            {
                child.Unmount(arena);
            }
            catch (Exception ex)
            {
                exceptions ??= [with(1)];
                exceptions.Add(ex);
            }
            finally
            {
                try
                {
                    child.Dispose();
                }
                catch (Exception ex)
                {
                    exceptions ??= [with(1)];
                    exceptions.Add(ex);
                }
            }
        }

        DisposableBag.ThrowCollectedExceptions(exceptions);
    }

    private void DisposeChildrenLifo()
    {
        if (_mountedChildren is null || _mountedChildren.Count == 0)
        {
            return;
        }

        List<Exception>? exceptions = null;
        while (_mountedChildren.Count > 0)
        {
            var lastIndex = _mountedChildren.Count - 1;
            var child = _mountedChildren[lastIndex];
            _mountedChildren.RemoveAt(lastIndex);
            try
            {
                child.Dispose();
            }
            catch (Exception ex)
            {
                exceptions ??= [with(1)];
                exceptions.Add(ex);
            }
        }

        DisposableBag.ThrowCollectedExceptions(exceptions);
    }
}

public ref struct ComponentMountContext
{
    private readonly List<NodeId>? _trackedNodes;
    internal AnchorSlot? ActiveSlot { get; }

    public NodeArena Arena { get; }

    public ComponentMountContext(NodeArena arena)
        : this(arena, trackedNodes: null, activeSlot: null)
    {
    }

    internal ComponentMountContext(NodeArena arena, List<NodeId>? trackedNodes, AnchorSlot? activeSlot = null)
    {
        Arena = arena;
        _trackedNodes = trackedNodes;
        ActiveSlot = activeSlot;
    }

    public NodeId CreateElement(ElementTag tag, string? debugName = null)
    {
        var node = Arena.CreateNode(tag, debugName);
        _trackedNodes?.Add(node);
        return node;
    }

    public NodeId CreateText(NodeId parent, string? initialText = null, string? debugName = null)
        => CreateTextBefore(parent, NodeId.None, initialText, debugName);

    /// <summary>Creates a text node and inserts it under <paramref name="parent"/> before <paramref name="insertBefore"/>.</summary>
    public NodeId CreateTextBefore(NodeId parent, NodeId insertBefore, string? initialText = null, string? debugName = null)
    {
        var node = Arena.CreateNode(ElementTag.Text, debugName ?? "Text");
        _trackedNodes?.Add(node);
        Arena.SetText(node, initialText);
        if (!parent.IsNone)
        {
            Arena.InsertBefore(parent, node, insertBefore);
        }
        return node;
    }

    /// <summary>Attaches <paramref name="child"/> under <paramref name="parent"/> before <paramref name="insertBefore"/> (or appends when <see cref="NodeId.None"/>).</summary>
    public void AttachChild(NodeId parent, NodeId child, NodeId insertBefore = default)
        => Arena.InsertBefore(parent, child, insertBefore);

    /// <summary>
    /// Creates a child <see cref="ComponentMountContext"/> that preserves arena and tracked-node rollback state
    /// while clearing <see cref="ActiveSlot"/> when descending into a child container element's children.
    /// </summary>
    public ComponentMountContext ForChildContainer() => new(Arena, _trackedNodes, activeSlot: null);

    /// <summary>
    /// Returns the enclosing <see cref="AnchorSlot"/>'s dynamic trailing anchor when mounting directly inside that
    /// slot's parent, or a static <see cref="SlotAnchor.BeforeNode"/> for <paramref name="fallbackInsertBefore"/> otherwise.
    /// </summary>
    public SlotAnchor GetTrailingAnchor(NodeId fallbackInsertBefore = default)
        => ActiveSlot is not null ? ActiveSlot.TrailingAnchor : SlotAnchor.BeforeNode(fallbackInsertBefore);

    /// <summary>
    /// Returns the enclosing <see cref="AnchorSlot"/>'s dynamic trailing anchor only when <paramref name="targetParent"/>
    /// matches the active slot's parent container; otherwise falls back safely to <see cref="SlotAnchor.BeforeNode"/>.
    /// </summary>
    public SlotAnchor GetTrailingAnchor(NodeId targetParent, NodeId fallbackInsertBefore)
        => ActiveSlot is not null && ActiveSlot.Parent == targetParent
            ? ActiveSlot.TrailingAnchor
            : SlotAnchor.BeforeNode(fallbackInsertBefore);

    /// <summary>Registers a nested dynamic slot with the enclosing <see cref="AnchorSlot"/> when sharing the same parent container.</summary>
    public void RegisterNestedSlot(ISlotAnchor slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (ActiveSlot is null)
        {
            return;
        }
        if (slot is ISlotAnchorHost host && host.Parent != ActiveSlot.Parent)
        {
            return;
        }
        ActiveSlot.RegisterChildAnchor(slot);
    }

    /// <summary>Mounts a scoped child component using this context's arena/tracking list and binds its teardown to <paramref name="disposables"/>.</summary>
    public T MountChild<T>(T child, NodeId parent, ref DisposableBag disposables, NodeId insertBefore = default)
        where T : WowComponent
    {
        ArgumentNullException.ThrowIfNull(child);
        var arena = Arena;
        WowComponent.MountChildTrackedCore(child, arena, parent, insertBefore, _trackedNodes);

        disposables.Add(new ActionDisposable(() =>
        {
            try
            {
                child.Unmount(arena);
            }
            finally
            {
                child.Dispose();
            }
        }));
        return child;
    }
}
