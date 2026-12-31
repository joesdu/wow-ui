using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Zero-reflection controller that hoists a component's conditionally rendered popup subtree into
/// <see cref="PortalOverlayManager"/> (<c>position: fixed</c>, ascending <c>z-index</c>) so dropdowns and pickers
/// float above surrounding cards and containers without clipping or enlarging ancestor layouts.
/// </summary>
internal sealed class ArcPopupPortalHost(string debugName) : IDisposable
{
    private readonly string _debugName = debugName;
    private NodeArena? _arena;
    private NodeId _componentRoot = NodeId.None;
    private PortalOverlayManager? _explicitManager;
    private PortalOverlayManager? _ownedManager;
    private PortalOverlayManager? _activeManager;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _activeEntry;
    private NodeId _hostedPopupNode = NodeId.None;
    private IDisposable? _themeScopeHandle;
    private Func<bool>? _isOpen;
    private Func<bool>? _isBlocked;
    private Func<NodeId>? _getPopupNode;
    private Func<NodeId>? _getAnchorNode;
    private Func<LayoutRect>? _getViewportRect;
    private Action<NodeArena, NodeId>? _refreshPopup;
    private Action? _onDismissed;
    private bool _closingProgrammatically;

    public OverlayKind Kind { get; init; } = OverlayKind.Dropdown;
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomLeft;
    public float Offset { get; init; } = 4f;
    public float EstimatedWidth { get; init; } = 240f;
    public float EstimatedHeight { get; init; } = 240f;
    public bool AutoSizeWidth { get; init; } = true;
    public bool AutoSizeHeight { get; init; } = true;
    public bool MatchAnchorWidth { get; init; }
    public float MinPopupWidth { get; init; } = 180f;
    public bool AllowAnchorPointerEvents { get; init; }
    public bool AlignToAnchorOrigin { get; init; }
    public bool AutoFlip { get; init; } = true;
    public bool AutoShift { get; init; } = true;
    public bool DismissOnClickOutside { get; init; } = true;
    public bool DismissOnEscape { get; init; } = true;
    public bool RestoreFocusOnClose { get; init; } = true;
    public bool CenterInViewportModal { get; set; }
    public float ModalWidth { get; set; } = 560f;
    public ColorRgba BackdropColor { get; set; }
    public bool MaskClosable { get; set; } = true;

    private bool _activeIsCenteredModal;

    public OverlayEntry? ActiveOverlay => _activeEntry;
    public NodeId HostedPopupNode => _hostedPopupNode;

    public PortalOverlayManager? ExplicitManager
    {
        get => _explicitManager;
        set
        {
            if (ReferenceEquals(_explicitManager, value))
            {
                return;
            }
            _explicitManager = value;
            if (_arena is { } arena && value is not null)
            {
                CloseOverlayProgrammatically();
                DestroyOwnedManager(arena);
                SyncNow();
            }
        }
    }

    public void Attach(
        NodeArena arena,
        NodeId componentRoot,
        ref DisposableBag disposables,
        Func<bool> isOpen,
        Func<NodeId> getPopupNode,
        Func<NodeId> getAnchorNode,
        Func<LayoutRect> getViewportRect,
        Action<NodeArena, NodeId> refreshPopup,
        Action onDismissed,
        Func<bool>? isBlocked = null)
    {
        _arena = arena;
        _componentRoot = componentRoot;
        _isOpen = isOpen;
        _isBlocked = isBlocked;
        _getPopupNode = getPopupNode;
        _getAnchorNode = getAnchorNode;
        _getViewportRect = getViewportRect;
        _refreshPopup = refreshPopup;
        _onDismissed = onDismissed;

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var requestedOpen = isOpen();
            var blocked = isBlocked?.Invoke() ?? false;
            var open = requestedOpen && !blocked;
            var popup = getPopupNode();
            if (!arena.IsAlive(componentRoot))
            {
                return;
            }

            _ = ReactiveScheduler.RunUntracked(() =>
            {
                SyncCore(arena, open, requestedOpen && blocked, popup, getAnchorNode(), getViewportRect(), refreshPopup, onDismissed);
                return 0;
            });
        }, scheduler));

        disposables.Add(this);
    }

    public void Dispose() => TearDown();

    public void SyncNow()
    {
        if (_arena is not { } arena
            || _componentRoot.IsNone
            || !arena.IsAlive(_componentRoot)
            || _isOpen is null
            || _getPopupNode is null
            || _getAnchorNode is null
            || _getViewportRect is null
            || _refreshPopup is null
            || _onDismissed is null)
        {
            return;
        }

        var requestedOpen = _isOpen();
        var blocked = _isBlocked?.Invoke() ?? false;
        SyncCore(arena, requestedOpen && !blocked, requestedOpen && blocked, _getPopupNode(), _getAnchorNode(), _getViewportRect(), _refreshPopup, _onDismissed);
    }

    public void RefreshTheme(NodeArena arena, Action<NodeArena, NodeId> applyPopupTheme)
    {
        if (_isOpen is not null && _isBlocked is not null && _isOpen() && _isBlocked())
        {
            SyncNow();
            return;
        }
        if (!_hostedPopupNode.IsNone && arena.IsAlive(_hostedPopupNode))
        {
            applyPopupTheme(arena, _hostedPopupNode);
        }
    }

    public void CloseOverlayProgrammatically()
    {
        var entry = _activeEntry;
        _activeEntry = null;
        _activeManager = null;
        if (_arena is { } arena && entry is not null)
        {
            DetachHostedPopup(arena, entry.ContentNode);
        }
        _hostedPopupNode = NodeId.None;
        _themeScopeHandle?.Dispose();
        _themeScopeHandle = null;

        if (entry is { IsOpen: true })
        {
            _closingProgrammatically = true;
            try
            {
                _ = entry.Close(OverlayDismissReason.Programmatic);
            }
            finally
            {
                _closingProgrammatically = false;
            }
        }
    }

    private void SyncCore(
        NodeArena arena,
        bool open,
        bool forceDismiss,
        NodeId popupNode,
        NodeId anchorNode,
        LayoutRect viewportRect,
        Action<NodeArena, NodeId> refreshPopup,
        Action onDismissed)
    {
        if (!open || popupNode.IsNone || !arena.IsAlive(popupNode))
        {
            CloseOverlayProgrammatically();
            if (forceDismiss)
            {
                onDismissed();
            }
            return;
        }

        var manager = ResolveManager(arena);
        var effectiveAnchor = !anchorNode.IsNone && arena.IsAlive(anchorNode) ? anchorNode : _componentRoot;

        if (_activeEntry is { IsOpen: true } existing
            && ReferenceEquals(_activeManager, manager)
            && _activeIsCenteredModal == CenterInViewportModal)
        {
            if (_hostedPopupNode != popupNode)
            {
                DetachHostedPopup(arena, existing.ContentNode);
                AttachPopupToOverlay(arena, existing, popupNode, refreshPopup);
            }
            else if (arena.GetTopology(popupNode).Parent != existing.ContentNode)
            {
                AttachPopupToOverlay(arena, existing, popupNode, refreshPopup);
            }

            if (!CenterInViewportModal)
            {
                if (existing.AnchorNode != effectiveAnchor)
                {
                    existing.AnchorNode = effectiveAnchor;
                }

                _ = manager.RepositionToAnchor(existing, viewportRect, placement: Placement);
            }
            return;
        }

        CloseOverlayProgrammatically();
        _activeIsCenteredModal = CenterInViewportModal;

        OverlayEntry entry;
        if (CenterInViewportModal)
        {
            entry = manager.Open(new OverlayOptions
            {
                Kind = OverlayKind.Modal,
                DebugName = _debugName,
                ShowBackdrop = true,
                BackdropColor = BackdropColor,
                BlockUnderlyingPointerEvents = true,
                CenterInViewport = true,
                Width = ModalWidth > 0f ? ModalWidth : 560f,
                DismissOnClickOutside = MaskClosable,
                DismissOnEscape = DismissOnEscape,
                RestoreFocusOnClose = RestoreFocusOnClose,
                OnDismissing = (dismissingEntry, _) =>
                {
                    DetachHostedPopup(arena, dismissingEntry.ContentNode);
                    _themeScopeHandle?.Dispose();
                    _themeScopeHandle = null;
                },
                OnClosed = (closedEntry, reason) =>
                {
                    if (ReferenceEquals(_activeEntry, closedEntry))
                    {
                        _activeEntry = null;
                        _activeManager = null;
                        _hostedPopupNode = NodeId.None;
                    }
                    _themeScopeHandle?.Dispose();
                    _themeScopeHandle = null;
                    if (!_closingProgrammatically && reason != OverlayDismissReason.OverlayLayerDisposed)
                    {
                        onDismissed();
                    }
                }
            });
        }
        else
        {
            var anchorRect = OverlayPositioner.ComputeNodeViewportRect(arena, effectiveAnchor);
            var initialWidth = MatchAnchorWidth
                ? (anchorRect.Width > 1f ? MathF.Max(MinPopupWidth, anchorRect.Width) : MathF.Max(MinPopupWidth, EstimatedWidth))
                : EstimatedWidth;
            var initialOffset = AlignToAnchorOrigin && anchorRect.Height > 0f ? -anchorRect.Height : Offset;

            var request = new OverlayPlacementRequest(
                AnchorRect: anchorRect,
                PopupWidth: initialWidth,
                PopupHeight: EstimatedHeight,
                ViewportRect: viewportRect,
                Placement: Placement,
                Offset: initialOffset,
                ViewportPadding: 8f,
                AutoFlip: AutoFlip,
                AutoShift: AutoShift);

            entry = manager.Open(new OverlayOptions
            {
                Kind = Kind,
                DebugName = _debugName,
                AnchorNode = effectiveAnchor,
                AnchorPlacement = request,
                AutoSizeWidth = AutoSizeWidth && !MatchAnchorWidth,
                AutoSizeHeight = AutoSizeHeight,
                MatchAnchorWidth = MatchAnchorWidth,
                MinPopupWidth = MinPopupWidth,
                AllowAnchorPointerEvents = AllowAnchorPointerEvents,
                AlignToAnchorOrigin = AlignToAnchorOrigin,
                DismissOnClickOutside = DismissOnClickOutside,
                DismissOnEscape = DismissOnEscape,
                RestoreFocusOnClose = RestoreFocusOnClose,
                OnDismissing = (dismissingEntry, _) =>
                {
                    DetachHostedPopup(arena, dismissingEntry.ContentNode);
                    _themeScopeHandle?.Dispose();
                    _themeScopeHandle = null;
                },
                OnClosed = (closedEntry, reason) =>
                {
                    if (ReferenceEquals(_activeEntry, closedEntry))
                    {
                        _activeEntry = null;
                        _activeManager = null;
                        _hostedPopupNode = NodeId.None;
                    }
                    _themeScopeHandle?.Dispose();
                    _themeScopeHandle = null;
                    if (!_closingProgrammatically && reason != OverlayDismissReason.OverlayLayerDisposed)
                    {
                        onDismissed();
                    }
                }
            });
        }

        _activeEntry = entry;
        _activeManager = manager;
        if (ArcThemeContext.TryGetForNode(arena, _componentRoot) is { } scopedTheme)
        {
            _themeScopeHandle = ArcThemeContext.RegisterSubtreeScope(arena, entry.ContentNode, scopedTheme);
        }

        AttachPopupToOverlay(arena, entry, popupNode, refreshPopup);
    }

    private void AttachPopupToOverlay(
        NodeArena arena,
        OverlayEntry entry,
        NodeId popupNode,
        Action<NodeArena, NodeId> refreshPopup)
    {
        if (arena.GetTopology(popupNode).Parent != entry.ContentNode)
        {
            arena.DetachFromParent(popupNode);
            arena.AppendChild(entry.ContentNode, popupNode);
        }
        _hostedPopupNode = popupNode;
        refreshPopup(arena, popupNode);
        arena.MarkDirty(entry.ContentNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void DetachHostedPopup(NodeArena arena, NodeId contentNode)
    {
        if (!_hostedPopupNode.IsNone
            && arena.IsAlive(_hostedPopupNode)
            && arena.GetTopology(_hostedPopupNode).Parent == contentNode)
        {
            arena.DetachFromParent(_hostedPopupNode);
        }
    }

    private PortalOverlayManager ResolveManager(NodeArena arena)
    {
        if (_explicitManager is not null)
        {
            return _explicitManager;
        }
        if (PortalOverlayManager.TryGetForArena(arena) is { } ambient)
        {
            return ambient;
        }
        if (_ownedManager is not null && !_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
        {
            return _ownedManager;
        }

        _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, $"{_debugName}OwnedPortal");
        if (!_componentRoot.IsNone && arena.IsAlive(_componentRoot))
        {
            arena.AppendChild(_componentRoot, _ownedPortalRoot);
        }
        _ownedManager = new PortalOverlayManager(arena, _ownedPortalRoot);
        return _ownedManager;
    }

    private void DestroyOwnedManager(NodeArena arena)
    {
        if (_ownedManager is not null)
        {
            _ownedManager.Dispose();
            _ownedManager = null;
        }
        if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
        {
            arena.DestroySubtree(_ownedPortalRoot);
        }
        _ownedPortalRoot = NodeId.None;
    }

    private void TearDown()
    {
        CloseOverlayProgrammatically();
        if (_arena is { } arena)
        {
            DestroyOwnedManager(arena);
        }
        else
        {
            _ownedManager?.Dispose();
            _ownedManager = null;
            _ownedPortalRoot = NodeId.None;
        }

        _arena = null;
        _componentRoot = NodeId.None;
        _isOpen = null;
        _isBlocked = null;
        _getPopupNode = null;
        _getAnchorNode = null;
        _getViewportRect = null;
        _refreshPopup = null;
        _onDismissed = null;
    }
}
