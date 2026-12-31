using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Controls;

/// <summary>
/// Semantic layer classification for floating overlays managed by <see cref="PortalOverlayManager"/>.
/// </summary>
public enum OverlayKind : byte
{
    /// <summary>Blocking modal dialog centered in the viewport with a dimmed backdrop.</summary>
    Modal = 0,

    /// <summary>Edge-anchored sliding drawer panel with a dimmed backdrop.</summary>
    Drawer = 1,

    /// <summary>Anchor-positioned dropdown menu (e.g. Select, Autocomplete, ContextMenu).</summary>
    Dropdown = 2,

    /// <summary>Anchor-positioned floating card with interactive content.</summary>
    Popover = 3,

    /// <summary>Lightweight anchor-positioned informational tooltip.</summary>
    Tooltip = 4,

    /// <summary>Transient non-blocking status toast or notification.</summary>
    Toast = 5
}

/// <summary>
/// Reason why an <see cref="OverlayEntry"/> was dismissed or closed.
/// </summary>
public enum OverlayDismissReason : byte
{
    /// <summary>Closed explicitly by application code.</summary>
    Programmatic = 0,

    /// <summary>Dismissed by a pointer press outside the overlay's content bounds.</summary>
    ClickOutside = 1,

    /// <summary>Dismissed by pressing the <see cref="VirtualKey.Escape"/> key.</summary>
    EscapeKey = 2,

    /// <summary>Dismissed by clicking the dimmed backdrop behind a modal or drawer.</summary>
    BackdropClick = 3,

    /// <summary>Closed because the owning <see cref="PortalOverlayManager"/> was disposed.</summary>
    OverlayLayerDisposed = 4
}

/// <summary>
/// Result of routing a pointer-down coordinate through <see cref="PortalOverlayManager.ProcessPointerDown(float, float)"/>.
/// </summary>
public enum OverlayPointerOutcome : byte
{
    /// <summary>No overlay hit, dismissed, or blocked the click; forward normally to underlying page content.</summary>
    PassThrough = 0,

    /// <summary>The click landed inside an open overlay's content bounds; dispatch normally to the hit overlay controls.</summary>
    ContentHit = 1,

    /// <summary>The click landed outside a dismissible overlay and closed it; swallow the click so it does not leak.</summary>
    Dismissed = 2,

    /// <summary>The click landed on a non-dismissible backdrop or blocking overlay; swallow the click so it does not leak.</summary>
    Blocked = 3
}

/// <summary>
/// Configuration descriptor passed to <see cref="PortalOverlayManager.Open(OverlayOptions, WowSlot?)"/>.
/// </summary>
public sealed class OverlayOptions
{
    /// <summary>Default Ant Design v5 mask backdrop color: <c>rgba(0, 0, 0, 0.45)</c>.</summary>
    public static readonly ColorRgba DefaultBackdropColor = new(0, 0, 0, 115);

    /// <summary>Overlay category (Modal, Drawer, Dropdown, Popover, Tooltip, Toast).</summary>
    public OverlayKind Kind { get; init; } = OverlayKind.Popover;

    /// <summary>Optional debug name assigned to the portal node in <see cref="NodeArena"/>.</summary>
    public string? DebugName { get; init; }

    /// <summary>When true, mounts a full-viewport <c>position: fixed</c> dimming backdrop immediately below this overlay.</summary>
    public bool ShowBackdrop { get; init; }

    /// <summary>Backdrop fill color when <see cref="ShowBackdrop"/> is true (defaults to <see cref="DefaultBackdropColor"/>).</summary>
    public ColorRgba BackdropColor { get; init; } = DefaultBackdropColor;

    /// <summary>When true, pointer presses outside this overlay dismiss it without leaking the click.</summary>
    public bool DismissOnClickOutside { get; init; } = true;

    /// <summary>When true, pressing <see cref="VirtualKey.Escape"/> dismisses this overlay when it is topmost.</summary>
    public bool DismissOnEscape { get; init; } = true;

    /// <summary>When true, pointer presses outside this overlay are blocked from reaching lower layers even if <see cref="DismissOnClickOutside"/> is false.</summary>
    public bool BlockUnderlyingPointerEvents { get; init; }

    /// <summary>When true, saves the currently focused node on open and restores it on close via <see cref="FocusManager"/>.</summary>
    public bool RestoreFocusOnClose { get; init; } = true;

    /// <summary>Optional specific node to focus immediately after the overlay mounts.</summary>
    public NodeId InitialFocusNode { get; init; } = NodeId.None;

    /// <summary>When true and <see cref="InitialFocusNode"/> is unset, focuses the first tabbable node inside the overlay.</summary>
    public bool AutoFocusFirstTabbable { get; init; }

    /// <summary>Optional explicit fixed viewport rectangle (<c>left/top/width/height</c>) applied on open.</summary>
    public LayoutRect? InitialRect { get; init; }

    /// <summary>When true, centers the overlay in the viewport via <c>position: fixed; inset: 0; margin: auto</c>.</summary>
    public bool CenterInViewport { get; init; }

    /// <summary>Optional explicit width in logical pixels (used with <see cref="CenterInViewport"/> or standalone sizing).</summary>
    public float Width { get; init; }

    /// <summary>Optional explicit height in logical pixels (used with <see cref="CenterInViewport"/> or standalone sizing).</summary>
    public float Height { get; init; }

    /// <summary>Optional explicit CSS <c>z-index</c> override; when null, assigned monotonically ascending.</summary>
    public int? ExplicitZIndex { get; init; }

    /// <summary>Optional anchor node whose viewport rect is tracked by <see cref="PortalOverlayManager.RepositionToAnchor"/> and <see cref="PortalOverlayManager.RepositionAll"/>.</summary>
    public NodeId AnchorNode { get; init; } = NodeId.None;

    /// <summary>Optional anchor placement request evaluated via <see cref="OverlayPositioner.Compute"/> on open.</summary>
    public OverlayPlacementRequest? AnchorPlacement { get; init; }

    /// <summary>When true, keeps <c>width: auto</c> on the portal container so it shrink-wraps its content and repositions as intrinsic width changes.</summary>
    public bool AutoSizeWidth { get; init; }

    /// <summary>When true, keeps <c>height: auto</c> on the portal container so it shrink-wraps its content and repositions as intrinsic height changes.</summary>
    public bool AutoSizeHeight { get; init; }

    /// <summary>When true, matches the portal container's width to the live <see cref="AnchorNode"/> width (clamped to <see cref="MinPopupWidth"/>).</summary>
    public bool MatchAnchorWidth { get; init; }

    /// <summary>Minimum logical width floor applied when <see cref="MatchAnchorWidth"/> is true.</summary>
    public float MinPopupWidth { get; init; }

    /// <summary>When true, pointer presses inside <see cref="AnchorNode"/> pass through to the anchor controls instead of triggering <see cref="DismissOnClickOutside"/>.</summary>
    public bool AllowAnchorPointerEvents { get; init; }

    /// <summary>When true, offsets vertical placement by <c>-AnchorRect.Height</c> so the popup overlays the anchor's top-left origin in place.</summary>
    public bool AlignToAnchorOrigin { get; init; }

    /// <summary>Callback invoked right before the overlay nodes and subscriptions are torn down.</summary>
    public Action<OverlayEntry, OverlayDismissReason>? OnDismissing { get; init; }

    /// <summary>Callback invoked after the overlay has been removed, cleaned up, and focus restored.</summary>
    public Action<OverlayEntry, OverlayDismissReason>? OnClosed { get; init; }
}

/// <summary>
/// Live handle representing a single mounted overlay in a <see cref="PortalOverlayManager"/> Z-order stack.
/// </summary>
public sealed class OverlayEntry
{
    private DisposableBag _disposables;

    internal OverlayEntry(
        PortalOverlayManager manager,
        long id,
        OverlayOptions options,
        NodeId contentNode,
        NodeId backdropNode,
        int zIndex,
        int backdropZIndex,
        NodeId previousFocusedNode)
    {
        Owner = manager;
        Id = id;
        Kind = options.Kind;
        ContentNode = contentNode;
        BackdropNode = backdropNode;
        ZIndex = zIndex;
        BackdropZIndex = backdropZIndex;
        ShowBackdrop = options.ShowBackdrop;
        DismissOnClickOutside = options.DismissOnClickOutside;
        DismissOnEscape = options.DismissOnEscape;
        BlockUnderlyingPointerEvents = options.BlockUnderlyingPointerEvents;
        RestoreFocusOnClose = options.RestoreFocusOnClose;
        PreviousFocusedNode = previousFocusedNode;
        AnchorNode = options.AnchorNode;
        AnchorPlacement = options.AnchorPlacement;
        AutoSizeWidth = options.AutoSizeWidth && !options.MatchAnchorWidth;
        AutoSizeHeight = options.AutoSizeHeight;
        MatchAnchorWidth = options.MatchAnchorWidth;
        MinPopupWidth = MathF.Max(0f, options.MinPopupWidth);
        AllowAnchorPointerEvents = options.AllowAnchorPointerEvents;
        AlignToAnchorOrigin = options.AlignToAnchorOrigin;
        OnDismissing = options.OnDismissing;
        OnClosed = options.OnClosed;
        IsOpen = true;
    }

    /// <summary>Monotonically increasing overlay identifier.</summary>
    public long Id { get; }

    /// <summary>Semantic overlay category.</summary>
    public OverlayKind Kind { get; }

    /// <summary>Portal root node (<see cref="ElementTag.Portal"/>, <c>position: fixed</c>, <see cref="NodeBoundaryFlags.RepaintBoundary"/>) hosting the overlay's content.</summary>
    public NodeId ContentNode { get; }

    /// <summary>Optional full-viewport backdrop dimming node, or <see cref="NodeId.None"/> when <see cref="ShowBackdrop"/> is false.</summary>
    public NodeId BackdropNode { get; }

    /// <summary>Explicit CSS <c>z-index</c> assigned to <see cref="ContentNode"/>.</summary>
    public int ZIndex { get; internal set; }

    /// <summary>Explicit CSS <c>z-index</c> assigned to <see cref="BackdropNode"/> (or <c>0</c> when absent).</summary>
    public int BackdropZIndex { get; internal set; }

    /// <summary>True when a backdrop dimming node is mounted for this overlay.</summary>
    public bool ShowBackdrop { get; }

    /// <summary>True when pointer presses outside <see cref="ContentNode"/> dismiss this overlay.</summary>
    public bool DismissOnClickOutside { get; set; }

    /// <summary>True when pressing <see cref="VirtualKey.Escape"/> dismisses this overlay.</summary>
    public bool DismissOnEscape { get; set; }

    /// <summary>True when pointer presses outside <see cref="ContentNode"/> should not pass through to lower layers.</summary>
    public bool BlockUnderlyingPointerEvents { get; set; }

    /// <summary>True when closing this overlay restores <see cref="PreviousFocusedNode"/> via <see cref="FocusManager"/>.</summary>
    public bool RestoreFocusOnClose { get; set; }

    /// <summary>Node that held focus immediately before this overlay opened.</summary>
    public NodeId PreviousFocusedNode { get; internal set; }

    /// <summary>Optional anchor node associated with this overlay for repositioning.</summary>
    public NodeId AnchorNode { get; set; }

    /// <summary>Most recent anchor placement request used for this overlay, if any.</summary>
    public OverlayPlacementRequest? AnchorPlacement { get; internal set; }

    /// <summary>Most recent computed <see cref="OverlayPlacementResult"/> for an anchor-positioned overlay.</summary>
    public OverlayPlacementResult? PlacementResult { get; internal set; }

    /// <summary>Most recently assigned fixed viewport rectangle (used as a fallback hit-test box before layout runs).</summary>
    public LayoutRect? AssignedRect { get; internal set; }

    /// <summary>True while this overlay remains open in the stack.</summary>
    public bool IsOpen { get; internal set; }

    internal bool IsAutoHeightCentered { get; set; }
    internal bool NeedsAnchorReposition { get; set; }
    internal bool AutoSizeWidth { get; set; }
    internal bool AutoSizeHeight { get; set; }
    internal bool MatchAnchorWidth { get; set; }
    internal float MinPopupWidth { get; set; }
    internal bool AllowAnchorPointerEvents { get; set; }
    internal bool AlignToAnchorOrigin { get; set; }

    internal PortalOverlayManager Owner { get; }
    internal Action<OverlayEntry, OverlayDismissReason>? OnDismissing { get; }
    internal Action<OverlayEntry, OverlayDismissReason>? OnClosed { get; }
    internal ref DisposableBag Disposables => ref _disposables;

    /// <summary>Registers a subscription or child component teardown to be disposed automatically when this overlay closes.</summary>
    public void AddDisposable(IDisposable disposable)
    {
        ArgumentNullException.ThrowIfNull(disposable);
        if (!IsOpen)
        {
            disposable.Dispose();
            return;
        }
        _disposables.Add(disposable);
    }

    /// <summary>Closes this overlay through its owning <see cref="PortalOverlayManager"/>.</summary>
    public bool Close(OverlayDismissReason reason = OverlayDismissReason.Programmatic)
        => Owner.Close(this, reason);

    internal void TeardownNodesAndDisposables(NodeArena arena)
    {
        try
        {
            _disposables.Dispose();
        }
        finally
        {
            if (arena.IsAlive(ContentNode))
            {
                arena.DestroySubtree(ContentNode);
            }
            if (!BackdropNode.IsNone && arena.IsAlive(BackdropNode))
            {
                arena.DestroySubtree(BackdropNode);
            }
        }
    }
}

/// <summary>
/// Manages a Z-ordered stack of floating overlays (<see cref="OverlayKind.Modal"/>, <see cref="OverlayKind.Drawer"/>,
/// <see cref="OverlayKind.Dropdown"/>, <see cref="OverlayKind.Popover"/>, <see cref="OverlayKind.Tooltip"/>,
/// <see cref="OverlayKind.Toast"/>) mounted inside a <see cref="NodeBoundaryFlags.RepaintBoundary"/> overlay layer root
/// with explicit ascending CSS <c>z-index</c> and <see cref="PositionType.Fixed"/> positioning.
/// Coordinates dimmed backdrops, click-outside dismissal without click leakage, <see cref="VirtualKey.Escape"/>
/// topmost dismissal, <see cref="FocusManager"/> focus save/restore, and <see cref="OverlayPositioner"/> repositioning.
/// </summary>
public sealed class PortalOverlayManager : IDisposable
{
    private static readonly ConditionalWeakTable<NodeArena, PortalOverlayManager> AmbientManagers = [];
    private readonly int _zIndexStep;
    private readonly List<OverlayEntry> _stack = [with(8)];

    private long _nextEntryId = 1;
    private int _nextZIndex;
    private bool _disposed;

    /// <summary>
    /// Attaches a <see cref="PortalOverlayManager"/> to an existing <paramref name="overlayLayerRoot"/> node,
    /// marking it as a <see cref="NodeBoundaryFlags.RepaintBoundary"/> and viewport-anchored fixed stacking context.
    /// </summary>
    public PortalOverlayManager(
        NodeArena arena,
        NodeId overlayLayerRoot,
        FocusManager? focusManager = null,
        int baseZIndex = 1000,
        int zIndexStep = 10)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(overlayLayerRoot);

        Arena = arena;
        OverlayLayerRoot = overlayLayerRoot;
        FocusManager = focusManager;
        BaseZIndex = baseZIndex;
        _zIndexStep = Math.Max(2, zIndexStep);
        _nextZIndex = BaseZIndex + _zIndexStep;

        arena.SetBoundaries(overlayLayerRoot, arena.GetBoundaries(overlayLayerRoot) | NodeBoundaryFlags.RepaintBoundary);

        ref var rootExt = ref LayoutStyleTable.Edit(arena, overlayLayerRoot);
        rootExt.Position = PositionType.Fixed;
        rootExt.InsetLeft = LayoutLength.Px(0f);
        rootExt.InsetTop = LayoutLength.Px(0f);
        rootExt.Width = LayoutLength.Px(0f);
        rootExt.Height = LayoutLength.Px(0f);
        rootExt.SetOverflow(OverflowMode.Visible);
        rootExt.SetZIndex(BaseZIndex);
    }

    /// <summary>
    /// Creates a dedicated <see cref="ElementTag.Overlay"/> layer root under <paramref name="parentRoot"/>
    /// and returns a new <see cref="PortalOverlayManager"/> attached to it.
    /// </summary>
    public static PortalOverlayManager Create(
        NodeArena arena,
        NodeId parentRoot,
        FocusManager? focusManager = null,
        int baseZIndex = 1000,
        int zIndexStep = 10,
        string debugName = "OverlayLayerRoot")
    {
        ArgumentNullException.ThrowIfNull(arena);
        var layerRoot = arena.CreateNode(ElementTag.Overlay, debugName);
        if (!parentRoot.IsNone)
        {
            arena.AppendChild(parentRoot, layerRoot);
        }
        var manager = new PortalOverlayManager(arena, layerRoot, focusManager, baseZIndex, zIndexStep);
        AmbientManagers.AddOrUpdate(arena, manager);
        return manager;
    }

    /// <summary>Returns the ambient top-level <see cref="PortalOverlayManager"/> attached to <paramref name="arena"/> via <see cref="Create"/>, or <see langword="null"/>.</summary>
    public static PortalOverlayManager? TryGetForArena(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return AmbientManagers.TryGetValue(arena, out var manager) && !manager._disposed ? manager : null;
    }

    /// <summary>Arena owning the overlay layer and portal nodes.</summary>
    public NodeArena Arena { get; }

    /// <summary>Dedicated overlay layer root node (<see cref="NodeBoundaryFlags.RepaintBoundary"/>).</summary>
    public NodeId OverlayLayerRoot { get; }

    /// <summary>Optional <see cref="FocusManager"/> used to save and restore focus across overlay open/close.</summary>
    public FocusManager? FocusManager { get; }

    /// <summary>Base CSS <c>z-index</c> assigned to <see cref="OverlayLayerRoot"/>.</summary>
    public int BaseZIndex { get; }

    /// <summary>Number of currently open overlays.</summary>
    public int Count => _stack.Count;

    /// <summary>True when at least one overlay is currently open.</summary>
    public bool HasOpenOverlays => _stack.Count > 0;

    /// <summary>Currently open overlays ordered from bottommost (index 0) to topmost (last index).</summary>
    public IReadOnlyList<OverlayEntry> Entries => _stack;

    /// <summary>Topmost open overlay, or <see langword="null"/> when no overlays are open.</summary>
    public OverlayEntry? Topmost => _stack.Count > 0 ? _stack[^1] : null;

    /// <summary>
    /// When <see langword="true"/> (for example during DevTools Popup Freeze inspection), suppresses user-triggered
    /// light-dismissal (outside pointer clicks, backdrop clicks, and <see cref="VirtualKey.Escape"/> dismissal)
    /// so transient popups, dropdowns, menus, and tooltips remain open while inspected. Explicit programmatic
    /// <c>Close</c> / <c>CloseAll</c> / <see cref="Dispose"/> calls continue to close overlays normally.
    /// </summary>
    public bool IsPopupFreezeEnabled { get; set; }

    /// <summary>Raised whenever an overlay finishes opening.</summary>
    public event Action<OverlayEntry>? OverlayOpened;

    /// <summary>Raised whenever an overlay finishes closing.</summary>
    public event Action<OverlayEntry, OverlayDismissReason>? OverlayClosed;

    /// <summary>
    /// Opens a new overlay according to <paramref name="options"/> and optionally mounts its inner subtree
    /// via <paramref name="renderContent"/>. Rolls back all nodes and subscriptions if <paramref name="renderContent"/> throws.
    /// </summary>
    public OverlayEntry Open(OverlayOptions options, WowSlot? renderContent = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(options);
        if (!Arena.IsAlive(OverlayLayerRoot))
        {
            throw new InvalidOperationException("OverlayLayerRoot is no longer alive in NodeArena.");
        }

        var debugName = options.DebugName ?? $"{options.Kind}Overlay";
        var id = _nextEntryId++;
        int zIndex;
        if (options.ExplicitZIndex is { } explicitZ)
        {
            zIndex = explicitZ;
            if (_nextZIndex <= explicitZ)
            {
                _nextZIndex = explicitZ + _zIndexStep;
            }
        }
        else
        {
            zIndex = AllocateNextZIndex();
        }
        var backdropZIndex = options.ShowBackdrop ? zIndex - 1 : 0;
        var previousFocus = FocusManager?.FocusedNode ?? NodeId.None;

        var backdropNode = NodeId.None;
        if (options.ShowBackdrop)
        {
            backdropNode = Arena.CreateNode(ElementTag.Overlay, $"{debugName}Backdrop");
            Arena.GetVisualStyle(backdropNode).BackgroundRgba = options.BackdropColor.Packed;
            ref var backdropExt = ref LayoutStyleTable.Edit(Arena, backdropNode);
            backdropExt.Position = PositionType.Fixed;
            backdropExt.SetInset(LayoutLength.Px(0f));
            backdropExt.SetZIndex(backdropZIndex);
            Arena.AppendChild(OverlayLayerRoot, backdropNode);
        }

        var contentNode = Arena.CreateNode(ElementTag.Portal, debugName);
        Arena.SetBoundaries(contentNode, NodeBoundaryFlags.RepaintBoundary);
        ref var contentExt = ref LayoutStyleTable.Edit(Arena, contentNode);
        contentExt.Position = PositionType.Fixed;
        contentExt.SetZIndex(zIndex);
        Arena.AppendChild(OverlayLayerRoot, contentNode);

        var entry = new OverlayEntry(
            this,
            id,
            options,
            contentNode,
            backdropNode,
            zIndex,
            backdropZIndex,
            previousFocus);

        if (options.AnchorPlacement is { } placementRequest)
        {
            var anchorBox = placementRequest.AnchorRect;
            if (anchorBox.Width <= 0f && anchorBox.Height <= 0f && !options.AnchorNode.IsNone && Arena.IsAlive(options.AnchorNode))
            {
                anchorBox = OverlayPositioner.ComputeNodeViewportRect(Arena, options.AnchorNode);
            }
            var initialW = entry.MatchAnchorWidth
                ? (anchorBox.Width > 1f ? MathF.Max(entry.MinPopupWidth, anchorBox.Width) : MathF.Max(entry.MinPopupWidth, placementRequest.PopupWidth))
                : placementRequest.PopupWidth;
            var initialOffset = entry.AlignToAnchorOrigin && anchorBox.Height > 0f
                ? -anchorBox.Height
                : placementRequest.Offset;
            var normalizedRequest = placementRequest with
            {
                AnchorRect = anchorBox,
                PopupWidth = initialW,
                Offset = initialOffset
            };
            entry.NeedsAnchorReposition = anchorBox.Width <= 0f && anchorBox.Height <= 0f;
            ApplyPlacementCore(entry, normalizedRequest);
        }
        else if (options.InitialRect is { } initialRect)
        {
            ApplyFixedRectCore(entry, initialRect);
        }
        else if (options.CenterInViewport)
        {
            ref var ext = ref LayoutStyleTable.Edit(Arena, contentNode);
            ext.Position = PositionType.Fixed;
            ext.SetInset(LayoutLength.Px(0f));
            ext.AutoMargins = AutoMarginEdges.All;
            if (options.Width > 0f)
            {
                ext.Width = LayoutLength.Px(options.Width);
            }
            else
            {
                ext.HasAlignItems = true;
                ext.AlignItems = AlignItems.Center;
                entry.IsAutoHeightCentered = true;
            }
            if (options.Height > 0f)
            {
                ext.Height = LayoutLength.Px(options.Height);
            }
            else
            {
                ext.HasJustifyContent = true;
                ext.JustifyContent = JustifyContent.Center;
                if (options.Width > 0f)
                {
                    ext.HasAlignItems = true;
                    ext.AlignItems = AlignItems.Stretch;
                }
                entry.IsAutoHeightCentered = true;
            }
        }
        else if (options.Width > 0f || options.Height > 0f)
        {
            ref var ext = ref LayoutStyleTable.Edit(Arena, contentNode);
            if (options.Width > 0f)
            {
                ext.Width = LayoutLength.Px(options.Width);
            }
            if (options.Height > 0f)
            {
                ext.Height = LayoutLength.Px(options.Height);
            }
        }

        if (renderContent is not null)
        {
            var slot = new AnchorSlot(Arena, contentNode);
            var mounted = false;
            try
            {
                slot.Mount(renderContent);
                entry.Disposables.Add(slot);
                mounted = true;
            }
            finally
            {
                if (!mounted)
                {
                    entry.IsOpen = false;
                    try
                    {
                        slot.Dispose();
                    }
                    finally
                    {
                        entry.TeardownNodesAndDisposables(Arena);
                    }
                }
            }
        }

        InsertEntryByZOrder(entry);

        if (FocusManager is not null)
        {
            if (!options.InitialFocusNode.IsNone && Arena.IsFocusable(options.InitialFocusNode))
            {
                _ = FocusManager.Focus(options.InitialFocusNode);
            }
            else if (options.AutoFocusFirstTabbable)
            {
                var tabbable = FocusManager.GetTabOrder(contentNode);
                if (tabbable.Length > 0)
                {
                    _ = FocusManager.Focus(tabbable[0]);
                }
                else if (Arena.IsFocusable(contentNode))
                {
                    _ = FocusManager.Focus(contentNode);
                }
            }
        }

        OverlayOpened?.Invoke(entry);
        return entry;
    }

    /// <summary>True when at least one open anchored overlay was opened before its anchor had non-zero layout bounds.</summary>
    public bool HasPendingAnchorReposition
    {
        get
        {
            for (var i = 0; i < _stack.Count; i++)
            {
                if (_stack[i].IsOpen && _stack[i].NeedsAnchorReposition) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Repositions any open anchored overlays whose anchor had zero layout bounds when opened.
    /// </summary>
    /// <returns>Number of pending anchored overlays repositioned.</returns>
    public int SyncPendingAnchors(LayoutRect viewportRect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var updated = 0;
        for (var i = 0; i < _stack.Count; i++)
        {
            var entry = _stack[i];
            if (entry.IsOpen && entry.NeedsAnchorReposition && !entry.AnchorNode.IsNone && Arena.IsAlive(entry.AnchorNode))
            {
                var anchorBox = OverlayPositioner.ComputeNodeViewportRect(Arena, entry.AnchorNode);
                if (anchorBox.Width > 0f || anchorBox.Height > 0f)
                {
                    if (RepositionToAnchor(entry, viewportRect).HasValue)
                    {
                        updated++;
                    }
                }
            }
        }
        return updated;
    }

    /// <summary>
    /// Repositions any open anchored overlays whose anchor viewport bounds or viewport dimensions changed
    /// (for example after initial layout, ancestor scroll-container scrolling, or dynamic layout shifts).
    /// </summary>
    /// <returns>Number of anchored overlays repositioned.</returns>
    public int SyncActiveAnchors(LayoutRect viewportRect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_stack.Count == 0)
        {
            return 0;
        }

        var updated = 0;
        for (var i = 0; i < _stack.Count; i++)
        {
            var entry = _stack[i];
            if (!entry.IsOpen || entry.AnchorNode.IsNone || !Arena.IsAlive(entry.AnchorNode))
            {
                continue;
            }

            var anchorBox = OverlayPositioner.ComputeNodeViewportRect(Arena, entry.AnchorNode);
            if (anchorBox.Width <= 0f && anchorBox.Height <= 0f)
            {
                continue;
            }

            var contentBox = Arena.GetBoxModel(entry.ContentNode).BorderBox;
            var measuredWidthChanged = entry.AutoSizeWidth
                && contentBox.Width > 0f
                && (entry.AnchorPlacement is not { } pw || MathF.Abs(pw.PopupWidth - contentBox.Width) > 0.5f);
            var measuredHeightChanged = entry.AutoSizeHeight
                && contentBox.Height > 0f
                && (entry.AnchorPlacement is not { } ph || MathF.Abs(ph.PopupHeight - contentBox.Height) > 0.5f);
            var matchedWidthChanged = entry.MatchAnchorWidth
                && anchorBox.Width > 1f
                && (entry.AnchorPlacement is not { } mw || MathF.Abs(mw.PopupWidth - MathF.Max(entry.MinPopupWidth, anchorBox.Width)) > 0.5f);

            var needsUpdate = entry.NeedsAnchorReposition
                || entry.AnchorPlacement is not { } prev
                || prev.AnchorRect != anchorBox
                || (viewportRect.Width > 0f && viewportRect.Height > 0f && prev.ViewportRect != viewportRect)
                || measuredWidthChanged
                || measuredHeightChanged
                || matchedWidthChanged;

            if (needsUpdate && RepositionToAnchor(entry, viewportRect).HasValue)
            {
                updated++;
            }
        }
        return updated;
    }

    /// <summary>
    /// Convenience helper opening an anchor-positioned overlay (Dropdown, Popover, or Tooltip) aligned to
    /// <paramref name="anchorNode"/>'s live viewport rectangle via <see cref="OverlayPositioner.Compute"/>.
    /// </summary>
    public OverlayEntry OpenAnchored(
        OverlayKind kind,
        NodeId anchorNode,
        LayoutRect viewportRect,
        float popupWidth,
        float popupHeight,
        OverlayPlacement placement = OverlayPlacement.BottomLeft,
        float offset = 4f,
        float viewportPadding = 8f,
        bool autoFlip = true,
        bool autoShift = true,
        bool dismissOnClickOutside = true,
        bool dismissOnEscape = true,
        bool restoreFocusOnClose = true,
        WowSlot? renderContent = null,
        Action<OverlayEntry, OverlayDismissReason>? onClosed = null)
    {
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(Arena, anchorNode);
        var request = new OverlayPlacementRequest(
            anchorRect,
            popupWidth,
            popupHeight,
            viewportRect,
            placement,
            offset,
            viewportPadding,
            autoFlip,
            autoShift);

        var entry = Open(new OverlayOptions
        {
            Kind = kind,
            AnchorNode = anchorNode,
            AnchorPlacement = request,
            DismissOnClickOutside = dismissOnClickOutside,
            DismissOnEscape = dismissOnEscape,
            RestoreFocusOnClose = restoreFocusOnClose,
            OnClosed = onClosed
        }, renderContent);
        entry.NeedsAnchorReposition = anchorRect.Width <= 0f && anchorRect.Height <= 0f;
        return entry;
    }

    /// <summary>
    /// Closes <paramref name="entry"/>, tears down its nodes and disposables, restores saved focus if applicable,
    /// and invokes dismissal/closed callbacks.
    /// </summary>
    /// <returns><see langword="true"/> if <paramref name="entry"/> was open and closed; <see langword="false"/> otherwise.</returns>
    public bool Close(OverlayEntry entry, OverlayDismissReason reason = OverlayDismissReason.Programmatic)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Owner, this) || !entry.IsOpen)
        {
            return false;
        }

        var idx = _stack.IndexOf(entry);
        if (idx < 0)
        {
            return false;
        }

        var currentFocus = FocusManager?.FocusedNode ?? NodeId.None;
        var shouldRestoreFocus = FocusManager is not null
            && entry.RestoreFocusOnClose
            && !entry.PreviousFocusedNode.IsNone
            && (currentFocus.IsNone || IsDescendantOrSelf(Arena, currentFocus, entry.ContentNode));

        // If an upper overlay saved a PreviousFocusedNode inside the overlay being closed out-of-order,
        // transfer our PreviousFocusedNode upward so focus restoration still returns to a live node.
        for (var i = idx + 1; i < _stack.Count; i++)
        {
            var upper = _stack[i];
            if (!upper.PreviousFocusedNode.IsNone && IsDescendantOrSelf(Arena, upper.PreviousFocusedNode, entry.ContentNode))
            {
                upper.PreviousFocusedNode = entry.PreviousFocusedNode;
            }
        }

        _stack.RemoveAt(idx);
        entry.IsOpen = false;

        List<Exception>? exceptions = null;

        try
        {
            entry.OnDismissing?.Invoke(entry, reason);
        }
        catch (Exception ex)
        {
            exceptions ??= [with(1)];
            exceptions.Add(ex);
        }

        try
        {
            entry.TeardownNodesAndDisposables(Arena);
        }
        catch (Exception ex)
        {
            exceptions ??= [with(1)];
            exceptions.Add(ex);
        }

        if (shouldRestoreFocus && Arena.IsFocusable(entry.PreviousFocusedNode))
        {
            try
            {
                _ = FocusManager!.Focus(entry.PreviousFocusedNode);
            }
            catch (Exception ex)
            {
                exceptions ??= [with(1)];
                exceptions.Add(ex);
            }
        }

        try
        {
            entry.OnClosed?.Invoke(entry, reason);
        }
        catch (Exception ex)
        {
            exceptions ??= [with(1)];
            exceptions.Add(ex);
        }

        try
        {
            OverlayClosed?.Invoke(entry, reason);
        }
        catch (Exception ex)
        {
            exceptions ??= [with(1)];
            exceptions.Add(ex);
        }

        ThrowCollectedExceptions(exceptions);
        return true;
    }

    /// <summary>Closes the topmost open overlay if any.</summary>
    public bool CloseTopmost(OverlayDismissReason reason = OverlayDismissReason.Programmatic)
        => _stack.Count > 0 && Close(_stack[^1], reason);

    /// <summary>
    /// Closes all currently open overlays in LIFO (top-to-bottom) order.
    /// Continues tearing down every remaining overlay even if an individual callback throws,
    /// rethrowing collected exceptions after full cleanup.
    /// </summary>
    public void CloseAll(OverlayDismissReason reason = OverlayDismissReason.Programmatic)
    {
        List<Exception>? exceptions = null;
        while (_stack.Count > 0)
        {
            try
            {
                _ = Close(_stack[^1], reason);
            }
            catch (Exception ex)
            {
                exceptions ??= [with(1)];
                if (ex is AggregateException agg)
                {
                    exceptions.AddRange(agg.InnerExceptions);
                }
                else
                {
                    exceptions.Add(ex);
                }
            }
        }

        ThrowCollectedExceptions(exceptions);
    }

    /// <summary>Promotes <paramref name="entry"/> to the top of the overlay stack with a fresh ascending <c>z-index</c>.</summary>
    public bool BringToFront(OverlayEntry entry)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Owner, this) || !entry.IsOpen)
        {
            return false;
        }

        var idx = _stack.IndexOf(entry);
        if (idx < 0)
        {
            return false;
        }

        var topExistingZ = _stack.Count > 0 ? _stack[^1].ZIndex : 0;
        if (_nextZIndex <= topExistingZ)
        {
            _nextZIndex = topExistingZ + _zIndexStep;
        }
        var nextZ = AllocateNextZIndex();
        entry.ZIndex = nextZ;
        if (Arena.IsAlive(entry.ContentNode))
        {
            LayoutStyleTable.Edit(Arena, entry.ContentNode).SetZIndex(nextZ);
        }

        if (entry.ShowBackdrop && !entry.BackdropNode.IsNone && Arena.IsAlive(entry.BackdropNode))
        {
            entry.BackdropZIndex = nextZ - 1;
            LayoutStyleTable.Edit(Arena, entry.BackdropNode).SetZIndex(nextZ - 1);
        }

        _stack.RemoveAt(idx);
        _stack.Add(entry);
        return true;
    }

    /// <summary>
    /// Evaluates a viewport-coordinate pointer-down press against the overlay stack from topmost downward and returns
    /// an unambiguous <see cref="OverlayPointerOutcome"/> (<see cref="OverlayPointerOutcome.ContentHit"/>,
    /// <see cref="OverlayPointerOutcome.Dismissed"/>, <see cref="OverlayPointerOutcome.Blocked"/>, or
    /// <see cref="OverlayPointerOutcome.PassThrough"/>).
    /// </summary>
    public OverlayPointerOutcome ProcessPointerDown(float x, float y)
        => ProcessPointerDown(x, y, out _);

    /// <summary>
    /// Evaluates a viewport-coordinate pointer-down press against the overlay stack from topmost downward, returning
    /// the <see cref="OverlayPointerOutcome"/> and the overlay entry that was hit, dismissed, or blocked (if any).
    /// </summary>
    public OverlayPointerOutcome ProcessPointerDown(float x, float y, out OverlayEntry? affectedEntry)
    {
        affectedEntry = null;
        if (_disposed || _stack.Count == 0)
        {
            return OverlayPointerOutcome.PassThrough;
        }

        for (var i = _stack.Count - 1; i >= 0; i--)
        {
            var entry = _stack[i];
            if (!entry.IsOpen || !Arena.IsAlive(entry.ContentNode))
            {
                continue;
            }

            if (IsPointInsideOverlay(entry, x, y)
                || (entry.AllowAnchorPointerEvents && IsPointInsideNodeViewport(entry.AnchorNode, x, y)))
            {
                affectedEntry = entry;
                return OverlayPointerOutcome.ContentHit;
            }

            if (!IsPopupFreezeEnabled && entry.DismissOnClickOutside)
            {
                affectedEntry = entry;
                var reason = entry.ShowBackdrop
                    ? OverlayDismissReason.BackdropClick
                    : OverlayDismissReason.ClickOutside;
                _ = Close(entry, reason);
                return OverlayPointerOutcome.Dismissed;
            }

            if (entry.ShowBackdrop || entry.BlockUnderlyingPointerEvents)
            {
                affectedEntry = entry;
                return OverlayPointerOutcome.Blocked;
            }
        }

        return OverlayPointerOutcome.PassThrough;
    }

    /// <summary>
    /// Routes a viewport-coordinate pointer-down event through the overlay stack from topmost downward.
    /// Returns <see langword="true"/> ONLY when the pointer press was swallowed by the overlay layer
    /// (<see cref="OverlayPointerOutcome.Dismissed"/> or <see cref="OverlayPointerOutcome.Blocked"/>) so it must not
    /// be dispatched further. Returns <see langword="false"/> for <see cref="OverlayPointerOutcome.ContentHit"/>
    /// (allowing the host event loop to dispatch the click normally into the hit overlay's controls) and
    /// <see cref="OverlayPointerOutcome.PassThrough"/>.
    /// </summary>
    public bool HandlePointerDown(float x, float y)
    {
        var outcome = ProcessPointerDown(x, y);
        return outcome is OverlayPointerOutcome.Dismissed or OverlayPointerOutcome.Blocked;
    }

    /// <summary>
    /// Routes a key-down press through the overlay stack. When <paramref name="key"/> is <see cref="VirtualKey.Escape"/>
    /// (with no modifiers), dismisses ONLY the topmost Escape-dismissible overlay (stopping at any blocking backdrop).
    /// </summary>
    /// <returns><see langword="true"/> if an overlay was dismissed.</returns>
    public bool HandleKeyDown(VirtualKey key, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed || IsPopupFreezeEnabled || _stack.Count == 0 || key != VirtualKey.Escape || modifiers != KeyModifiers.None)
        {
            return false;
        }

        for (var i = _stack.Count - 1; i >= 0; i--)
        {
            var entry = _stack[i];
            if (!entry.IsOpen)
            {
                continue;
            }

            if (entry.DismissOnEscape)
            {
                _ = Close(entry, OverlayDismissReason.EscapeKey);
                return true;
            }

            if (entry.ShowBackdrop || entry.BlockUnderlyingPointerEvents)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Routes a <see cref="RoutedEvent"/> keyboard event through the overlay stack, preventing default and stopping
    /// propagation when <see cref="VirtualKey.Escape"/> dismisses an overlay.
    /// </summary>
    public bool HandleKeyDown(RoutedEvent keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);
        if (keyEvent.IsDefaultPrevented)
        {
            return false;
        }

        if (HandleKeyDown((VirtualKey)keyEvent.KeyCode, keyEvent.Modifiers))
        {
            keyEvent.PreventDefault();
            keyEvent.StopPropagation();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Repositions an open overlay using an explicit <see cref="OverlayPlacementRequest"/> evaluated through
    /// <see cref="OverlayPositioner.Compute"/>.
    /// </summary>
    public OverlayPlacementResult Reposition(OverlayEntry entry, OverlayPlacementRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Owner, this))
        {
            throw new ArgumentException("OverlayEntry does not belong to this PortalOverlayManager.", nameof(entry));
        }
        if (!entry.IsOpen || !Arena.IsAlive(entry.ContentNode))
        {
            throw new InvalidOperationException("Cannot reposition a closed or destroyed overlay entry.");
        }

        return ApplyPlacementCore(entry, request);
    }

    /// <summary>
    /// Recomputes and applies the viewport placement of an anchored overlay against <paramref name="entry"/>'s
    /// live <see cref="OverlayEntry.AnchorNode"/> bounds (accounting for ancestor scroll offsets).
    /// </summary>
    public OverlayPlacementResult? RepositionToAnchor(
        OverlayEntry entry,
        LayoutRect viewportRect,
        OverlayPlacement? placement = null,
        float? popupWidth = null,
        float? popupHeight = null,
        float? offset = null,
        float? viewportPadding = null,
        bool? autoFlip = null,
        bool? autoShift = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Owner, this) || !entry.IsOpen || !Arena.IsAlive(entry.ContentNode) || entry.AnchorNode.IsNone || !Arena.IsAlive(entry.AnchorNode))
        {
            return null;
        }

        var prev = entry.AnchorPlacement;
        var contentBox = Arena.GetBoxModel(entry.ContentNode).BorderBox;
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(Arena, entry.AnchorNode);
        if (anchorRect.Width > 0f || anchorRect.Height > 0f)
        {
            entry.NeedsAnchorReposition = false;
        }

        float resolvedW;
        if (popupWidth.HasValue)
        {
            resolvedW = popupWidth.Value;
        }
        else if (entry.MatchAnchorWidth)
        {
            resolvedW = anchorRect.Width > 1f
                ? MathF.Max(entry.MinPopupWidth, anchorRect.Width)
                : MathF.Max(entry.MinPopupWidth, prev?.PopupWidth ?? contentBox.Width);
        }
        else if (entry.AutoSizeWidth)
        {
            resolvedW = contentBox.Width > 0f ? contentBox.Width : (prev?.PopupWidth ?? 0f);
        }
        else
        {
            resolvedW = prev is { PopupWidth: > 0f } ? prev.Value.PopupWidth : contentBox.Width;
        }

        float resolvedH;
        if (popupHeight.HasValue)
        {
            resolvedH = popupHeight.Value;
        }
        else if (entry.AutoSizeHeight)
        {
            resolvedH = contentBox.Height > 0f ? contentBox.Height : (prev?.PopupHeight ?? 0f);
        }
        else
        {
            resolvedH = prev is { PopupHeight: > 0f } ? prev.Value.PopupHeight : contentBox.Height;
        }

        var resolvedOffset = offset
            ?? (entry.AlignToAnchorOrigin && anchorRect.Height > 0f ? -anchorRect.Height : (prev?.Offset ?? 4f));

        var request = new OverlayPlacementRequest(
            AnchorRect: anchorRect,
            PopupWidth: resolvedW,
            PopupHeight: resolvedH,
            ViewportRect: viewportRect,
            Placement: placement ?? prev?.Placement ?? OverlayPlacement.BottomLeft,
            Offset: resolvedOffset,
            ViewportPadding: viewportPadding ?? prev?.ViewportPadding ?? 8f,
            AutoFlip: autoFlip ?? prev?.AutoFlip ?? true,
            AutoShift: autoShift ?? prev?.AutoShift ?? true,
            ArrowSize: prev?.ArrowSize ?? 0f,
            ArrowPadding: prev?.ArrowPadding ?? 8f);

        return ApplyPlacementCore(entry, request);
    }

    /// <summary>
    /// Repositions all currently open overlays that have a live <see cref="OverlayEntry.AnchorNode"/> (e.g. on viewport resize or scroll).
    /// </summary>
    /// <returns>Number of overlays repositioned.</returns>
    public int RepositionAll(LayoutRect viewportRect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var updated = 0;
        for (var i = 0; i < _stack.Count; i++)
        {
            var entry = _stack[i];
            if (entry.IsOpen && !entry.AnchorNode.IsNone && Arena.IsAlive(entry.AnchorNode))
            {
                if (RepositionToAnchor(entry, viewportRect).HasValue)
                {
                    updated++;
                }
            }
        }
        return updated;
    }

    /// <summary>Sets an explicit fixed viewport rectangle on <paramref name="entry"/>'s content node.</summary>
    public void SetOverlayRect(OverlayEntry entry, LayoutRect rect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry.Owner, this))
        {
            throw new ArgumentException("OverlayEntry does not belong to this PortalOverlayManager.", nameof(entry));
        }
        if (!entry.IsOpen || !Arena.IsAlive(entry.ContentNode))
        {
            throw new InvalidOperationException("Cannot position a closed or destroyed overlay entry.");
        }

        ApplyFixedRectCore(entry, rect);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (AmbientManagers.TryGetValue(Arena, out var current) && ReferenceEquals(current, this))
        {
            AmbientManagers.Remove(Arena);
        }
        CloseAll(OverlayDismissReason.OverlayLayerDisposed);
    }

    private int AllocateNextZIndex()
    {
        var allocated = _nextZIndex;
        _nextZIndex += _zIndexStep;
        return allocated;
    }

    private void InsertEntryByZOrder(OverlayEntry entry)
    {
        var insertAt = _stack.Count;
        while (insertAt > 0 && _stack[insertAt - 1].ZIndex > entry.ZIndex)
        {
            insertAt--;
        }
        _stack.Insert(insertAt, entry);
    }

    private OverlayPlacementResult ApplyPlacementCore(OverlayEntry entry, OverlayPlacementRequest request)
    {
        var result = OverlayPositioner.Compute(request);
        entry.AnchorPlacement = request;
        entry.PlacementResult = result;
        ApplyFixedRectCore(entry, result.PopupRect);
        if (entry.Kind == OverlayKind.Tooltip)
        {
            ApplyAnchorFacingAlignment(entry.ContentNode, result.ResolvedPlacement);
        }
        return result;
    }

    private void ApplyAnchorFacingAlignment(NodeId contentNode, OverlayPlacement resolvedPlacement)
    {
        // ElementTag.Portal defaults to column flex direction (IsRow == false):
        // JustifyContent controls the vertical main axis; AlignItems controls the horizontal cross axis.
        var justify = resolvedPlacement switch
        {
            OverlayPlacement.Left or OverlayPlacement.Right => JustifyContent.Center,
            OverlayPlacement.TopLeft or OverlayPlacement.Top or OverlayPlacement.TopRight
                or OverlayPlacement.LeftBottom or OverlayPlacement.RightBottom => JustifyContent.End,
            _ => JustifyContent.Start
        };

        var align = resolvedPlacement switch
        {
            OverlayPlacement.Top or OverlayPlacement.Bottom => AlignItems.Center,
            OverlayPlacement.TopRight or OverlayPlacement.BottomRight
                or OverlayPlacement.LeftTop or OverlayPlacement.Left or OverlayPlacement.LeftBottom => AlignItems.End,
            _ => AlignItems.Start
        };

        ref var ext = ref LayoutStyleTable.Edit(Arena, contentNode);
        ext.HasJustifyContent = true;
        ext.JustifyContent = justify;
        ext.HasAlignItems = true;
        ext.AlignItems = align;
    }

    private void ApplyFixedRectCore(OverlayEntry entry, LayoutRect rect)
    {
        entry.AssignedRect = rect;
        ref var ext = ref LayoutStyleTable.Edit(Arena, entry.ContentNode);
        ext.Position = PositionType.Fixed;
        ext.InsetLeft = LayoutLength.Px(rect.X);
        ext.InsetTop = LayoutLength.Px(rect.Y);
        ext.InsetRight = LayoutLength.Auto;
        ext.InsetBottom = LayoutLength.Auto;
        ext.AutoMargins = AutoMarginEdges.None;
        if (entry.AutoSizeWidth)
        {
            ext.Width = LayoutLength.Auto;
        }
        else if (rect.Width > 0f)
        {
            ext.Width = LayoutLength.Px(rect.Width);
        }

        if (entry.AutoSizeHeight)
        {
            ext.Height = LayoutLength.Auto;
        }
        else if (rect.Height > 0f)
        {
            ext.Height = LayoutLength.Px(rect.Height);
        }
    }

    private bool IsPointInsideNodeViewport(NodeId node, float x, float y)
    {
        if (node.IsNone || !Arena.IsAlive(node))
        {
            return false;
        }
        var rect = OverlayPositioner.ComputeNodeViewportRect(Arena, node);
        return (rect.Width > 0f || rect.Height > 0f) && rect.Contains(x, y);
    }

    private bool IsPointInsideOverlay(OverlayEntry entry, float x, float y)
    {
        if (entry.IsAutoHeightCentered)
        {
            var child = Arena.GetTopology(entry.ContentNode).FirstChild;
            while (!child.IsNone)
            {
                if (Arena.IsAlive(child))
                {
                    ref var childBox = ref Arena.GetBoxModel(child);
                    if ((childBox.BorderBox.Width > 0f || childBox.BorderBox.Height > 0f)
                        && HasNoVisualTransform(Arena, child)
                        && childBox.BorderBox.Contains(x, y))
                    {
                        return true;
                    }
                    if (!LayoutStacking.HitTest(Arena, child, x, y).IsNone)
                    {
                        return true;
                    }
                }
                child = Arena.GetTopology(child).NextSibling;
            }
            return false;
        }

        ref var box = ref Arena.GetBoxModel(entry.ContentNode);
        if (box.BorderBox.Width > 0f || box.BorderBox.Height > 0f)
        {
            if (HasNoVisualTransform(Arena, entry.ContentNode) && box.BorderBox.Contains(x, y))
            {
                return true;
            }
            return !LayoutStacking.HitTest(Arena, entry.ContentNode, x, y).IsNone;
        }

        return entry.AssignedRect is { } assigned && assigned.Contains(x, y);
    }

    private static bool HasNoVisualTransform(NodeArena arena, NodeId node)
    {
        ref var vis = ref arena.GetVisualStyle(node);
        if (vis.TranslateX != 0f || vis.TranslateY != 0f)
        {
            return false;
        }
        if (StyleResolver.TryGetCompositorTransform(arena, node, out var tr) && !tr.IsIdentity)
        {
            return false;
        }
        return true;
    }

    private static bool IsDescendantOrSelf(NodeArena arena, NodeId candidate, NodeId ancestor)
    {
        if (candidate.IsNone || ancestor.IsNone || !arena.IsAlive(candidate) || !arena.IsAlive(ancestor))
        {
            return false;
        }

        var current = candidate;
        while (!current.IsNone && arena.IsAlive(current))
        {
            if (current == ancestor)
            {
                return true;
            }
            current = arena.GetTopology(current).Parent;
        }

        return false;
    }

    private static void ThrowCollectedExceptions(List<Exception>? exceptions)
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
