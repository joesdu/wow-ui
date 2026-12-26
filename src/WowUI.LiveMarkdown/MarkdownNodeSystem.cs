using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.LiveMarkdown;

/// <summary>Outcome returned by <see cref="MarkdownNode.Update"/> during incremental tree synchronization.</summary>
public enum NodeUpdateResult : byte
{
    /// <summary>The node's syntax was unchanged; existing visual controls were reused untouched.</summary>
    Unchanged = 0,
    /// <summary>The node updated its existing visual controls in place.</summary>
    Applied = 1,
    /// <summary>The node had to be replaced because the syntax kind or structure was incompatible.</summary>
    Replaced = 2,
    /// <summary>No registered node handled the syntax element, or updating was skipped.</summary>
    Skipped = 3
}

/// <summary>Lifecycle hook context passed to <c>initialize</c>, <c>beforeUpdate</c>, and <c>cleanup</c> callbacks.</summary>
public readonly record struct MarkdownNodeHookContext<TNode>(
    TNode Node,
    MarkdownRenderer? Renderer,
    MarkdownSyntaxNode? Syntax)
    where TNode : MarkdownNode;

/// <summary>Lifecycle hook context passed to <c>afterUpdate</c> callbacks including the <see cref="NodeUpdateResult"/>.</summary>
public readonly record struct MarkdownNodeUpdateHookContext<TNode>(
    TNode Node,
    MarkdownRenderer? Renderer,
    MarkdownSyntaxNode Syntax,
    NodeUpdateResult Result)
    where TNode : MarkdownNode;

/// <summary>
/// Typed lifecycle hook registry matching <c>LiveMarkdown.Avalonia</c>'s <c>MarkdownRenderer.NodeHooks</c>
/// and <c>MarkdownNode.GlobalHooks</c>. Registered delegates match <typeparamref name="TNode"/> and any derived subclasses
/// without runtime reflection.
/// </summary>
public sealed class MarkdownNodeHooks
{
    private readonly Lock _lock = new();
    private readonly List<IHookEntry> _entries = new();
    private volatile IHookEntry[] _cachedSnapshot = Array.Empty<IHookEntry>();

    private interface IHookEntry
    {
        void OnInitialize(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode? syntax);
        void OnBeforeUpdate(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode syntax);
        void OnAfterUpdate(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode syntax, NodeUpdateResult result);
        void OnCleanup(MarkdownNode node, MarkdownRenderer? renderer);
        void DisposeCleanupAll();
    }

    private sealed class HookEntry<TNode>(
        Action<MarkdownNodeHookContext<TNode>>? initialize,
        Action<MarkdownNodeHookContext<TNode>>? beforeUpdate,
        Action<MarkdownNodeUpdateHookContext<TNode>>? afterUpdate,
        Action<MarkdownNodeHookContext<TNode>>? cleanup) : IHookEntry
        where TNode : MarkdownNode
    {
        private readonly Lock _trackedLock = new();
        private readonly HashSet<TNode> _initializedNodes = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<TNode, MarkdownRenderer?> _nodeRenderers = new(ReferenceEqualityComparer.Instance);

        public void OnInitialize(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode? syntax)
        {
            if (node is not TNode typed) return;
            lock (_trackedLock)
            {
                if (!_initializedNodes.Add(typed)) return;
                _nodeRenderers[typed] = renderer;
            }
            initialize?.Invoke(new MarkdownNodeHookContext<TNode>(typed, renderer, syntax));
        }

        public void OnBeforeUpdate(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode syntax)
        {
            if (node is not TNode typed) return;
            EnsureTracked(typed, renderer);
            beforeUpdate?.Invoke(new MarkdownNodeHookContext<TNode>(typed, renderer, syntax));
        }

        public void OnAfterUpdate(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode syntax, NodeUpdateResult result)
        {
            if (node is not TNode typed) return;
            EnsureTracked(typed, renderer);
            afterUpdate?.Invoke(new MarkdownNodeUpdateHookContext<TNode>(typed, renderer, syntax, result));
        }

        public void OnCleanup(MarkdownNode node, MarkdownRenderer? renderer)
        {
            if (node is not TNode typed) return;
            bool wasTracked;
            lock (_trackedLock)
            {
                wasTracked = _initializedNodes.Remove(typed);
                _nodeRenderers.Remove(typed);
            }
            if (wasTracked)
            {
                cleanup?.Invoke(new MarkdownNodeHookContext<TNode>(typed, renderer, null));
            }
        }

        public void DisposeCleanupAll()
        {
            List<(TNode Node, MarkdownRenderer? Renderer)> snapshot;
            lock (_trackedLock)
            {
                if (_initializedNodes.Count == 0) return;
                snapshot = new List<(TNode, MarkdownRenderer?)>(_initializedNodes.Count);
                foreach (var node in _initializedNodes)
                {
                    _nodeRenderers.TryGetValue(node, out var renderer);
                    snapshot.Add((node, renderer));
                }
                _initializedNodes.Clear();
                _nodeRenderers.Clear();
            }

            if (cleanup is null) return;
            for (var i = 0; i < snapshot.Count; i++)
            {
                cleanup(new MarkdownNodeHookContext<TNode>(snapshot[i].Node, snapshot[i].Renderer, null));
            }
        }

        private void EnsureTracked(TNode typed, MarkdownRenderer? renderer)
        {
            lock (_trackedLock)
            {
                _initializedNodes.Add(typed);
                _nodeRenderers[typed] = renderer;
            }
        }
    }

    private sealed class HookRegistration(MarkdownNodeHooks owner, IHookEntry entry) : IDisposable
    {
        private MarkdownNodeHooks? _owner = owner;
        private IHookEntry? _entry = entry;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            var entry = Interlocked.Exchange(ref _entry, null);
            if (owner is not null && entry is not null)
            {
                owner.Unregister(entry);
            }
        }
    }

    /// <summary>Number of currently active hook registrations.</summary>
    public int Count => _cachedSnapshot.Length;

    /// <summary>True when at least one hook is currently registered (zero-lock fast check).</summary>
    internal bool HasHooks => _cachedSnapshot.Length > 0;

    /// <summary>
    /// Registers lifecycle callbacks for <typeparamref name="TNode"/> and all derived node subclasses.
    /// Dispose the returned handle when the owning scope ends.
    /// </summary>
    public IDisposable Register<TNode>(
        Action<MarkdownNodeHookContext<TNode>>? initialize = null,
        Action<MarkdownNodeHookContext<TNode>>? beforeUpdate = null,
        Action<MarkdownNodeUpdateHookContext<TNode>>? afterUpdate = null,
        Action<MarkdownNodeHookContext<TNode>>? cleanup = null)
        where TNode : MarkdownNode
    {
        var entry = new HookEntry<TNode>(initialize, beforeUpdate, afterUpdate, cleanup);
        lock (_lock)
        {
            _entries.Add(entry);
            _cachedSnapshot = _entries.ToArray();
        }
        return new HookRegistration(this, entry);
    }

    internal void InvokeInitialize(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode? syntax)
    {
        var snapshot = _cachedSnapshot;
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].OnInitialize(node, renderer, syntax);
        }
    }

    internal void InvokeBeforeUpdate(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode syntax)
    {
        var snapshot = _cachedSnapshot;
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].OnBeforeUpdate(node, renderer, syntax);
        }
    }

    internal void InvokeAfterUpdate(MarkdownNode node, MarkdownRenderer? renderer, MarkdownSyntaxNode syntax, NodeUpdateResult result)
    {
        var snapshot = _cachedSnapshot;
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].OnAfterUpdate(node, renderer, syntax, result);
        }
    }

    internal void InvokeCleanup(MarkdownNode node, MarkdownRenderer? renderer)
    {
        var snapshot = _cachedSnapshot;
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].OnCleanup(node, renderer);
        }
    }

    private void Unregister(IHookEntry entry)
    {
        bool removed;
        lock (_lock)
        {
            removed = _entries.Remove(entry);
            if (removed)
            {
                _cachedSnapshot = _entries.Count == 0 ? Array.Empty<IHookEntry>() : _entries.ToArray();
            }
        }
        if (removed)
        {
            entry.DisposeCleanupAll();
        }
    }
}

/// <summary>Fluent registry editor passed to <see cref="MarkdownNode.Edit"/>.</summary>
public sealed class MarkdownNodeRegistryBuilder
{
    private static class SyntaxTypeCache<TNode>
        where TNode : MarkdownNode, new()
    {
        public static readonly Type TargetSyntaxType = new TNode().TargetSyntaxType;
    }

    private readonly Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)> _factories;

    internal MarkdownNodeRegistryBuilder(Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)> factories)
        => _factories = factories;

    /// <summary>Registers a block or inline <see cref="MarkdownNode"/> implementation (zero reflection).</summary>
    public MarkdownNodeRegistryBuilder Register<TNode>()
        where TNode : MarkdownNode, new()
    {
        _factories[SyntaxTypeCache<TNode>.TargetSyntaxType] = (typeof(TNode), static () => new TNode());
        return this;
    }

    /// <summary>Unregisters <typeparamref name="TNode"/> so its syntax type is skipped or falls back.</summary>
    public MarkdownNodeRegistryBuilder Unregister<TNode>()
        where TNode : MarkdownNode, new()
    {
        var targetType = SyntaxTypeCache<TNode>.TargetSyntaxType;
        if (_factories.TryGetValue(targetType, out var existing) && existing.NodeType == typeof(TNode))
        {
            _factories.Remove(targetType);
        }
        return this;
    }

    internal void RegisterDirect<TNode, TSyntax>()
        where TNode : MarkdownNode, new()
        where TSyntax : MarkdownSyntaxNode
    {
        _factories[typeof(TSyntax)] = (typeof(TNode), static () => new TNode());
    }

    /// <summary>Removes all registered node mappings.</summary>
    public MarkdownNodeRegistryBuilder Clear()
    {
        _factories.Clear();
        return this;
    }

    /// <summary>Restores the complete set of built-in block, inline, Mermaid, and Math node mappings.</summary>
    public MarkdownNodeRegistryBuilder ResetDefaults()
    {
        _factories.Clear();
        MarkdownNode.RegisterBuiltInDefaults(this);
        return this;
    }
}

/// <summary>Per-update context threaded through the <see cref="MarkdownNode"/> tree during incremental synchronization.</summary>
public sealed class MarkdownNodeUpdateContext
{
    /// <summary>Creates a new update context.</summary>
    public MarkdownNodeUpdateContext(
        MarkdownRenderer renderer,
        MarkdownDocument document,
        MarkdownTheme theme,
        MarkdownSourceSpan changedSpan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(theme);
        Renderer = renderer;
        Document = document;
        Theme = theme;
        ChangedSpan = changedSpan;
        CancellationToken = cancellationToken;
    }

    /// <summary>Owning <see cref="MarkdownRenderer"/>.</summary>
    public MarkdownRenderer Renderer { get; }

    /// <summary>Parsed document snapshot being applied.</summary>
    public MarkdownDocument Document { get; }

    /// <summary>Resolved visual theme.</summary>
    public MarkdownTheme Theme { get; }

    /// <summary>UTF-16 range modified since the previous update (used to skip untouched subtrees).</summary>
    public MarkdownSourceSpan ChangedSpan { get; }

    /// <summary>Cancellation token for cooperative update cancellation.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>Optional mounted WowUI <see cref="NodeArena"/>.</summary>
    public NodeArena? Arena => Renderer.MountedArena;

    /// <summary>Optional attached or ambient <see cref="RenderFramePipeline"/> for rich text spans and GPU images.</summary>
    public RenderFramePipeline? Pipeline => Renderer.EffectivePipeline;

    /// <summary>Base path for resolving relative image URLs.</summary>
    public string? ImageBasePath => Renderer.ImageBasePath;

    /// <summary>Active image loader.</summary>
    public IAsyncImageLoader ImageLoader => Renderer.ImageLoader ?? MarkdownAsyncImageLoader.Default;

    /// <summary>Active syntax highlighter.</summary>
    public SyntaxHighlighter SyntaxHighlighter => Renderer.SyntaxHighlighter;

    /// <summary>Active code block theme preset.</summary>
    public CodeBlockThemeName CodeBlockColorTheme => Renderer.EffectiveCodeBlockColorTheme;

    /// <summary>Active custom code block theme name.</summary>
    public string? CodeBlockCustomColorTheme => Renderer.CodeBlockCustomColorTheme;

    /// <summary>Whether code blocks display line numbers.</summary>
    public bool ShowCodeBlockLineNumbers => Renderer.ShowCodeBlockLineNumbers;

    /// <summary>Inherited highlight styles table.</summary>
    public TextHighlightStyles? HighlightStyles => Renderer.HighlightStyles;

    /// <summary>True when a full visual refresh is required (e.g., theme change or initial mount).</summary>
    public bool ForceVisualSync { get; init; }
}

/// <summary>
/// Abstract base class for all extensible incremental Markdown visual tree nodes,
/// API-aligned with <c>LiveMarkdown.Avalonia.MarkdownNode</c>.
/// </summary>
public abstract class MarkdownNode
{
    private static readonly Lock RegistryLock = new();
    private static readonly Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)> NodeFactories = CreateDefaultFactories();
    private static volatile Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)> RegistrySnapshot =
        new(NodeFactories);

    private bool _hooksInitialized;

    /// <summary>Application-wide lifecycle hooks invoked for all <see cref="MarkdownRenderer"/> instances.</summary>
    public static MarkdownNodeHooks GlobalHooks { get; } = new();

    /// <summary>Registers a block or inline <see cref="MarkdownNode"/> globally without reflection.</summary>
    public static void Register<TNode>()
        where TNode : MarkdownNode, new()
    {
        Edit(static b => b.Register<TNode>());
    }

    /// <summary>Unregisters a previously registered <see cref="MarkdownNode"/> globally.</summary>
    public static void Unregister<TNode>()
        where TNode : MarkdownNode, new()
    {
        Edit(static b => b.Unregister<TNode>());
    }

    /// <summary>Atomically edits the global node registration table (registering/unregistering multiple nodes at once).</summary>
    public static void Edit(Action<MarkdownNodeRegistryBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        lock (RegistryLock)
        {
            var builder = new MarkdownNodeRegistryBuilder(NodeFactories);
            configure(builder);
            RegistrySnapshot = new Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)>(NodeFactories);
        }
    }

    /// <summary>Returns <see langword="true"/> when a node factory is currently registered for <paramref name="syntaxType"/> (or one of its base syntax types).</summary>
    public static bool IsRegisteredFor(Type syntaxType)
    {
        ArgumentNullException.ThrowIfNull(syntaxType);
        return TryResolveEntry(RegistrySnapshot, syntaxType, out _);
    }

    /// <summary>Creates the registered <see cref="MarkdownNode"/> for <paramref name="syntax"/>, or <see langword="null"/> if unregistered.</summary>
    public static MarkdownNode? CreateForSyntax(MarkdownSyntaxNode syntax)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        return TryResolveEntry(RegistrySnapshot, syntax.GetType(), out var entry) ? entry.Factory() : null;
    }

    internal static bool MatchesRegisteredType(MarkdownNode existing, MarkdownSyntaxNode syntax)
    {
        if (TryResolveEntry(RegistrySnapshot, syntax.GetType(), out var entry))
        {
            return existing.GetType() == entry.NodeType;
        }
        return existing.TargetSyntaxType.IsAssignableFrom(syntax.GetType());
    }

    private static bool TryResolveEntry(
        Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)> snapshot,
        Type syntaxType,
        out (Type NodeType, Func<MarkdownNode> Factory) entry)
    {
        var type = syntaxType;
        while (type is not null && type != typeof(object) && type != typeof(MarkdownSyntaxNode))
        {
            if (snapshot.TryGetValue(type, out entry))
            {
                return true;
            }
            type = type.BaseType;
        }
        entry = default;
        return false;
    }

    internal static void RegisterBuiltInDefaults(MarkdownNodeRegistryBuilder b)
    {
        // Blocks (zero prototype instantiation at startup)
        b.RegisterDirect<ParagraphBlockNode, MarkdownParagraph>();
        b.RegisterDirect<HeadingBlockNode, MarkdownHeading>();
        b.RegisterDirect<CodeBlockNode, MarkdownCodeBlock>();
        b.RegisterDirect<MermaidBlockNode, MarkdownMermaidBlock>();
        b.RegisterDirect<QuoteBlockNode, MarkdownBlockQuote>();
        b.RegisterDirect<AlertBlockNode, MarkdownAlertBlock>();
        b.RegisterDirect<ListBlockNode, MarkdownList>();
        b.RegisterDirect<ListItemBlockNode, MarkdownListItem>();
        b.RegisterDirect<ThematicBreakBlockNode, MarkdownThematicBreak>();
        b.RegisterDirect<TableNode, MarkdownTable>();
        b.RegisterDirect<HtmlBlockNode, MarkdownHtmlBlock>();
        b.RegisterDirect<FootnoteBlockNode, MarkdownFootnoteDefinition>();
        b.RegisterDirect<MathBlockNode, MarkdownMathBlock>();

        // Inlines
        b.RegisterDirect<LiteralInlineNode, MarkdownText>();
        b.RegisterDirect<EmphasisInlineNode, MarkdownEmphasis>();
        b.RegisterDirect<StrongInlineNode, MarkdownStrong>();
        b.RegisterDirect<StrikethroughInlineNode, MarkdownStrikethrough>();
        b.RegisterDirect<CodeInlineNode, MarkdownCodeSpan>();
        b.RegisterDirect<LinkInlineNode, MarkdownLink>();
        b.RegisterDirect<AutolinkInlineNode, MarkdownAutoLink>();
        b.RegisterDirect<ImageInlineNode, MarkdownImage>();
        b.RegisterDirect<LineBreakInlineNode, MarkdownLineBreak>();
        b.RegisterDirect<HtmlInlineNode, MarkdownHtmlInline>();
        b.RegisterDirect<FootnoteInlineNode, MarkdownFootnoteReference>();
        b.RegisterDirect<MathInlineNode, MarkdownMathInline>();
    }

    private static Dictionary<Type, (Type NodeType, Func<MarkdownNode> Factory)> CreateDefaultFactories()
    {
        var map = new Dictionary<Type, (Type, Func<MarkdownNode>)>(28);
        RegisterBuiltInDefaults(new MarkdownNodeRegistryBuilder(map));
        return map;
    }

    /// <summary>Concrete <see cref="MarkdownSyntaxNode"/> type handled by this node.</summary>
    public abstract Type TargetSyntaxType { get; }

    /// <summary>Markdown source span currently represented by this node.</summary>
    public MarkdownSourceSpan SourceSpan { get; protected set; }

    /// <summary>True when this node requires an update on the next synchronization pass.</summary>
    public bool IsDirty { get; protected set; } = true;

    /// <summary>Number of times this node actually applied a mutation (useful for verifying incremental reuse).</summary>
    public int UpdateCount { get; private set; }

    /// <summary>Updates this node against <paramref name="syntax"/>, invoking global and per-renderer lifecycle hooks.</summary>
    public NodeUpdateResult Update(MarkdownSyntaxNode syntax, MarkdownNodeUpdateContext context)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(context);
        context.CancellationToken.ThrowIfCancellationRequested();

        var hasGlobalHooks = GlobalHooks.HasHooks;
        var hasRendererHooks = context.Renderer.NodeHooks.HasHooks;

        if (!_hooksInitialized)
        {
            _hooksInitialized = true;
            if (hasGlobalHooks) GlobalHooks.InvokeInitialize(this, context.Renderer, syntax);
            if (hasRendererHooks) context.Renderer.NodeHooks.InvokeInitialize(this, context.Renderer, syntax);
        }

        if (hasGlobalHooks) GlobalHooks.InvokeBeforeUpdate(this, context.Renderer, syntax);
        if (hasRendererHooks) context.Renderer.NodeHooks.InvokeBeforeUpdate(this, context.Renderer, syntax);

        SourceSpan = syntax.Span;
        var result = UpdateUntypedCore(syntax, context);
        if (result == NodeUpdateResult.Applied)
        {
            UpdateCount++;
        }
        IsDirty = false;

        if (hasGlobalHooks) GlobalHooks.InvokeAfterUpdate(this, context.Renderer, syntax, result);
        if (hasRendererHooks) context.Renderer.NodeHooks.InvokeAfterUpdate(this, context.Renderer, syntax, result);
        return result;
    }

    /// <summary>Releases any visual resources and invokes registered cleanup hooks.</summary>
    public void Cleanup(MarkdownRenderer? renderer)
    {
        CleanupCore(renderer);
        if (GlobalHooks.HasHooks) GlobalHooks.InvokeCleanup(this, renderer);
        if (renderer is not null && renderer.NodeHooks.HasHooks) renderer.NodeHooks.InvokeCleanup(this, renderer);
        _hooksInitialized = false;
    }

    /// <summary>
    /// Enumerates persistent document-content <see cref="MarkdownTextBlock"/> instances owned by this node in document order.
    /// Works identically before and after mounting to <see cref="NodeArena"/>.
    /// </summary>
    public virtual IEnumerable<MarkdownTextBlock> EnumerateTextBlocks() => Array.Empty<MarkdownTextBlock>();

    /// <summary>
    /// Zero-iterator-allocation traversal collecting owned <see cref="MarkdownTextBlock"/> controls into <paramref name="destination"/>.
    /// Falls back to <see cref="EnumerateTextBlocks"/> for custom user <see cref="MarkdownNode"/> subclasses.
    /// </summary>
    internal virtual void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        foreach (var tb in EnumerateTextBlocks())
        {
            if (includeHidden || tb.IsVisible)
            {
                destination.Add(tb);
            }
        }
    }

    /// <summary>Untyped dispatch implemented by generic base classes (<see cref="BlockNode{TSyntax}"/> / <see cref="InlineNode{TSyntax}"/>).</summary>
    protected abstract NodeUpdateResult UpdateUntypedCore(MarkdownSyntaxNode syntax, MarkdownNodeUpdateContext context);

    /// <summary>Override in derived nodes to clean up children or async work on detachment.</summary>
    protected virtual void CleanupCore(MarkdownRenderer? renderer)
    {
    }
}

/// <summary>Base class for block-level <see cref="MarkdownNode"/> elements owning a single <see cref="MarkdownVisualControl"/>.</summary>
public abstract class BlockNode : MarkdownNode
{
    /// <summary>Creates a block node owning <paramref name="control"/>.</summary>
    protected BlockNode(MarkdownVisualControl control)
    {
        ArgumentNullException.ThrowIfNull(control);
        Control = control;
    }

    /// <summary>Visual control owned by this block node.</summary>
    public MarkdownVisualControl Control { get; }

    /// <summary>Mounts this block's root <see cref="NodeId"/> into <paramref name="arena"/> under <paramref name="parent"/> if not yet mounted.</summary>
    public NodeId EnsureMounted(NodeArena arena, NodeId parent, NodeId insertBefore, MarkdownNodeUpdateContext context)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var needsSync = context.ForceVisualSync;

        if (Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId))
        {
            var created = arena.CreateNode(Control.Tag, Control.DebugName);
            Control.AttachNode(arena, created);
            if (!parent.IsNone)
            {
                arena.InsertBefore(parent, created, insertBefore);
            }
            needsSync = true;
        }
        else if (!parent.IsNone)
        {
            var topo = arena.GetTopology(Control.NodeId);
            if (topo.Parent.IsNone)
            {
                arena.InsertBefore(parent, Control.NodeId, insertBefore);
                needsSync = true;
            }
            else if (topo.Parent == parent && topo.NextSibling != insertBefore)
            {
                arena.MoveBefore(parent, Control.NodeId, insertBefore);
            }
        }

        if (needsSync)
        {
            SyncArena(context);
        }
        return Control.NodeId;
    }

    /// <summary>Synchronizes this block's current state into the mounted <see cref="NodeArena"/>.</summary>
    public void SyncArena(MarkdownNodeUpdateContext context)
    {
        if (context.Arena is null || Control.NodeId.IsNone || !context.Arena.IsAlive(Control.NodeId))
        {
            return;
        }
        SyncArenaCore(context);
    }

    /// <summary>Override to push layout, styles, and child nodes into <see cref="MarkdownNodeUpdateContext.Arena"/>.</summary>
    protected virtual void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
    }

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (Control.IsVisible && Control is MarkdownTextBlock tb)
        {
            yield return tb;
        }
    }

    /// <inheritdoc />
    internal override void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        if ((includeHidden || Control.IsVisible) && Control is MarkdownTextBlock tb)
        {
            destination.Add(tb);
        }
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        if (Control is MarkdownTextBlock tb)
        {
            renderer?.UnwireTextBlockEvents(tb);
        }
        var arena = Control.AttachedArena ?? renderer?.MountedArena;
        if (arena is not null && !Control.NodeId.IsNone && arena.IsAlive(Control.NodeId))
        {
            arena.DestroySubtree(Control.NodeId);
        }
        Control.DetachNode();
    }
}

/// <summary>Typed base class for leaf block nodes corresponding to <typeparamref name="TSyntax"/>.</summary>
public abstract class BlockNode<TSyntax> : BlockNode
    where TSyntax : MarkdownSyntaxNode
{
    /// <summary>Creates a typed block node owning <paramref name="control"/>.</summary>
    protected BlockNode(MarkdownVisualControl control) : base(control)
    {
    }

    /// <inheritdoc />
    public sealed override Type TargetSyntaxType => typeof(TSyntax);

    /// <inheritdoc />
    protected sealed override NodeUpdateResult UpdateUntypedCore(MarkdownSyntaxNode syntax, MarkdownNodeUpdateContext context)
    {
        if (syntax is not TSyntax typed)
        {
            return NodeUpdateResult.Replaced;
        }
        return UpdateCore(typed, context);
    }

    /// <summary>Applies incremental updates for <paramref name="syntax"/>.</summary>
    protected abstract NodeUpdateResult UpdateCore(TSyntax syntax, MarkdownNodeUpdateContext context);
}

/// <summary>
/// Typed base class for block nodes that own child <see cref="BlockNode"/> sequences
/// (e.g., <see cref="DocumentNode"/>, <see cref="QuoteBlockNode"/>, <see cref="ListBlockNode"/>, <see cref="ListItemBlockNode"/>)
/// with in-place incremental diffing and <see cref="NodeArena"/> node reuse.
/// </summary>
public abstract class ContainerBlockNode<TSyntax> : BlockNode<TSyntax>
    where TSyntax : MarkdownSyntaxNode
{
    private readonly List<BlockNode> _children = new();

    /// <summary>Creates a container block node owning <paramref name="control"/>.</summary>
    protected ContainerBlockNode(MarkdownVisualControl control) : base(control)
    {
    }

    /// <summary>Active child block nodes in document order.</summary>
    public IReadOnlyList<BlockNode> Children => _children;

    /// <summary>
    /// Incrementally reconciles <see cref="Children"/> against <paramref name="childSyntaxes"/> in place,
    /// reusing existing child <see cref="BlockNode"/> instances and their <see cref="NodeArena"/> handles whenever possible.
    /// </summary>
    protected NodeUpdateResult UpdateChildren(
        IReadOnlyList<MarkdownSyntaxNode> childSyntaxes,
        MarkdownNodeUpdateContext context,
        NodeId? containerNodeOverride = null)
    {
        var anyChanged = false;
        var arena = context.Arena;
        var hostNode = containerNodeOverride ?? Control.NodeId;
        var hasAliveHost = arena is not null && !hostNode.IsNone && arena.IsAlive(hostNode);
        var childSlot = 0;

        for (var s = 0; s < childSyntaxes.Count; s++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var childSyntax = childSyntaxes[s];

            if (!IsRegisteredFor(childSyntax.GetType()))
            {
                continue;
            }

            BlockNode node;
            var wasReused = false;
            if (childSlot < _children.Count && MatchesRegisteredType(_children[childSlot], childSyntax))
            {
                node = _children[childSlot];
                wasReused = true;
            }
            else
            {
                if (CreateForSyntax(childSyntax) is not BlockNode created)
                {
                    continue;
                }

                if (childSlot < _children.Count)
                {
                    _children[childSlot].Cleanup(context.Renderer);
                    _children[childSlot] = created;
                }
                else
                {
                    _children.Add(created);
                }
                node = created;
                anyChanged = true;
            }

            if (hasAliveHost)
            {
                var alreadyMountedInOrder = wasReused
                    && !node.Control.NodeId.IsNone
                    && arena!.IsAlive(node.Control.NodeId)
                    && arena.GetTopology(node.Control.NodeId).Parent == hostNode;

                if (!alreadyMountedInOrder || context.ForceVisualSync)
                {
                    var nextSibling = NodeId.None;
                    for (var n = childSlot + 1; n < _children.Count; n++)
                    {
                        var cand = _children[n].Control.NodeId;
                        if (!cand.IsNone && arena!.IsAlive(cand) && arena.GetTopology(cand).Parent == hostNode)
                        {
                            nextSibling = cand;
                            break;
                        }
                    }
                    _ = node.EnsureMounted(arena!, hostNode, nextSibling, context);
                }
            }

            var childResult = node.Update(childSyntax, context);
            if (childResult != NodeUpdateResult.Unchanged)
            {
                anyChanged = true;
            }

            childSlot++;
        }

        // Trim any trailing obsolete children cleanly
        while (_children.Count > childSlot)
        {
            var lastIdx = _children.Count - 1;
            var obsolete = _children[lastIdx];
            _children.RemoveAt(lastIdx);
            obsolete.Cleanup(context.Renderer);
            anyChanged = true;
        }

        return anyChanged ? NodeUpdateResult.Applied : NodeUpdateResult.Unchanged;
    }

    /// <summary>Mounts and synchronizes all existing children into <paramref name="context"/>'s <see cref="NodeArena"/>.</summary>
    protected void SyncChildrenToArena(MarkdownNodeUpdateContext context, NodeId? containerNodeOverride = null)
    {
        var arena = context.Arena;
        var hostNode = containerNodeOverride ?? Control.NodeId;
        if (arena is null || hostNode.IsNone || !arena.IsAlive(hostNode))
        {
            return;
        }

        for (var i = 0; i < _children.Count; i++)
        {
            _ = _children[i].EnsureMounted(arena, hostNode, NodeId.None, context);
        }
    }

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (!Control.IsVisible)
        {
            yield break;
        }

        for (var i = 0; i < _children.Count; i++)
        {
            foreach (var tb in _children[i].EnumerateTextBlocks())
            {
                yield return tb;
            }
        }
    }

    /// <inheritdoc />
    internal override void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        if (!includeHidden && !Control.IsVisible)
        {
            return;
        }

        for (var i = 0; i < _children.Count; i++)
        {
            var child = _children[i];
            if (includeHidden || child.Control.IsVisible)
            {
                child.CollectTextBlocks(destination, includeHidden);
            }
        }
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        for (var i = _children.Count - 1; i >= 0; i--)
        {
            _children[i].Cleanup(renderer);
        }
        _children.Clear();
        base.CleanupCore(renderer);
    }
}

/// <summary>Non-generic base class for inline <see cref="MarkdownNode"/> elements.</summary>
public abstract class InlineNode : MarkdownNode
{
    private readonly List<MarkdownInlineElement> _inlines = new();

    /// <summary>Primary inline element produced by this node (aligned with <c>context.Node.Inline</c> in <c>LiveMarkdown.Avalonia</c>).</summary>
    public MarkdownInlineElement Inline => _inlines.Count > 0 ? _inlines[0] : EmptyRun;

    /// <summary>All inline elements produced by this node.</summary>
    public IReadOnlyList<MarkdownInlineElement> Inlines => _inlines;

    private static readonly RunInline EmptyRun = new(string.Empty);

    /// <summary>Replaces this node's output with a single <paramref name="element"/>.</summary>
    protected void SetInline(MarkdownInlineElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        _inlines.Clear();
        _inlines.Add(element);
    }

    /// <summary>Replaces this node's output with multiple inline elements.</summary>
    protected void SetInlines(IEnumerable<MarkdownInlineElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        _inlines.Clear();
        _inlines.AddRange(elements);
    }

    /// <summary>Clears this node's output inlines.</summary>
    protected void ClearInlines() => _inlines.Clear();
}

/// <summary>Typed base class for inline <see cref="MarkdownNode"/> elements corresponding to <typeparamref name="TSyntax"/>.</summary>
public abstract class InlineNode<TSyntax> : InlineNode
    where TSyntax : MarkdownInline
{
    /// <inheritdoc />
    public sealed override Type TargetSyntaxType => typeof(TSyntax);

    /// <inheritdoc />
    protected sealed override NodeUpdateResult UpdateUntypedCore(MarkdownSyntaxNode syntax, MarkdownNodeUpdateContext context)
    {
        if (syntax is not TSyntax typed)
        {
            return NodeUpdateResult.Replaced;
        }
        return UpdateCore(typed, context);
    }

    /// <summary>Applies incremental updates for <paramref name="syntax"/>.</summary>
    protected abstract NodeUpdateResult UpdateCore(TSyntax syntax, MarkdownNodeUpdateContext context);
}
