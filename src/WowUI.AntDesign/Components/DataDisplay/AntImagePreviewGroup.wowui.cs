using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Image.PreviewGroup (<c>AntImagePreviewGroup.wowui</c> + <c>AntImagePreviewGroup.wowui.cs</c>).</summary>
public partial class AntImagePreviewGroup
{
    internal sealed record IndexedImageItem(string Key, int Index, string Src, string Alt);

    private readonly ScopedState<IReadOnlyList<string>> _items = new([]);
    private readonly ScopedState<int> _current = new(0);
    private OverlayEntry? _previewEntry;
    private NodeId _previewTitleNode = NodeId.None;
    private NodeId _previewCounterNode = NodeId.None;
    private NodeId _previewImageNode = NodeId.None;
    private NodeId _previewFallbackIconNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/> enabling click-to-preview gallery lightbox.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>True while the gallery preview lightbox is open.</summary>
    public bool IsPreviewOpen => _previewEntry is not null;

    /// <summary>Ordered image sources in this preview gallery.</summary>
    public IReadOnlyList<string> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? [];
    }

    /// <summary>Current zero-based active image index.</summary>
    public int CurrentIndex => _current.Value;

    internal IReadOnlyList<IndexedImageItem> IndexedSources
    {
        get
        {
            var src = _items.Value;
            var res = new IndexedImageItem[src.Count];
            for (var i = 0; i < src.Count; i++) res[i] = new IndexedImageItem($"{i}:{src[i]}", i, src[i], $"Image {i + 1}");
            return res;
        }
    }

    public void GoTo(int index)
    {
        var count = _items.Peek().Count;
        if (count == 0) return;
        var next = Math.Clamp(index, 0, count - 1);
        if (next == _current.Peek()) return;
        _current.Value = next;
        SyncPreviewReadout();
        OnChange?.Invoke(next);
    }

    public void Next() => GoTo(_current.Peek() + 1);
    public void Prev() => GoTo(_current.Peek() - 1);

    private PortalOverlayManager? EffectiveOverlayManager
        => OverlayManager ?? (MountedArena is { } arena ? PortalOverlayManager.TryGetForArena(arena) : null);

    /// <summary>Opens the gallery preview lightbox at <paramref name="index"/> when an overlay manager is available.</summary>
    public void OpenPreviewAt(int index)
    {
        var list = _items.Peek();
        var manager = EffectiveOverlayManager;
        if (list.Count == 0 || manager is null || MountedArena is not { } arena) return;
        var clamped = Math.Clamp(index, 0, list.Count - 1);
        if (clamped != _current.Peek())
        {
            _current.Value = clamped;
            OnChange?.Invoke(clamped);
        }
        if (_previewEntry is { IsOpen: true })
        {
            SyncPreviewReadout();
            return;
        }

        const float modalW = 640f;
        const float modalH = 420f;
        var clsWrap = CssAtomRegistry.Intern("ant-image-group-preview-wrap");
        var clsStage = CssAtomRegistry.Intern("ant-image-group-preview-stage");
        var clsTitle = CssAtomRegistry.Intern("ant-image-group-preview-title");
        var clsCounter = CssAtomRegistry.Intern("ant-image-group-preview-counter");
        var clsToolbar = CssAtomRegistry.Intern("ant-image-group-preview-toolbar");
        var clsBtn = CssAtomRegistry.Intern("ant-image-group-preview-btn");

        _previewEntry = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            AutoFocusFirstTabbable = true,
            CenterInViewport = true,
            Width = modalW,
            Height = modalH,
            OnClosed = (_, _) =>
            {
                if (!_previewImageNode.IsNone)
                {
                    NodeImageBinding.Unbind(arena, _previewImageNode);
                }
                _previewEntry = null;
                _previewTitleNode = NodeId.None;
                _previewCounterNode = NodeId.None;
                _previewImageNode = NodeId.None;
                _previewFallbackIconNode = NodeId.None;
            }
        }, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var wrap = c.CreateElement(ElementTag.Div, "ant-image-group-preview-wrap");
            StyleResolver.SetNodeScope(arena, wrap, StyleKey.ScopeId);
            arena.ToggleClass(wrap, clsWrap, true);
            ref var wrapExt = ref LayoutStyleTable.Edit(arena, wrap);
            wrapExt.Width = LayoutLength.Px(modalW);
            wrapExt.Height = LayoutLength.Px(modalH);
            c.AttachChild(host, wrap, before);

            var stage = c.CreateElement(ElementTag.Div, "ant-image-group-preview-stage");
            StyleResolver.SetNodeScope(arena, stage, StyleKey.ScopeId);
            arena.ToggleClass(stage, clsStage, true);
            arena.AppendChild(wrap, stage);

            _previewImageNode = c.CreateElement(ElementTag.Image, "ant-image-group-preview-img");
            StyleResolver.SetNodeScope(arena, _previewImageNode, StyleKey.ScopeId);
            ref var prevImgExt = ref LayoutStyleTable.Edit(arena, _previewImageNode);
            prevImgExt.Width = LayoutLength.Px(480f);
            prevImgExt.Height = LayoutLength.Px(240f);
            prevImgExt.Display = LayoutDisplayMode.None;
            arena.AppendChild(stage, _previewImageNode);

            var iconComp = c.MountChild(new AntIcon { Name = AntIconName.Picture, Size = 40f, Color = ColorRgba.FromHex("#FFFFFF") }, stage, ref d);
            _previewFallbackIconNode = iconComp.RootNode;
            SyncPreviewImage(arena);
            _previewTitleNode = c.CreateText(stage, CurrentItemLabel(), "ant-image-group-preview-title");
            StyleResolver.SetNodeScope(arena, _previewTitleNode, StyleKey.ScopeId);
            arena.ToggleClass(_previewTitleNode, clsTitle, true);

            _previewCounterNode = c.CreateText(stage, CurrentCounterText(), "ant-image-group-preview-counter");
            StyleResolver.SetNodeScope(arena, _previewCounterNode, StyleKey.ScopeId);
            arena.ToggleClass(_previewCounterNode, clsCounter, true);

            var toolbar = c.CreateElement(ElementTag.Div, "ant-image-group-preview-toolbar");
            StyleResolver.SetNodeScope(arena, toolbar, StyleKey.ScopeId);
            arena.ToggleClass(toolbar, clsToolbar, true);
            arena.AppendChild(wrap, toolbar);

            void AddNavBtn(ref ComponentMountContext ctxRef, ref DisposableBag bagRef, string debugName, AntIconName iconName, Action action)
            {
                var btn = ctxRef.CreateElement(ElementTag.Button, debugName);
                StyleResolver.SetNodeScope(arena, btn, StyleKey.ScopeId);
                arena.ToggleClass(btn, clsBtn, true);
                arena.AppendChild(toolbar, btn);
                ctxRef.MountChild(new AntIcon { Name = iconName, Size = 16f }, btn, ref bagRef);
                void Handler(RoutedEvent _) => action();
                arena.AddEventListener(btn, EventKind.Click, Handler);
                bagRef.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, Handler); }));
            }

            AddNavBtn(ref c, ref d, "ant-image-group-prev", AntIconName.Left, Prev);
            AddNavBtn(ref c, ref d, "ant-image-group-next", AntIconName.Right, Next);
            AddNavBtn(ref c, ref d, "ant-image-group-close", AntIconName.Close, ClosePreview);

            arena.SetTabIndex(wrap, 0);
            void OnPreviewKeyDown(RoutedEvent evt)
            {
                var key = (VirtualKey)evt.KeyCode;
                if (key == VirtualKey.Left) { Prev(); evt.PreventDefault(); }
                else if (key == VirtualKey.Right) { Next(); evt.PreventDefault(); }
            }
            arena.AddEventListener(wrap, EventKind.KeyDown, OnPreviewKeyDown);
            d.Add(new ActionDisposable(() => { if (arena.IsAlive(wrap)) arena.RemoveEventListener(wrap, EventKind.KeyDown, OnPreviewKeyDown); }));

            StyleResolver.ResolveTree(arena, wrap);
        });
    }

    /// <summary>Closes the active gallery preview lightbox if open.</summary>
    public void ClosePreview()
    {
        if (_previewEntry is not null)
        {
            var e = _previewEntry;
            _previewEntry = null;
            _previewTitleNode = NodeId.None;
            _previewCounterNode = NodeId.None;
            e.Close(OverlayDismissReason.Programmatic);
        }
    }

    private void HandleItemClick(int index)
    {
        if (EffectiveOverlayManager is not null)
        {
            OpenPreviewAt(index);
        }
        else
        {
            GoTo(index);
        }
    }

    private string CurrentItemLabel()
    {
        var list = _items.Peek();
        var idx = _current.Peek();
        return idx >= 0 && idx < list.Count ? list[idx] : string.Empty;
    }

    private string CurrentCounterText()
    {
        var count = _items.Peek().Count;
        var idx = count == 0 ? 0 : Math.Clamp(_current.Peek(), 0, count - 1) + 1;
        return string.Format(CultureInfo.InvariantCulture, "{0} / {1}", idx, count);
    }

    private void SyncPreviewReadout()
    {
        if (MountedArena is not { } arena) return;
        if (!_previewTitleNode.IsNone && arena.IsAlive(_previewTitleNode)) arena.SetText(_previewTitleNode, CurrentItemLabel());
        if (!_previewCounterNode.IsNone && arena.IsAlive(_previewCounterNode)) arena.SetText(_previewCounterNode, CurrentCounterText());
        SyncPreviewImage(arena);
    }

    private void SyncPreviewImage(NodeArena arena)
    {
        if (_previewImageNode.IsNone || !arena.IsAlive(_previewImageNode)) return;
        var src = CurrentItemLabel();
        var syncLoaded = false;
        NodeImageBinding.BindSource(
            arena,
            _previewImageNode,
            src,
            ImageFit.Contain,
            onLoaded: (_, _) =>
            {
                syncLoaded = true;
                if (!_previewImageNode.IsNone && arena.IsAlive(_previewImageNode))
                {
                    LayoutStyleTable.Edit(arena, _previewImageNode).Display = LayoutDisplayMode.Flex;
                    arena.MarkDirty(_previewImageNode, DirtyFlags.Layout | DirtyFlags.Paint);
                }
                if (!_previewFallbackIconNode.IsNone && arena.IsAlive(_previewFallbackIconNode))
                {
                    LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.None;
                    arena.MarkDirty(_previewFallbackIconNode, DirtyFlags.Layout | DirtyFlags.Paint);
                }
            },
            onError: () =>
            {
                if (!_previewImageNode.IsNone && arena.IsAlive(_previewImageNode))
                {
                    LayoutStyleTable.Edit(arena, _previewImageNode).Display = LayoutDisplayMode.None;
                }
                if (!_previewFallbackIconNode.IsNone && arena.IsAlive(_previewFallbackIconNode))
                {
                    LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.Flex;
                }
            });

        if (!syncLoaded)
        {
            LayoutStyleTable.Edit(arena, _previewImageNode).Display = LayoutDisplayMode.None;
            if (!_previewFallbackIconNode.IsNone && arena.IsAlive(_previewFallbackIconNode))
            {
                LayoutStyleTable.Edit(arena, _previewFallbackIconNode).Display = LayoutDisplayMode.Flex;
            }
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _current.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ActionDisposable(ClosePreview));
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ImageToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
