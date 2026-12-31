using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 interactive Dynamic Island / Live Activity capsule (<c>&lt;AdmDynamicIsland /&gt;</c>).
/// Synchronizes automatically with <see cref="IMobileLiveActivityService"/> (<see cref="MobileLiveActivityAmbient"/>),
/// morphing with 120Hz compositor-only spring animations between a compact obsidian pill and an elevated floating card
/// while keeping a retained zero-destroy DOM across rapid live telemetry updates and expand/collapse transitions.
/// </summary>
public sealed class AdmDynamicIsland : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmDynamicIsland"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmDynamicIsland");

    private const string CompactSpringKeyframes = "adm-island-pill-spring";
    private const string ExpandedSpringKeyframes = "adm-island-expand-spring";
    private static readonly ImageKey s_snapshotPreviewKey = ImageKey.FromUri("wowui://dynamic-island/live-snapshot");
    private static readonly CssEasing s_islandSpringEasing = CssEasing.CubicBezier(0.20f, 1.15f, 0.34f, 1.0f);

    private readonly List<(NodeId Node, ImageKey Key)> _customSlotBindings = [];
    private IMobileLiveActivityService? _explicitService;
    private IMobileLiveActivityService? _boundService;
    private Signal<MobileLiveActivityRecord?>? _recordSig;
    private Signal<bool>? _expandedSig;
    private Signal<Func<WowComponent>?>? _customFactorySig;
    private NodeId _hostNode = NodeId.None;
    private NodeId _compactNode = NodeId.None;
    private NodeId _compactLeadingNode = NodeId.None;
    private NodeId _compactTrailingNode = NodeId.None;
    private NodeId _expandedNode = NodeId.None;
    private NodeId _builtinBodyNode = NodeId.None;
    private NodeId _expSubtitleNode = NodeId.None;
    private NodeId _expTrailingNode = NodeId.None;
    private NodeId _progressTrackNode = NodeId.None;
    private NodeId _snapshotImageNode = NodeId.None;
    private NodeId _customHostNode = NodeId.None;
    private NodeId _openBtnNode = NodeId.None;
    private DecodedImage? _boundBuiltinSnapshot;
    private bool _isExpanded;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Optional explicit <see cref="IMobileLiveActivityService"/> (resolves from <see cref="MobileLiveActivityAmbient"/> when omitted).</summary>
    public IMobileLiveActivityService? Service
    {
        get => _explicitService;
        set
        {
            if (ReferenceEquals(_explicitService, value))
            {
                return;
            }

            DetachService();
            _explicitService = value;
            if (MountedArena is { } arena)
            {
                AttachService(arena);
            }
        }
    }

    /// <summary>Controls whether the Dynamic Island is currently expanded into its full card state.</summary>
    public bool IsExpanded
    {
        get => _expandedSig?.Peek() ?? _isExpanded;
        set => SetExpandedCore(value, notifyCallback: false);
    }

    /// <summary>Invoked whenever <see cref="IsExpanded"/> changes via user tap.</summary>
    public Action<bool>? OnExpandedChange { get; set; }

    /// <summary>When <see langword="true"/>, renders a subtle idle pill even when no Live Activity is active (default <see langword="false"/>).</summary>
    public bool ShowWhenIdle { get; set; }

    /// <summary>Label displayed when <see cref="ShowWhenIdle"/> is <see langword="true"/> and no activity is active.</summary>
    public string IdleLabel { get; set; } = "Dynamic Island Ready";

    /// <summary>Invoked when the user taps the deep-link action button inside the expanded Dynamic Island.</summary>
    public Action<string>? OnDeepLinkActivated { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Keyframe(new KeyframeAnimation(
            CompactSpringKeyframes,
            [
                new KeyframeStop(0.0f) { Opacity = 0.30f, ScaleX = 0.90f, ScaleY = 0.88f, TranslateY = -5f },
                new KeyframeStop(0.72f) { Opacity = 1.0f, ScaleX = 1.02f, ScaleY = 1.02f, TranslateY = 0.5f },
                new KeyframeStop(1.0f) { Opacity = 1.0f, ScaleX = 1.0f, ScaleY = 1.0f, TranslateY = 0f }
            ]));

        css.Keyframe(new KeyframeAnimation(
            ExpandedSpringKeyframes,
            [
                new KeyframeStop(0.0f) { Opacity = 0.25f, ScaleX = 0.93f, ScaleY = 0.90f, TranslateY = -6f },
                new KeyframeStop(0.70f) { Opacity = 1.0f, ScaleX = 1.012f, ScaleY = 1.012f, TranslateY = 0.8f },
                new KeyframeStop(1.0f) { Opacity = 1.0f, ScaleX = 1.0f, ScaleY = 1.0f, TranslateY = 0f }
            ]));

        // Outer host is visibility:hidden so empty horizontal gutters around the centered compact pill
        // pass touches cleanly through to underlying controls while visibility:visible capsules remain interactive.
        css.Rule(".adm-dynamic-island-host")
           .FlexColumn()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Visibility(CssVisibility.Hidden);

        css.Rule(".adm-island-compact")
           .FlexRow()
           .AlignCenter()
           .JustifyContent(3)
           .Gap(10f)
           .Height(38f)
           .Padding(0f, 14f)
           .BorderRadius(19f)
           .Background(new ColorRgba(11, 14, 23, 248))
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 42))
           .BoxShadow(new BoxShadowLayer(0f, 8f, 20f, 0f, new ColorRgba(0, 0, 0, 78)))
           .Color(token.ColorWhite)
           .Visibility(CssVisibility.Visible)
           .TransformOrigin(0.5f, 0.5f)
           .Transition(
           [
               new TransitionSpec(AnimatableProperty.Transform, 130f, 0f, CssEasing.MotionEaseOut),
               new TransitionSpec(AnimatableProperty.Background, 150f, 0f, CssEasing.MotionEaseOut),
               new TransitionSpec(AnimatableProperty.BorderColor, 150f, 0f, CssEasing.MotionEaseOut)
           ]);

        css.Rule(".adm-island-compact:active")
           .Scale(0.97f)
           .Background(new ColorRgba(20, 26, 40, 252))
           .BorderColor(new ColorRgba(56, 189, 248, 120));

        css.Rule(".adm-island-compact-anim")
           .Animation(
               CompactSpringKeyframes,
               durationMs: 220f,
               iterationCount: 1f,
               fillMode: AnimationFillMode.Both,
               easing: s_islandSpringEasing);

        css.Rule(".adm-island-compact-left")
           .FlexRow()
           .AlignCenter()
           .Gap(8f);

        css.Rule(".adm-island-dot")
           .Width(8f)
           .Height(8f)
           .BorderRadius(4f)
           .Background(new ColorRgba(56, 189, 248, 255));

        css.Rule(".adm-island-leading")
           .Color(new ColorRgba(125, 211, 252, 255))
           .FontSize(token.FontSizeXS)
           .FontWeight(700)
           .WhiteSpaceNoWrap();

        css.Rule(".adm-island-compact-title")
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeSM)
           .FontWeight(600)
           .WhiteSpaceNoWrap()
           .TextOverflowEllipsis();

        css.Rule(".adm-island-trailing")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(24f)
           .Padding(0f, 10f)
           .BorderRadius(12f)
           .Background(new ColorRgba(56, 189, 248, 36))
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(56, 189, 248, 76))
           .Color(new ColorRgba(125, 211, 252, 255))
           .FontSize(token.FontSizeXS)
           .FontWeight(600)
           .WhiteSpaceNoWrap();

        css.Rule(".adm-island-expanded")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Gap(12f)
           .Padding(14f, 16f)
           .BorderRadius(26f)
           .Background(new ColorRgba(11, 14, 23, 252))
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 44))
           .BoxShadow(new BoxShadowLayer(0f, 16f, 36f, 0f, new ColorRgba(0, 0, 0, 118)))
           .Color(token.ColorWhite)
           .Visibility(CssVisibility.Visible)
           .TransformOrigin(0.5f, 0.5f);

        css.Rule(".adm-island-expanded-anim")
           .Animation(
               ExpandedSpringKeyframes,
               durationMs: 240f,
               iterationCount: 1f,
               fillMode: AnimationFillMode.Both,
               easing: s_islandSpringEasing);

        css.Rule(".adm-island-builtin-body")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Gap(10f);

        css.Rule(".adm-island-custom-host")
           .FlexColumn()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-island-exp-header")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Gap(10f)
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-island-exp-titles")
           .FlexColumn()
           .FlexGrow(1f)
           .Gap(3f);

        css.Rule(".adm-island-exp-title-row")
           .FlexRow()
           .AlignCenter()
           .Gap(8f);

        css.Rule(".adm-island-exp-title")
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeMD)
           .FontWeight(700)
           .WhiteSpaceNoWrap()
           .TextOverflowEllipsis();

        css.Rule(".adm-island-exp-sub")
           .Color(new ColorRgba(148, 163, 184, 255))
           .FontSize(token.FontSizeXS)
           .WhiteSpaceNoWrap()
           .TextOverflowEllipsis();

        css.Rule(".adm-island-track")
           .FlexRow()
           .Width(CssLength.Percent(100f))
           .Height(6f)
           .BorderRadius(3f)
           .Background(new ColorRgba(255, 255, 255, 28));

        css.Rule(".adm-island-fill")
           .Width(CssLength.Percent(100f))
           .Height(6f)
           .BorderRadius(3f)
           .Background(new ColorRgba(56, 189, 248, 255))
           .TransformOrigin(0f, 0.5f)
           .Transition(AnimatableProperty.ScaleX, 260f, CssEasing.MotionEaseOutCirc);

        css.Rule(".adm-island-snapshot")
           .Width(CssLength.Percent(100f))
           .Height(46f)
           .BorderRadius(10f);

        css.Rule(".adm-island-actions")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Gap(8f);

        css.Rule(".adm-island-btn")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Gap(6f)
           .Height(34f)
           .Padding(0f, 16f)
           .BorderRadius(17f)
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 38))
           .Background(new ColorRgba(255, 255, 255, 24))
           .Color(new ColorRgba(226, 232, 240, 255))
           .FontSize(token.FontSizeSM)
           .FontWeight(600)
           .WhiteSpaceNoWrap()
           .TransformOrigin(0.5f, 0.5f)
           .Transition(
           [
               new TransitionSpec(AnimatableProperty.Transform, 120f, 0f, CssEasing.MotionEaseOut),
               new TransitionSpec(AnimatableProperty.Background, 120f, 0f, CssEasing.MotionEaseOut)
           ]);

        css.Rule(".adm-island-btn:active")
           .Scale(0.96f)
           .Background(new ColorRgba(255, 255, 255, 48));

        css.Rule(".adm-island-btn-primary")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Gap(5f)
           .Height(34f)
           .Padding(0f, 18f)
           .BorderRadius(17f)
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 58))
           .Background(token.ColorPrimary)
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeSM)
           .FontWeight(600)
           .WhiteSpaceNoWrap()
           .TransformOrigin(0.5f, 0.5f)
           .Transition(
           [
               new TransitionSpec(AnimatableProperty.Transform, 120f, 0f, CssEasing.MotionEaseOut),
               new TransitionSpec(AnimatableProperty.Opacity, 120f, 0f, CssEasing.MotionEaseOut)
           ]);

        css.Rule(".adm-island-btn-primary:active")
           .Scale(0.96f)
           .Opacity(0.86f);

        css.Rule(".adm-island-btn-danger")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Gap(5f)
           .Height(34f)
           .Padding(0f, 16f)
           .BorderRadius(17f)
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(248, 113, 113, 72))
           .Background(new ColorRgba(239, 68, 68, 36))
           .Color(new ColorRgba(252, 165, 165, 255))
           .FontSize(token.FontSizeSM)
           .FontWeight(600)
           .WhiteSpaceNoWrap()
           .TransformOrigin(0.5f, 0.5f)
           .Transition(
           [
               new TransitionSpec(AnimatableProperty.Transform, 120f, 0f, CssEasing.MotionEaseOut),
               new TransitionSpec(AnimatableProperty.Background, 120f, 0f, CssEasing.MotionEaseOut)
           ]);

        css.Rule(".adm-island-btn-danger:active")
           .Scale(0.96f)
           .Background(new ColorRgba(239, 68, 68, 68));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var initialRec = _explicitService?.PrimaryActivity;
        _recordSig = new Signal<MobileLiveActivityRecord?>(initialRec, scheduler);
        _expandedSig = new Signal<bool>(_isExpanded, scheduler);
        _customFactorySig = new Signal<Func<WowComponent>?>(initialRec?.InAppComponentFactory, scheduler);

        var root = Ui.Div("adm-dynamic-island-host", b =>
        {
            // 1. Retained Compact Pill Capsule (0 node churn across updates & expand/collapse toggles)
            b.Div("adm-island-compact", pill =>
            {
                pill.Div("adm-island-compact-left", left =>
                {
                    left.Div("adm-island-dot");
                    left.Text(() => _recordSig?.Value?.CompactLeading ?? string.Empty)
                        .Class("adm-island-leading")
                        .Ref(node => _compactLeadingNode = node);
                    left.Text(() => _recordSig?.Value is { } r ? r.Title : IdleLabel)
                        .Class("adm-island-compact-title");
                });

                pill.Div("adm-island-trailing", trail =>
                {
                    trail.Text(() => _recordSig?.Value?.CompactTrailing ?? string.Empty);
                }).Ref(node => _compactTrailingNode = node);
            })
            .Boundary(NodeBoundaryFlags.RepaintBoundary)
            .ClassWhen("adm-island-compact-anim", () =>
            {
                var rec = _recordSig?.Value;
                var exp = _expandedSig?.Value == true;
                return (rec is not null && !exp) || (rec is null && ShowWhenIdle);
            })
            .OnClick(() =>
            {
                if (_recordSig?.Peek() is null)
                {
                    return;
                }
                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.LightImpact);
                SetExpandedCore(true, notifyCallback: true);
            })
            .Ref(node => _compactNode = node);

            // 2. Retained Expanded Floating Card (0 node churn across updates & expand/collapse toggles)
            b.Div("adm-island-expanded", card =>
            {
                card.Div("adm-island-builtin-body", body =>
                {
                    body.Div("adm-island-exp-header", hdr =>
                    {
                        hdr.Div("adm-island-exp-titles", titles =>
                        {
                            titles.Div("adm-island-exp-title-row", row =>
                            {
                                row.Div("adm-island-dot");
                                row.Text(() => _recordSig?.Value?.CompactLeading ?? string.Empty)
                                   .Class("adm-island-leading");
                                row.Text(() => _recordSig?.Value?.Title ?? string.Empty)
                                   .Class("adm-island-exp-title");
                            });

                            titles.Text(() => _recordSig?.Value?.Subtitle ?? string.Empty)
                                  .Class("adm-island-exp-sub")
                                  .Ref(node => _expSubtitleNode = node);
                        });

                        hdr.Div("adm-island-trailing", trail =>
                        {
                            trail.Text(() => _recordSig?.Value?.CompactTrailing ?? string.Empty);
                        }).Ref(node => _expTrailingNode = node);
                    });

                    body.Div("adm-island-track", trk =>
                    {
                        trk.Div("adm-island-fill")
                           .StyleWhen(s =>
                           {
                               var pct01 = Math.Clamp(_recordSig?.Value?.Progress01 ?? 0f, 0f, 1f);
                               s.Declaration.ScaleX = pct01;
                               s.Declaration.ScaleY = 1f;
                           });
                    }).Ref(node => _progressTrackNode = node);

                    body.Image("adm-island-snapshot")
                        .Ref(node => _snapshotImageNode = node);
                }).Ref(node => _builtinBodyNode = node);

                // Optional user-authored @liveActivity .wowui subtree slot (only active when InAppComponentFactory != null)
                card.Div("adm-island-custom-host", host =>
                {
                    host.Dynamic(() =>
                    {
                        ClearCustomSlotBindings();
                        var factory = _customFactorySig?.Value;
                        return factory is not null ? Ui.Component(factory) : Ui.Empty;
                    });
                }).Ref(node => _customHostNode = node);

                card.Div("adm-island-actions", actions =>
                {
                    actions.Button()
                        .Class("adm-island-btn")
                        .OnClick(() =>
                        {
                            MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                            SetExpandedCore(false, notifyCallback: true);
                        })
                        .Children(btn =>
                        {
                            btn.Component(() => new AdmIcon { Name = AdmIconName.UpOutline, Size = 13f });
                            btn.Text("Collapse");
                        });

                    actions.Button()
                        .Class("adm-island-btn-primary")
                        .OnClick(() =>
                        {
                            var link = _recordSig?.Peek()?.DeepLinkUri;
                            if (!string.IsNullOrWhiteSpace(link))
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                                OnDeepLinkActivated?.Invoke(link!);
                            }
                        })
                        .Children(btn =>
                        {
                            btn.Text("Open");
                            btn.Component(() => new AdmIcon { Name = AdmIconName.RightOutline, Size = 13f });
                        })
                        .Ref(node => _openBtnNode = node);

                    actions.Button()
                        .Class("adm-island-btn-danger")
                        .OnClick(() =>
                        {
                            var activityId = _recordSig?.Peek()?.ActivityId;
                            if (!string.IsNullOrWhiteSpace(activityId) && (_boundService ?? _explicitService) is { } svc)
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.LightImpact);
                                _ = svc.EndAsync(activityId!).AsTask();
                            }
                        })
                        .Children(btn =>
                        {
                            btn.Component(() => new AdmIcon { Name = AdmIconName.CloseOutline, Size = 13f });
                            btn.Text("Dismiss");
                        });
                });
            })
            .Boundary(NodeBoundaryFlags.RepaintBoundary)
            .ClassWhen("adm-island-expanded-anim", () => _recordSig?.Value is not null && _expandedSig?.Value == true)
            .Ref(node => _expandedNode = node);
        }).Ref(node => _hostNode = node);

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => _recordSig?.Value is { } r ? $"{r.CompactLeading} {r.Title}" : IdleLabel,
            hiddenGetter: () => _recordSig?.Value is null && !ShowWhenIdle);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        AttachService(arena);

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var rec = _recordSig?.Value;
            var expanded = _expandedSig?.Value == true;
            _ = _customFactorySig?.Value;
            SyncRetainedPresentation(arena, rec, expanded);
        }, scheduler));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        ClearBuiltinSnapshotBinding();
        ClearCustomSlotBindings();
        DetachService();
        base.OnUnmounting();
        _recordSig = null;
        _expandedSig = null;
        _customFactorySig = null;
        _hostNode = NodeId.None;
        _compactNode = NodeId.None;
        _compactLeadingNode = NodeId.None;
        _compactTrailingNode = NodeId.None;
        _expandedNode = NodeId.None;
        _builtinBodyNode = NodeId.None;
        _expSubtitleNode = NodeId.None;
        _expTrailingNode = NodeId.None;
        _progressTrackNode = NodeId.None;
        _snapshotImageNode = NodeId.None;
        _customHostNode = NodeId.None;
        _openBtnNode = NodeId.None;
    }

    private void SetExpandedCore(bool value, bool notifyCallback)
    {
        if (_isExpanded == value && (_expandedSig is null || _expandedSig.Peek() == value))
        {
            return;
        }

        _isExpanded = value;
        if (_expandedSig is not null)
        {
            _expandedSig.Value = value;
        }

        if (notifyCallback)
        {
            OnExpandedChange?.Invoke(value);
        }
    }

    private void SyncRetainedPresentation(NodeArena arena, MobileLiveActivityRecord? rec, bool expanded)
    {
        if (_hostNode.IsNone || !arena.IsAlive(_hostNode))
        {
            return;
        }

        if (rec is null)
        {
            ClearBuiltinSnapshotBinding();
            ClearCustomSlotBindings();
            var showIdle = ShowWhenIdle;
            SetNodeDisplay(arena, _hostNode, showIdle);
            SetNodeDisplay(arena, _compactNode, showIdle);
            SetNodeDisplay(arena, _compactLeadingNode, visible: false);
            SetNodeDisplay(arena, _compactTrailingNode, visible: false);
            SetNodeDisplay(arena, _expandedNode, visible: false);
            return;
        }

        SetNodeDisplay(arena, _hostNode, visible: true);
        SetNodeDisplay(arena, _compactNode, visible: !expanded);
        SetNodeDisplay(arena, _expandedNode, visible: expanded);

        var hasLeading = !string.IsNullOrWhiteSpace(rec.CompactLeading);
        var hasTrailing = !string.IsNullOrWhiteSpace(rec.CompactTrailing);
        SetNodeDisplay(arena, _compactLeadingNode, hasLeading);
        SetNodeDisplay(arena, _compactTrailingNode, hasTrailing);

        var hasCustomSubtree = rec.InAppComponentFactory is not null;
        SetNodeDisplay(arena, _builtinBodyNode, visible: !hasCustomSubtree);
        SetNodeDisplay(arena, _customHostNode, visible: hasCustomSubtree);
        SetNodeDisplay(arena, _openBtnNode, visible: !string.IsNullOrWhiteSpace(rec.DeepLinkUri));

        if (!hasCustomSubtree)
        {
            ClearCustomSlotBindings();
            SetNodeDisplay(arena, _expSubtitleNode, visible: !string.IsNullOrWhiteSpace(rec.Subtitle));
            SetNodeDisplay(arena, _expTrailingNode, visible: hasTrailing);
            SetNodeDisplay(arena, _progressTrackNode, visible: rec.Progress01.HasValue);

            DecodedImage? firstSnapshot = null;
            foreach (var img in rec.SnapshotImages.Values)
            {
                firstSnapshot = img;
                break;
            }

            if (firstSnapshot is { } snapImg)
            {
                SetNodeDisplay(arena, _snapshotImageNode, visible: true);
                BindBuiltinSnapshotToPipeline(arena, _snapshotImageNode, snapImg);
            }
            else
            {
                SetNodeDisplay(arena, _snapshotImageNode, visible: false);
                ClearBuiltinSnapshotBinding();
            }
        }
        else
        {
            ClearBuiltinSnapshotBinding();
            SetNodeDisplay(arena, _snapshotImageNode, visible: false);
            if (expanded && !_customHostNode.IsNone && arena.IsAlive(_customHostNode))
            {
                PrepareMountedLiveActivitySubtree(arena, _customHostNode, rec);
            }
        }
    }

    private void PrepareMountedLiveActivitySubtree(NodeArena arena, NodeId hostContainer, MobileLiveActivityRecord rec)
    {
        var cfg = ResolvedConfig;
        var theme = cfg.Theme;
        AdmThemeRegistry.ApplyThemeTree(this, arena, in theme, cfg.StyleCache);
        StyleResolver.ResolveTree(arena, hostContainer);

        var child = arena.GetTopology(hostContainer).FirstChild;
        while (!child.IsNone)
        {
            _ = FilterRegionsAndBindSnapshotsRecursive(arena, child, rec);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private bool FilterRegionsAndBindSnapshotsRecursive(NodeArena arena, NodeId node, MobileLiveActivityRecord rec)
    {
        if (node.IsNone || !arena.IsAlive(node))
        {
            return true;
        }

        var region = StyleResolver.GetDataAttribute(arena, node, "data-island-region");
        if (!string.IsNullOrWhiteSpace(region)
            && !string.Equals(region, "expanded", StringComparison.OrdinalIgnoreCase))
        {
            SetNodeDisplay(arena, node, visible: false);
            return true;
        }

        var snapshotSlot = StyleResolver.GetDataAttribute(arena, node, "data-snapshot-slot");
        if (!string.IsNullOrWhiteSpace(snapshotSlot)
            && rec.SnapshotImages.TryGetValue(snapshotSlot!, out var slotImg)
            && NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
        {
            var key = ImageKey.FromUri($"wowui://dynamic-island/slot/{snapshotSlot}");
            pipeline.SetNodeImage(node, key, slotImg, ImageFit.Fill);
            arena.MarkDirty(node, DirtyFlags.Paint);
            _customSlotBindings.Add((node, key));
        }

        var topo = arena.GetTopology(node);
        if (topo.ChildCount > 0)
        {
            var allChildrenHidden = true;
            var child = topo.FirstChild;
            while (!child.IsNone)
            {
                if (!FilterRegionsAndBindSnapshotsRecursive(arena, child, rec))
                {
                    allChildrenHidden = false;
                }
                child = arena.GetTopology(child).NextSibling;
            }

            // Hide wrapper rows (such as .island-compact-row) whose children were exclusively compact/minimal regions.
            if (allChildrenHidden && string.IsNullOrWhiteSpace(region))
            {
                SetNodeDisplay(arena, node, visible: false);
                return true;
            }
        }

        return LayoutStyleTable.GetStyle(arena, node).Display == LayoutDisplayMode.None;
    }

    private static void SetNodeDisplay(NodeArena arena, NodeId node, bool visible)
    {
        if (node.IsNone || !arena.IsAlive(node))
        {
            return;
        }

        var desired = visible ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        if (LayoutStyleTable.GetStyle(arena, node).Display != desired)
        {
            LayoutStyleTable.Edit(arena, node).Display = desired;
        }
    }

    private void AttachService(NodeArena arena)
    {
        var resolved = _explicitService ?? MobileLiveActivityAmbient.TryGet(arena);
        if (resolved is null || ReferenceEquals(_boundService, resolved))
        {
            return;
        }

        DetachService();
        _boundService = resolved;
        resolved.ActivityChanged += OnActivityChanged;
        ApplyIncomingRecord(resolved.PrimaryActivity);
    }

    private void DetachService()
    {
        if (_boundService is not { } svc)
        {
            return;
        }

        svc.ActivityChanged -= OnActivityChanged;
        _boundService = null;
    }

    private void OnActivityChanged(MobileLiveActivityRecord? primary)
    {
        var pipeline = MountedArena is { } a ? NodeImageBinding.TryGetPipeline(a) : null;
        if (pipeline is not null)
        {
            pipeline.PostToUiThread(() => ApplyIncomingRecord(primary));
        }
        else
        {
            ApplyIncomingRecord(primary);
        }
    }

    private void ApplyIncomingRecord(MobileLiveActivityRecord? primary)
    {
        if (_customFactorySig is not null)
        {
            var nextFactory = primary?.InAppComponentFactory;
            if (!ReferenceEquals(_customFactorySig.Peek(), nextFactory))
            {
                _customFactorySig.Value = nextFactory;
            }
        }

        if (_recordSig is not null)
        {
            _recordSig.Value = primary;
        }
    }

    private void BindBuiltinSnapshotToPipeline(NodeArena arena, NodeId node, DecodedImage snapshot)
    {
        if (node.IsNone || !arena.IsAlive(node))
        {
            return;
        }

        if (ReferenceEquals(_boundBuiltinSnapshot, snapshot))
        {
            return;
        }

        if (NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
        {
            _boundBuiltinSnapshot = snapshot;
            pipeline.SetNodeImage(node, s_snapshotPreviewKey, snapshot, ImageFit.Fill);
            arena.MarkDirty(node, DirtyFlags.Paint);
        }
    }

    private void ClearBuiltinSnapshotBinding()
    {
        _boundBuiltinSnapshot = null;
        if (!_snapshotImageNode.IsNone && MountedArena is { } arena)
        {
            if (NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
            {
                if (arena.IsAlive(_snapshotImageNode))
                {
                    pipeline.ClearNodeImage(_snapshotImageNode);
                }
                _ = pipeline.Images.Unregister(s_snapshotPreviewKey);
            }
        }
    }

    private void ClearCustomSlotBindings()
    {
        if (_customSlotBindings.Count == 0)
        {
            return;
        }

        if (MountedArena is { } arena && NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
        {
            for (var i = 0; i < _customSlotBindings.Count; i++)
            {
                var (node, key) = _customSlotBindings[i];
                if (!node.IsNone && arena.IsAlive(node))
                {
                    pipeline.ClearNodeImage(node);
                }
                _ = pipeline.Images.Unregister(key);
            }
        }

        _customSlotBindings.Clear();
    }
}
