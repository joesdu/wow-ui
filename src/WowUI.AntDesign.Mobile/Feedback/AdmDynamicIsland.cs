using System.Globalization;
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
/// transitioning between a compact obsidian pill and an expanded card capable of rendering offscreen sparkline snapshots,
/// progress bars, deep-link actions, or mounting a user-authored <c>@liveActivity</c> <c>.wowui</c> component subtree directly on WowUI's GPU engine.
/// </summary>
public sealed class AdmDynamicIsland : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmDynamicIsland"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmDynamicIsland");

    private static readonly ImageKey s_snapshotPreviewKey = ImageKey.FromUri("wowui://dynamic-island/live-snapshot");

    private IMobileLiveActivityService? _explicitService;
    private IMobileLiveActivityService? _boundService;
    private Signal<MobileLiveActivityRecord?>? _recordSig;
    private Signal<bool>? _expandedSig;
    private NodeId _snapshotImageNode = NodeId.None;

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
        get => _expandedSig?.Value ?? field;
        set
        {
            if (field == value)
            {
                return;
            }
            field = value;
            if (_expandedSig is not null)
            {
                _expandedSig.Value = value;
            }
            OnExpandedChange?.Invoke(value);
        }
    }

    /// <summary>Invoked whenever <see cref="IsExpanded"/> changes via user tap or programmatic assignment.</summary>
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
        css.Rule(".adm-dynamic-island-host")
           .FlexColumn()
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-island-compact")
           .FlexRow()
           .AlignCenter()
           .JustifyContent(3)
           .Gap(10f)
           .Height(36f)
           .Padding(14f, 0f)
           .BorderRadius(18f)
           .Background(new ColorRgba(10, 12, 18, 248))
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 32))
           .Color(token.ColorWhite);

        css.Rule(".adm-island-dot")
           .Width(8f)
           .Height(8f)
           .BorderRadius(4f)
           .Background(new ColorRgba(56, 189, 248, 255));

        css.Rule(".adm-island-leading")
           .Color(new ColorRgba(125, 211, 252, 255))
           .FontSize(token.FontSizeXS);

        css.Rule(".adm-island-compact-title")
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeSM);

        css.Rule(".adm-island-trailing")
           .Padding(8f, 2f)
           .BorderRadius(999f)
           .Background(new ColorRgba(56, 189, 248, 42))
           .Color(new ColorRgba(56, 189, 248, 255))
           .FontSize(token.FontSizeXS);

        css.Rule(".adm-island-expanded")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Gap(10f)
           .Padding(14f)
           .BorderRadius(24f)
           .Background(new ColorRgba(10, 12, 18, 250))
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 36))
           .Color(token.ColorWhite);

        css.Rule(".adm-island-exp-header")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-island-exp-titles")
           .FlexColumn()
           .Gap(2f);

        css.Rule(".adm-island-exp-title")
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-island-exp-sub")
           .Color(new ColorRgba(148, 163, 184, 255))
           .FontSize(token.FontSizeXS);

        css.Rule(".adm-island-track")
           .FlexRow()
           .Width(CssLength.Percent(100f))
           .Height(6f)
           .BorderRadius(3f)
           .Background(new ColorRgba(255, 255, 255, 28));

        css.Rule(".adm-island-fill")
           .Height(6f)
           .BorderRadius(3f)
           .Background(new ColorRgba(56, 189, 248, 255));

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
           .Height(30f)
           .Padding(12f, 0f)
           .BorderRadius(15f)
           .BorderWidth(0f)
           .Background(new ColorRgba(255, 255, 255, 28))
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS);

        css.Rule(".adm-island-btn-primary")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(30f)
           .Padding(14f, 0f)
           .BorderRadius(15f)
           .BorderWidth(0f)
           .Background(token.ColorPrimary)
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var initialSvc = _explicitService;
        _recordSig = new Signal<MobileLiveActivityRecord?>(initialSvc?.PrimaryActivity, scheduler);
        _expandedSig = new Signal<bool>(IsExpanded, scheduler);

        var root = Ui.Div("adm-dynamic-island-host", b =>
        {
            b.Dynamic(() =>
            {
                var rec = _recordSig?.Value;
                if (rec is null)
                {
                    ClearSnapshotBinding();
                    if (!ShowWhenIdle)
                    {
                        return Ui.Empty;
                    }

                    return Ui.Div("adm-island-compact", pill =>
                    {
                        pill.Div("adm-island-dot");
                        pill.Text(IdleLabel).Class("adm-island-compact-title");
                    });
                }

                var expanded = _expandedSig?.Value == true;
                if (!expanded)
                {
                    ClearSnapshotBinding();
                    return Ui.Div("adm-island-compact", pill =>
                    {
                        pill.Div("adm-island-dot");
                        pill.Text(rec.CompactLeading).Class("adm-island-leading");
                        pill.Text(rec.Title).Class("adm-island-compact-title");
                        if (!string.IsNullOrWhiteSpace(rec.CompactTrailing))
                        {
                            pill.Text(rec.CompactTrailing).Class("adm-island-trailing");
                        }
                    }).OnClick(() =>
                    {
                        MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.LightImpact);
                        IsExpanded = true;
                    });
                }

                return Ui.Div("adm-island-expanded", card =>
                {
                    card.Div("adm-island-exp-header", hdr =>
                    {
                        hdr.Div("adm-island-exp-titles", titles =>
                        {
                            titles.Text($"{rec.CompactLeading} · {rec.Title}").Class("adm-island-exp-title");
                            if (!string.IsNullOrWhiteSpace(rec.Subtitle))
                            {
                                titles.Text(rec.Subtitle!).Class("adm-island-exp-sub");
                            }
                        });

                        if (!string.IsNullOrWhiteSpace(rec.CompactTrailing))
                        {
                            hdr.Text(rec.CompactTrailing).Class("adm-island-trailing");
                        }
                    });

                    if (rec.InAppComponentFactory is { } customFactory)
                    {
                        card.Component(customFactory);
                    }
                    else if (rec.Progress01 is { } progressVal)
                    {
                        var pct = Math.Clamp(progressVal * 100f, 0f, 100f);
                        card.Div("adm-island-track", trk =>
                        {
                            trk.Div("adm-island-fill")
                               .StyleWhen(s => s.Width(CssLength.Percent(pct)));
                        });
                    }

                    DecodedImage? firstSnapshot = null;
                    foreach (var img in rec.SnapshotImages.Values)
                    {
                        firstSnapshot = img;
                        break;
                    }

                    if (firstSnapshot is { } snapImg)
                    {
                        card.Image("adm-island-snapshot")
                            .Ref(node =>
                            {
                                _snapshotImageNode = node;
                                BindSnapshotToPipeline(node, snapImg);
                            });
                    }
                    else
                    {
                        ClearSnapshotBinding();
                    }

                    card.Div("adm-island-actions", actions =>
                    {
                        actions.Button()
                            .Class("adm-island-btn")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                                IsExpanded = false;
                            })
                            .Child(Ui.Text("Collapse"));

                        if (!string.IsNullOrWhiteSpace(rec.DeepLinkUri))
                        {
                            var link = rec.DeepLinkUri!;
                            actions.Button()
                                .Class("adm-island-btn-primary")
                                .OnClick(() =>
                                {
                                    MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                                    OnDeepLinkActivated?.Invoke(link);
                                })
                                .Child(Ui.Text("Open"));
                        }

                        actions.Button()
                            .Class("adm-island-btn")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.LightImpact);
                                if ((_boundService ?? _explicitService) is { } svc)
                                {
                                    _ = svc.EndAsync(rec.ActivityId).AsTask();
                                }
                            })
                            .Child(Ui.Text("Dismiss"));
                    });
                });
            });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Dynamic Island Live Activity");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        AttachService(arena);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        ClearSnapshotBinding();
        DetachService();
        base.OnUnmounting();
        _recordSig = null;
        _expandedSig = null;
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
        if (_recordSig is not null)
        {
            _recordSig.Value = resolved.PrimaryActivity;
        }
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
            pipeline.PostToUiThread(() =>
            {
                if (_recordSig is not null)
                {
                    _recordSig.Value = primary;
                }
            });
        }
        else if (_recordSig is not null)
        {
            _recordSig.Value = primary;
        }
    }

    private void BindSnapshotToPipeline(NodeId node, DecodedImage snapshot)
    {
        if (node.IsNone || MountedArena is not { } arena || !arena.IsAlive(node))
        {
            return;
        }

        if (NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
        {
            pipeline.SetNodeImage(node, s_snapshotPreviewKey, snapshot, ImageFit.Fill);
            arena.MarkDirty(node, DirtyFlags.Paint);
        }
    }

    private void ClearSnapshotBinding()
    {
        if (!_snapshotImageNode.IsNone && MountedArena is { } arena)
        {
            if (NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
            {
                pipeline.ClearNodeImage(_snapshotImageNode);
                _ = pipeline.Images.Unregister(s_snapshotPreviewKey);
            }
            _snapshotImageNode = NodeId.None;
        }
    }
}
