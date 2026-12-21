using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Image (<c>AntImage.wowui</c> + <c>AntImage.wowui.cs</c>)
/// with asynchronous <see cref="Src"/> / <see cref="Fallback"/> image loading, automatic placeholder hiding,
/// <see cref="OnError"/> notification, and full-screen interactive preview lightbox supporting zoom,
/// 90-degree rotation, horizontal/vertical flip, and Esc close.
/// </summary>
public partial class AntImage
{
    private readonly ScopedState<bool> _isLoaded = new(false);
    private NodeId _imageNode = NodeId.None;
    private ImageKey _loadedImageKey = ImageKey.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _previewEntry;
    private NodeId _previewMetaNode = NodeId.None;
    private NodeId _previewCardNode = NodeId.None;
    private NodeId _previewImageNode = NodeId.None;
    private NodeId _previewFallbackIconNode = NodeId.None;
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

    /// <summary>Optional explicit <see cref="RenderFramePipeline"/> override (auto-resolved from the mounted <see cref="NodeArena"/> when null).</summary>
    public RenderFramePipeline? Pipeline { get; set; }

    /// <summary>Optional explicit <see cref="AsyncImageLoader"/> override (defaults to the active pipeline's <see cref="RenderFramePipeline.ImageLoader"/>).</summary>
    public AsyncImageLoader? ImageLoader { get; set; }

    /// <summary>Underlying <see cref="ElementTag.Image"/> node for binding decoded GPU textures.</summary>
    public NodeId ImageNode => _imageNode;

    /// <summary>True once <see cref="Src"/> (or <see cref="Fallback"/>) has decoded and bound its texture to <see cref="ImageNode"/>.</summary>
    public bool IsLoaded => _isLoaded.Value;

    /// <summary>Currently bound decoded <see cref="ImageKey"/>, or <see cref="ImageKey.None"/> while loading or failed.</summary>
    public ImageKey LoadedImageKey => _loadedImageKey;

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
        var clsImg = CssAtomRegistry.Intern("ant-image-preview-img");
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
            OnClosed = (_, _) =>
            {
                _previewEntry = null;
                _previewMetaNode = NodeId.None;
                _previewCardNode = NodeId.None;
                _previewImageNode = NodeId.None;
                _previewFallbackIconNode = NodeId.None;
            }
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

            var activePipeline = Pipeline ?? NodeImageBinding.TryGetPipeline(arena);
            var effectiveKey = ResolveActiveImageKey(activePipeline);

            var previewImg = c.CreateElement(ElementTag.Image, "ant-image-preview-img");
            StyleResolver.SetNodeScope(arena, previewImg, StyleKey.ScopeId);
            arena.ToggleClass(previewImg, clsImg, true);
            arena.AppendChild(card, previewImg);
            _previewImageNode = previewImg;

            var fallbackIcon = c.MountChild(new AntIcon { Name = AntIconName.Picture, Size = 42f, Color = ColorRgba.FromHex("#FFFFFF") }, card, ref d);
            _previewFallbackIconNode = fallbackIcon.RootNode;

            if (!effectiveKey.IsNone && activePipeline is not null)
            {
                activePipeline.SetNodeImage(previewImg, effectiveKey, ImageFit.Contain);
                LayoutStyleTable.Edit(arena, previewImg).Display = LayoutDisplayMode.Flex;
                LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.None;
            }
            else
            {
                LayoutStyleTable.Edit(arena, previewImg).Display = LayoutDisplayMode.None;
                LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.Flex;
            }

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

    private ImageKey ResolveActiveImageKey(RenderFramePipeline? pipeline)
    {
        if (!_loadedImageKey.IsNone)
        {
            return _loadedImageKey;
        }
        if (pipeline is not null && !_imageNode.IsNone && pipeline.GetNodeImage(_imageNode) is { Key: var manualKey } && !manualKey.IsNone)
        {
            return manualKey;
        }
        return ImageKey.None;
    }

    private void SyncPreviewImage()
    {
        if (MountedArena is not { } arena || _previewImageNode.IsNone || !arena.IsAlive(_previewImageNode))
        {
            return;
        }

        var activePipeline = Pipeline ?? NodeImageBinding.TryGetPipeline(arena);
        var effectiveKey = ResolveActiveImageKey(activePipeline);
        if (!effectiveKey.IsNone && activePipeline is not null)
        {
            activePipeline.SetNodeImage(_previewImageNode, effectiveKey, ImageFit.Contain);
            LayoutStyleTable.Edit(arena, _previewImageNode).Display = LayoutDisplayMode.Flex;
            if (!_previewFallbackIconNode.IsNone && arena.IsAlive(_previewFallbackIconNode))
            {
                LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.None;
            }
        }
        else
        {
            activePipeline?.ClearNodeImage(_previewImageNode);
            LayoutStyleTable.Edit(arena, _previewImageNode).Display = LayoutDisplayMode.None;
            if (!_previewFallbackIconNode.IsNone && arena.IsAlive(_previewFallbackIconNode))
            {
                LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.Flex;
            }
        }
        arena.MarkDirty(_previewCardNode.IsNone ? _previewImageNode : _previewCardNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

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

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _isLoaded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null)
        {
            _activeOverlays = OverlayManager;
        }
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays)
        {
            _activeOverlays = ambientOverlays;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-image-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_imageNode.IsNone)
            {
                NodeImageBinding.Unbind(arena, _imageNode);
            }
            _loadedImageKey = ImageKey.None;
            _isLoaded.Value = false;
            ClosePreview();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var currentSrc = Src;
            var currentFallback = Fallback;
            var currentFit = Fit;
            if (_imageNode.IsNone || !arena.IsAlive(_imageNode))
            {
                return;
            }

            var syncLoaded = false;
            NodeImageBinding.BindSource(
                arena,
                _imageNode,
                currentSrc,
                currentFit,
                fallback: currentFallback,
                onLoaded: (key, _) =>
                {
                    syncLoaded = true;
                    _loadedImageKey = key;
                    _isLoaded.Value = true;
                    SyncPreviewImage();
                },
                onError: () =>
                {
                    _loadedImageKey = ImageKey.None;
                    _isLoaded.Value = false;
                    SyncPreviewImage();
                    OnError?.Invoke();
                },
                loaderOverride: ImageLoader,
                pipelineOverride: Pipeline);

            if (!syncLoaded)
            {
                var activePipeline = Pipeline ?? NodeImageBinding.TryGetPipeline(arena);
                var existing = activePipeline?.GetNodeImage(_imageNode);
                if (string.IsNullOrWhiteSpace(currentSrc) && existing is { Key: var manualKey } && !manualKey.IsNone)
                {
                    _loadedImageKey = manualKey;
                    _isLoaded.Value = true;
                }
                else
                {
                    _loadedImageKey = ImageKey.None;
                    _isLoaded.Value = false;
                }
                SyncPreviewImage();
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ImageToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleOpenPreview() => OpenPreview();
}
