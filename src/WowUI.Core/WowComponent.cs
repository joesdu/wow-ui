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
        _items ??= new List<IDisposable>(4);
        _items.Add(disposable);
    }

    public void Dispose()
    {
        if (_items is null) return;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            _items[i].Dispose();
        }
        _items.Clear();
    }
}

public readonly record struct ActionDisposable(Action OnDispose) : IDisposable
{
    public void Dispose() => OnDispose();
}

/// <summary>
/// Base class for both .wowui compiled components and pure C# declarative components.
/// </summary>
public abstract class WowComponent : IDisposable
{
    private DisposableBag _disposables;
    public NodeId RootNode { get; private set; } = NodeId.None;

    public NodeId Mount(NodeArena arena, NodeId parent)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var ctx = new ComponentMountContext(arena);
        RootNode = Build(ref ctx, ref _disposables);
        if (!parent.IsNone && !RootNode.IsNone)
        {
            arena.AppendChild(parent, RootNode);
        }
        OnMounted();
        return RootNode;
    }

    /// <summary>
    /// Unmounts this component from <paramref name="arena"/>, invoking <see cref="OnUnmounting"/>,
    /// releasing component-scoped subscriptions, and destroying its retained node subtree.
    /// </summary>
    public void Unmount(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var root = RootNode;
        if (root.IsNone)
        {
            _disposables.Dispose();
            return;
        }

        try
        {
            OnUnmounting();
        }
        finally
        {
            _disposables.Dispose();
            RootNode = NodeId.None;
            arena.DestroySubtree(root);
        }
    }

    protected abstract NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables);

    /// <summary>Lifecycle hook invoked immediately after this component mounts its subtree.</summary>
    protected virtual void OnMounted()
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

    /// <summary>Releases component-scoped subscriptions. Derived components override this to release their own resources.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposables.Dispose();
        }
    }
}

public ref struct ComponentMountContext
{
    public NodeArena Arena { get; }

    public ComponentMountContext(NodeArena arena)
    {
        Arena = arena;
    }

    public NodeId CreateElement(ElementTag tag, string? debugName = null)
        => Arena.CreateNode(tag, debugName);

    public NodeId CreateText(NodeId parent, string? initialText = null, string? debugName = null)
    {
        var node = Arena.CreateNode(ElementTag.Text, debugName ?? "Text");
        Arena.SetText(node, initialText);
        if (!parent.IsNone) Arena.AppendChild(parent, node);
        return node;
    }
}
