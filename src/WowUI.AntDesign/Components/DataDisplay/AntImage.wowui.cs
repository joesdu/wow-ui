using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Image (<c>AntImage.wowui</c> + <c>AntImage.wowui.cs</c>)
/// with full-screen interactive preview lightbox supporting zoom, 90-degree rotation, horizontal/vertical flip, and Esc close.
/// </summary>
public partial class AntImage
{
    private NodeId _imageNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _previewEntry;
    private NodeId _previewMetaNode = NodeId.None;
    private float _previewScale = 1f;
    private float _previewRotateDeg;
    private bool _flipX;
    private bool _flipY;

    /// <summary>Optional external <see cref="PortalOverlayManager"/> for the preview lightbox.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _overlayManager;
        set
        {
            if (ReferenceEquals(_overlayManager, value)) return;
            _overlayManager = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                ClosePreview();
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Underlying <see cref="ElementTag.Image"/> node for binding decoded GPU textures.</summary>
    public NodeId ImageNode => _imageNode;

    /// <summary>True while the preview lightbox overlay is open.</summary>
    public bool IsPreviewOpen => _previewEntry is not null;

    /// <summary>Current zoom factor in the preview lightbox (<c>0.5..5.0</c>).</summary>
    public float PreviewScale => _previewScale;

    /// <summary>Current clockwise rotation angle (degrees) in the preview lightbox.</summary>
    public float PreviewRotateDeg => _previewRotateDeg;

    /// <summary>Current horizontal/vertical flip flags in preview mode.</summary>
    public bool PreviewFlipX => _flipX;
    public bool PreviewFlipY => _flipY;

    private string? DisplayCaption => !string.IsNullOrEmpty(Alt) ? Alt : Src;

    /// <summary>Opens the full-screen preview modal programmatically.</summary>
    public void OpenPreview()
    {
        if (!Preview || _previewEntry is not null || MountedArena is not { } arena || _activeOverlays is null) return;
        _previewScale = 1f;
        _previewRotateDeg = 0f;
        _flipX = false;
        _flipY = false;

        var clsWrap = CssAtomRegistry.Intern("ant-image-preview-wrap");
        var clsStage = CssAtomRegistry.Intern("ant-image-preview-stage");
        var clsCard = CssAtomRegistry.Intern("ant-image-preview-card");
        var clsLabel = CssAtomRegistry.Intern("ant-image-preview-label");
        var clsMeta = CssAtomRegistry.Intern("ant-image-preview-meta");
        var clsToolbar = CssAtomRegistry.Intern("ant-image-preview-toolbar");
        var clsBtn = CssAtomRegistry.Intern("ant-image-preview-btn");

        const float modalW = 720f;
        const float modalH = 480f;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            CenterInViewport = true,
            Width = modalW,
            Height = modalH,
            OnClosed = (_, _) => { _previewEntry = null; _previewMetaNode = NodeId.None; }
        };

        _previewEntry = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var wrap = c.CreateElement(ElementTag.Div, "ant-image-preview-wrap");
            StyleResolver.SetNodeScope(arena, wrap, StyleKey.ScopeId);
            arena.ToggleClass(wrap, clsWrap, true);
            ref var wrapExt = ref LayoutStyleTable.Edit(arena, wrap);
            wrapExt.Width = LayoutLength.Px(modalW);
            wrapExt.Height = LayoutLength.Px(modalH);
            c.AttachChild(host, wrap, before);

            var stage = c.CreateElement(ElementTag.Div, "ant-image-preview-stage");
            StyleResolver.SetNodeScope(arena, stage, StyleKey.ScopeId);
            arena.ToggleClass(stage, clsStage, true);
            arena.AppendChild(wrap, stage);

            var card = c.CreateElement(ElementTag.Div, "ant-image-preview-card");
            StyleResolver.SetNodeScope(arena, card, StyleKey.ScopeId);
            arena.ToggleClass(card, clsCard, true);
            arena.AppendChild(stage, card);
            _previewCardNode = card;
            ApplyPreviewTransform(arena, card);

            c.MountChild(new AntIcon { Name = AntIconName.Picture, Size = 42f, Color = ColorRgba.FromHex("#FFFFFF") }, card, ref d);
            var labelNode = c.CreateText(card, DisplayCaption ?? "Image Preview", "ant-image-preview-label");
            StyleResolver.SetNodeScope(arena, labelNode, StyleKey.ScopeId);
            arena.ToggleClass(labelNode, clsLabel, true);

            _previewMetaNode = c.CreateText(card, FormatPreviewMeta(), "ant-image-preview-meta");
            StyleResolver.SetNodeScope(arena, _previewMetaNode, StyleKey.ScopeId);
            arena.ToggleClass(_previewMetaNode, clsMeta, true);

            var toolbar = c.CreateElement(ElementTag.Div, "ant-image-preview-toolbar");
            StyleResolver.SetNodeScope(arena, toolbar, StyleKey.ScopeId);
            arena.ToggleClass(toolbar, clsToolbar, true);
            arena.AppendChild(wrap, toolbar);

            void AddTool(ref ComponentMountContext ctxRef, ref DisposableBag bagRef, AntIconName iconName, Action action)
            {
                var btn = ctxRef.CreateElement(ElementTag.Button, "ant-image-preview-btn");
                StyleResolver.SetNodeScope(arena, btn, StyleKey.ScopeId);
                arena.ToggleClass(btn, clsBtn, true);
                arena.AppendChild(toolbar, btn);
                ctxRef.MountChild(new AntIcon { Name = iconName, Size = 16f }, btn, ref bagRef);
                void Handler(RoutedEvent _) => action();
                arena.AddEventListener(btn, EventKind.Click, Handler);
                bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, Handler); }));
            }

            AddTool(ref c, ref d, AntIconName.RotateLeft, RotateLeft);
            AddTool(ref c, ref d, AntIconName.RotateRight, RotateRight);
            AddTool(ref c, ref d, AntIconName.ZoomOut, ZoomOut);
            AddTool(ref c, ref d, AntIconName.ZoomIn, ZoomIn);
            AddTool(ref c, ref d, AntIconName.Swap, ToggleFlipX);
            AddTool(ref c, ref d, AntIconName.Close, ClosePreview);

            StyleResolver.ResolveTree(arena, wrap);
        });
    }

    public void ClosePreview()
    {
        if (_previewEntry is not null && _activeOverlays is not null)
        {
            var e = _previewEntry;
            _previewEntry = null;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    public void ZoomIn() { _previewScale = Math.Clamp(_previewScale + 0.25f, 0.5f, 5f); SyncPreviewMeta(); }
    public void ZoomOut() { _previewScale = Math.Clamp(_previewScale - 0.25f, 0.5f, 5f); SyncPreviewMeta(); }
    public void RotateLeft() { _previewRotateDeg -= 90f; SyncPreviewMeta(); }
    public void RotateRight() { _previewRotateDeg += 90f; SyncPreviewMeta(); }
    public void ToggleFlipX() { _flipX = !_flipX; SyncPreviewMeta(); }
    public void ToggleFlipY() { _flipY = !_flipY; SyncPreviewMeta(); }

    private string FormatPreviewMeta()
    {
        var flip = (_flipX, _flipY) switch
        {
            (true, true) => " · Flip XY",
            (true, false) => " · Flip X",
            (false, true) => " · Flip Y",
            _ => string.Empty
        };
        return string.Format(CultureInfo.InvariantCulture, "{0:0}% · {1:0}°{2}", _previewScale * 100f, _previewRotateDeg, flip);
    }

    private NodeId _previewCardNode = NodeId.None;

    private void SyncPreviewMeta()
    {
        if (MountedArena is { } arena)
        {
            if (!_previewMetaNode.IsNone && arena.IsAlive(_previewMetaNode))
            {
                arena.SetText(_previewMetaNode, FormatPreviewMeta());
            }
            if (!_previewCardNode.IsNone && arena.IsAlive(_previewCardNode))
            {
                ApplyPreviewTransform(arena, _previewCardNode);
            }
        }
    }

    private void ApplyPreviewTransform(NodeArena arena, NodeId card)
    {
        StyleResolver.SetInlineStyle(arena, card, new StyleDeclaration
        {
            ScaleX = _flipX ? -_previewScale : _previewScale,
            ScaleY = _flipY ? -_previewScale : _previewScale,
            RotationDeg = _previewRotateDeg
        });
        StyleResolver.ResolveNode(arena, card);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null)
        {
            _activeOverlays = OverlayManager;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-image-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            ClosePreview();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ImageToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleOpenPreview() => OpenPreview();
}
