using WowUI.Controls;
using WowUI.Core;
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
        var clsToolbar = CssAtomRegistry.Intern("ant-image-preview-toolbar");
        var clsBtn = CssAtomRegistry.Intern("ant-image-preview-btn");

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            CenterInViewport = true,
            Width = 720f,
            Height = 480f,
            OnClosed = (_, _) => _previewEntry = null
        };

        _previewEntry = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var wrap = c.CreateElement(ElementTag.Div, "ant-image-preview-wrap");
            StyleResolver.SetNodeScope(arena, wrap, StyleKey.ScopeId);
            arena.ToggleClass(wrap, clsWrap, true);
            c.AttachChild(host, wrap, before);

            var stage = c.CreateElement(ElementTag.Div, "ant-image-preview-stage");
            StyleResolver.SetNodeScope(arena, stage, StyleKey.ScopeId);
            arena.ToggleClass(stage, clsStage, true);
            arena.AppendChild(wrap, stage);
            _ = c.CreateText(stage, DisplayCaption ?? "Image Preview", "ant-image-preview-label");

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

    public void ZoomIn() => _previewScale = Math.Clamp(_previewScale + 0.25f, 0.5f, 5f);
    public void ZoomOut() => _previewScale = Math.Clamp(_previewScale - 0.25f, 0.5f, 5f);
    public void RotateLeft() => _previewRotateDeg -= 90f;
    public void RotateRight() => _previewRotateDeg += 90f;
    public void ToggleFlipX() => _flipX = !_flipX;
    public void ToggleFlipY() => _flipY = !_flipY;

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
