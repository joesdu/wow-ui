using System.Globalization;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

/// <summary>Theme preset mode selectable in the live Gallery Theme Editor bar.</summary>
public enum GalleryThemeMode : byte
{
    /// <summary>Ant Design v5 Default Light theme.</summary>
    Light = 0,
    /// <summary>Ant Design v5 Dark theme.</summary>
    Dark = 1,
    /// <summary>Ant Design v5 Dark + Compact density theme.</summary>
    DarkCompact = 2
}

/// <summary>Strongly-typed row model for the Gallery's 10,000-row virtualized <see cref="AntTable{TRow, TKey}"/>.</summary>
public sealed record GalleryTableRow(int Id, string Component, string Category, string Status);

/// <summary>
/// Full M7 Ant Design v5 Component Gallery showcasing all 4 component categories
/// (Basic, Form, Feedback, Data Display including a 10,000-row virtualized <see cref="AntTable{TRow, TKey}"/>)
/// alongside a live Theme Editor Bar (Light / Dark / Dark+Compact, Primary brand color, and Motion toggle).
/// </summary>
public sealed class GalleryApp : IDisposable
{
    public static readonly ComponentStyleKey GalleryStyleKey = ComponentStyleKey.Register("AntdGalleryShell");
    private static readonly ushort ClassShell = CssAtomRegistry.Intern("gallery-shell");
    private static readonly ushort ClassEditorBar = CssAtomRegistry.Intern("gallery-editor-bar");
    private static readonly ushort ClassEditorGroup = CssAtomRegistry.Intern("gallery-editor-group");
    private static readonly ushort ClassEditorLabel = CssAtomRegistry.Intern("gallery-editor-label");
    private static readonly ushort ClassBadgeBox = CssAtomRegistry.Intern("gallery-badge-box");
    private static readonly ushort ClassSwatch = CssAtomRegistry.Intern("gallery-swatch");
    private static readonly ushort ClassSpinPreviewBox = CssAtomRegistry.Intern("gallery-spin-box");
    private static readonly ushort ClassFooterNote = CssAtomRegistry.Intern("gallery-footer-note");

    private readonly NodeArena _arena;
    private readonly ReactiveScheduler _scheduler;
    private readonly RenderFramePipeline? _pipeline;
    private readonly FocusManager _focus;
    private readonly PortalOverlayManager _overlays;
    private readonly AnimationController _animations;
    private readonly ConfigProvider _config;
    private readonly TimeProvider _clock;
    private readonly InMemoryClipboard _clipboard = new();
    private readonly List<WowComponent> _ownedComponents = new(32);

    private NodeId _shellNode = NodeId.None;
    private NodeId _themeStatusNode = NodeId.None;
    private NodeId _tokenSummaryNode = NodeId.None;
    private NodeId _tableMetaNode = NodeId.None;

    private GalleryThemeMode _themeMode = GalleryThemeMode.Light;
    private ColorRgba _primaryColor = ColorRgba.FromHex("#1677FF");
    private bool _motionEnabled = true;

    private AntButton? _btnLight;
    private AntButton? _btnDark;
    private AntButton? _btnCompact;
    private AntSwitch? _motionSwitch;
    private AntTag? _activeThemeTag;
    private AntTag? _primaryHexTag;
    private AntModal? _modal;
    private AntMessageHost? _messageHost;
    private AntMessage? _messageApi;
    private AntNotificationHost? _notificationHost;
    private AntNotification? _notificationApi;
    private AntTooltip? _tooltip;
    private AntPopover? _popover;
    private AntSpin? _spinSmall;
    private AntSpin? _spinDefault;
    private AntSpin? _spinLarge;
    private AntSpin? _spinOverlay;
    private AntSelect<string>? _backendSelect;
    private AntTable<GalleryTableRow, int>? _virtualTable;
    private AntTabs? _dataTabs;
    private AntForm? _demoForm;
    private AntFormController? _formController;

    private bool _disposed;

    public GalleryApp(
        NodeArena arena,
        NodeId hostRoot,
        ReactiveScheduler scheduler,
        FocusManager focus,
        PortalOverlayManager overlays,
        AnimationController animations,
        RenderFramePipeline? pipeline = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(overlays);
        ArgumentNullException.ThrowIfNull(animations);

        _arena = arena;
        _scheduler = scheduler;
        _focus = focus;
        _overlays = overlays;
        _animations = animations;
        _pipeline = pipeline;
        _clock = clock ?? TimeProvider.System;
        _config = new ConfigProvider(BuildThemeConfig());

        using (_scheduler.EnterScope())
        {
            MountShell(hostRoot);
        }

        ApplyCurrentTheme();
    }

    /// <summary>Root node of the mounted gallery shell.</summary>
    public NodeId ShellNode => _shellNode;

    /// <summary>Active <see cref="ConfigProvider"/> managing resolved Ant Design v5 themes.</summary>
    public ConfigProvider Config => _config;

    /// <summary>Current theme mode preset.</summary>
    public GalleryThemeMode ThemeMode => _themeMode;

    /// <summary>Current brand primary color.</summary>
    public ColorRgba PrimaryColor => _primaryColor;

    /// <summary>Current global motion toggle.</summary>
    public bool MotionEnabled => _motionEnabled;

    /// <summary>Mounted 10,000-row virtualized <see cref="AntTable{TRow, TKey}"/>.</summary>
    public AntTable<GalleryTableRow, int>? VirtualTable => _virtualTable;

    /// <summary>Mounted <see cref="AntModal"/> instance.</summary>
    public AntModal? Modal => _modal;

    /// <summary>Mounted <see cref="AntMessageHost"/> instance.</summary>
    public AntMessageHost? MessageHost => _messageHost;

    /// <summary>Mounted <see cref="AntNotificationHost"/> instance.</summary>
    public AntNotificationHost? NotificationHost => _notificationHost;

    /// <summary>Mounted <see cref="AntTooltip"/> instance.</summary>
    public AntTooltip? Tooltip => _tooltip;

    /// <summary>Mounted <see cref="AntPopover"/> instance.</summary>
    public AntPopover? Popover => _popover;

    /// <summary>Mounted <see cref="AntSpin"/> instance.</summary>
    public AntSpin? DefaultSpin => _spinDefault;

    /// <summary>Callback invoked after theme changes so the desktop host can request a GPU frame.</summary>
    public Action? ThemeChanged { get; set; }

    /// <summary>Switches theme mode (Light / Dark / Dark+Compact), optional brand primary color, and motion flag.</summary>
    public void SetTheme(GalleryThemeMode mode, ColorRgba? primaryColor = null, bool? motion = null)
    {
        _themeMode = mode;
        if (primaryColor.HasValue)
        {
            _primaryColor = primaryColor.Value;
        }
        if (motion.HasValue)
        {
            _motionEnabled = motion.Value;
        }

        using (_scheduler.EnterScope())
        {
            _config.UpdateTheme(BuildThemeConfig());
            SyncEditorState();
            _scheduler.FlushFrame();
        }

        ApplyCurrentTheme();
        ThemeChanged?.Invoke();
    }

    /// <summary>Applies the active resolved theme across all 25 AntD component stylesheets and the gallery shell.</summary>
    public void ApplyCurrentTheme()
    {
        var theme = _config.Theme.Value;
        _animations.ApplyThemeMotion(in theme);

        if (_pipeline is not null)
        {
            _pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        }

        var shellHandle = _config.StyleCache.GetOrCreate(in theme, GalleryStyleKey, theme.Alias, 0u, GenerateShellStyles);
        if (_config.StyleCache.TryGetSheet(shellHandle, out var shellSheet) && shellSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(_arena, shellSheet);
        }

        AntdThemeRegistry.ApplyFoundationTheme(_arena, _shellNode, in theme, _config.StyleCache);
        DataDisplayThemeRegistry.ApplyDataDisplayTheme(_arena, _shellNode, in theme, _config.StyleCache);
        FeedbackThemeRegistry.ApplyFeedbackTheme(_arena, _shellNode, in theme, _config.StyleCache);

        for (var i = 0; i < _ownedComponents.Count; i++)
        {
            if (_ownedComponents[i] is IAntdThemedComponent themed)
            {
                themed.ApplyTheme(_arena, _config);
            }
        }

        UpdateTokenSummaryText(in theme);
        StyleResolver.ResolveTree(_arena, _shellNode);
        if (_arena.IsAlive(_overlays.OverlayLayerRoot))
        {
            StyleResolver.ResolveTree(_arena, _overlays.OverlayLayerRoot);
        }
        _arena.MarkDirty(_shellNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    /// <summary>Updates viewport bounds on all anchored popups and corner notification hosts after a window resize.</summary>
    public void UpdateViewport(float width, float height)
    {
        var rect = new LayoutRect(0f, 0f, width, height);
        if (_messageHost is not null) _messageHost.ViewportWidth = width;
        if (_notificationHost is not null) _notificationHost.ViewportRect = rect;
        if (_tooltip is not null) _tooltip.ViewportRect = rect;
        if (_popover is not null) _popover.ViewportRect = rect;
        if (_backendSelect is not null) _backendSelect.ViewportRect = rect;
        _overlays.RepositionAll(rect);
    }

    /// <summary>Synchronizes virtualized table rows and updates the mounted-node telemetry label.</summary>
    public void SyncAfterLayout()
    {
        _virtualTable?.SyncWithLayout();
        if (_virtualTable?.VirtualList is { } vl && !_tableMetaNode.IsNone && _arena.IsAlive(_tableMetaNode))
        {
            _arena.SetText(_tableMetaNode, $"10,000 rows | Mounted: {vl.MountedItemCount} | Arena: {_arena.ActiveCount}");
        }
    }

    /// <summary>Updates the live telemetry status label in the header bar.</summary>
    public void UpdateHeaderTelemetry(string text)
    {
        if (!_themeStatusNode.IsNone && _arena.IsAlive(_themeStatusNode))
        {
            _arena.SetText(_themeStatusNode, text);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        for (var i = _ownedComponents.Count - 1; i >= 0; i--)
        {
            var comp = _ownedComponents[i];
            try
            {
                comp.Unmount(_arena);
            }
            finally
            {
                comp.Dispose();
            }
        }
        _ownedComponents.Clear();

        if (!_shellNode.IsNone && _arena.IsAlive(_shellNode))
        {
            _arena.DestroySubtree(_shellNode);
        }
        _shellNode = NodeId.None;
    }

    private ThemeConfig BuildThemeConfig()
    {
        IReadOnlyList<IThemeAlgorithm> algorithms = _themeMode switch
        {
            GalleryThemeMode.Dark => [ThemeAlgorithm.Dark],
            GalleryThemeMode.DarkCompact => [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            _ => [ThemeAlgorithm.Default]
        };

        return new ThemeConfig
        {
            Algorithms = algorithms,
            Token = new SeedTokenPatch
            {
                ColorPrimary = _primaryColor,
                Motion = _motionEnabled
            }
        };
    }

    private void MountShell(NodeId hostRoot)
    {
        var shell = _arena.CreateNode(ElementTag.Div, "GalleryShell");
        StyleResolver.SetNodeScope(_arena, shell, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(shell, ClassShell, true);
        _arena.AppendChild(hostRoot, shell);
        _shellNode = shell;

        // 1. Live Theme Editor Bar
        MountThemeEditorBar(shell);

        // 2. Row 1: Basic Components + Form & Controls
        var topRow = Track(new AntRow
        {
            GutterHorizontal = 12f,
            GutterVertical = 12f,
            Wrap = false,
            Children =
            [
                new AntCol
                {
                    Span = 12,
                    Children = [BuildBasicCard()]
                },
                new AntCol
                {
                    Span = 12,
                    Children = [BuildFormCard()]
                }
            ]
        });
        topRow.Mount(_arena, shell);

        // 3. Row 2: Feedback & Motion + Data Display (10,000-Row Virtual Table & Tabs)
        var bottomRow = Track(new AntRow
        {
            GutterHorizontal = 12f,
            GutterVertical = 12f,
            Wrap = false,
            Children =
            [
                new AntCol
                {
                    Span = 10,
                    Children = [BuildFeedbackCard()]
                },
                new AntCol
                {
                    Span = 14,
                    Children = [BuildDataDisplayCard()]
                }
            ]
        });
        bottomRow.Mount(_arena, shell);

        // 3b. Row 3: M11 Native GPU Vector & Extended Ant Design Showcase (Icons, Vector Progress, QRCode, Steps, Segmented, Rate, Slider, Pagination)
        var extendedRow = Track(new AntRow
        {
            GutterHorizontal = 12f,
            GutterVertical = 12f,
            Wrap = false,
            Children =
            [
                new AntCol
                {
                    Span = 12,
                    Children = [BuildVectorAndFeedbackShowcaseCard()]
                },
                new AntCol
                {
                    Span = 12,
                    Children = [BuildNavigationAndEntryShowcaseCard()]
                }
            ]
        });
        extendedRow.Mount(_arena, shell);

        // 4. Portal hosts (Modal, Message, Notification)
        _modal = Track(new AntModal
        {
            OverlayManager = _overlays,
            Title = "Ant Design v5 Modal (PortalOverlayManager)",
            BodyText = "Centered modal rendered on the hardware Vulkan GPU RepaintBoundary overlay layer with backdrop, focus restore, and Escape dismissal.",
            OkText = "Confirm",
            CancelText = "Cancel",
            Closable = true,
            MaskClosable = true,
            Keyboard = true,
            OnOk = () =>
            {
                if (_modal is not null) _modal.Open = false;
                _messageApi?.Success("Modal confirmed!");
            },
            OnCancel = () => _messageApi?.Info("Modal closed")
        });
        _modal.Mount(_arena, shell);

        _messageHost = Track(new AntMessageHost
        {
            OverlayManager = _overlays,
            TimeProvider = _clock,
            MaxCount = 3,
            ViewportWidth = 1280f
        });
        _messageHost.Mount(_arena, shell);
        _messageApi = new AntMessage(_messageHost);

        _notificationHost = Track(new AntNotificationHost
        {
            OverlayManager = _overlays,
            TimeProvider = _clock,
            ViewportRect = new LayoutRect(0f, 0f, 1280f, 900f)
        });
        _notificationHost.Mount(_arena, shell);
        _notificationApi = new AntNotification(_notificationHost);
    }

    private void MountThemeEditorBar(NodeId shell)
    {
        var bar = _arena.CreateNode(ElementTag.Div, "ThemeEditorBar");
        StyleResolver.SetNodeScope(_arena, bar, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(bar, ClassEditorBar, true);
        _arena.AppendChild(shell, bar);

        ref var barExt = ref LayoutStyleTable.Edit(_arena, bar);
        barExt.HasJustifyContent = true;
        barExt.JustifyContent = JustifyContent.SpaceBetween;
        barExt.HasAlignItems = true;
        barExt.AlignItems = AlignItems.Center;
        barExt.HasFlexShrink = true;
        barExt.FlexShrink = 0f;

        // Brand title & active theme tags
        var leftGroup = CreateScopedDiv(bar, ClassEditorGroup, "BrandGroup");
        var title = Track(new AntTitle { Level = 5, Text = "WowUI AntD v5", Pipeline = _pipeline });
        title.Mount(_arena, leftGroup);
        ref var titleExt = ref LayoutStyleTable.Edit(_arena, title.RootNode);
        titleExt.HasFlexShrink = true;
        titleExt.FlexShrink = 0f;
        titleExt.MinWidth = LayoutLength.Px(148f);

        _activeThemeTag = Track(new AntTag { Text = "Light", Color = AntTagColor.Primary });
        _activeThemeTag.Mount(_arena, leftGroup);

        _primaryHexTag = Track(new AntTag { Text = "#1677FF", CustomColor = _primaryColor });
        _primaryHexTag.Mount(_arena, leftGroup);

        // Theme Mode buttons + Brand Color presets + Motion Switch
        var centerGroup = CreateScopedDiv(bar, ClassEditorGroup, "ControlsGroup");

        _btnLight = Track(new AntButton
        {
            Text = "Light",
            Type = AntButtonType.Primary,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(GalleryThemeMode.Light)
        });
        _btnLight.Mount(_arena, centerGroup);

        _btnDark = Track(new AntButton
        {
            Text = "Dark",
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(GalleryThemeMode.Dark)
        });
        _btnDark.Mount(_arena, centerGroup);

        _btnCompact = Track(new AntButton
        {
            Text = "Dark + Compact",
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(GalleryThemeMode.DarkCompact)
        });
        _btnCompact.Mount(_arena, centerGroup);

        AddColorPresetButton(centerGroup, "Blue", "#1677FF");
        AddColorPresetButton(centerGroup, "Purple", "#722ED1");
        AddColorPresetButton(centerGroup, "Cyan", "#13C2C2");

        var motionLabel = _arena.CreateNode(ElementTag.Text, "MotionLabel");
        StyleResolver.SetNodeScope(_arena, motionLabel, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(motionLabel, ClassEditorLabel, true);
        _arena.SetText(motionLabel, "Motion");
        _arena.AppendChild(centerGroup, motionLabel);

        _motionSwitch = Track(new AntSwitch
        {
            Checked = _motionEnabled,
            Size = AntSwitchSize.Default,
            Animations = _animations,
            Config = _config,
            CheckedChanged = enabled => SetTheme(_themeMode, motion: enabled)
        });
        _motionSwitch.Mount(_arena, centerGroup);

        // Right telemetry summary
        _themeStatusNode = _arena.CreateNode(ElementTag.Text, "ThemeStatus");
        StyleResolver.SetNodeScope(_arena, _themeStatusNode, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(_themeStatusNode, ClassFooterNote, true);
        _arena.SetText(_themeStatusNode, "51 Tokens | 70 Components");
        _arena.AppendChild(bar, _themeStatusNode);
    }

    private void AddColorPresetButton(NodeId parent, string label, string hex)
    {
        var color = ColorRgba.FromHex(hex);
        var btn = Track(new AntButton
        {
            Text = label,
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(_themeMode, primaryColor: color)
        });
        btn.Mount(_arena, parent);

        var swatch = _arena.CreateNode(ElementTag.Span, $"Swatch:{label}");
        StyleResolver.SetNodeScope(_arena, swatch, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(swatch, ClassSwatch, true);
        StyleResolver.SetInlineStyle(_arena, swatch, new StyleDeclaration { Background = color });
        _arena.InsertBefore(btn.RootNode, swatch, btn.LabelNode);
    }

    private AntCard BuildBasicCard()
    {
        return Track(new AntCard
        {
            Title = "Basic · Buttons, Typography, Tags & Badges",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disposables) =>
            {
                var badge = Track(new AntBadge { Status = AntBadgeStatus.Success, Text = "M7-02 + M7-05" });
                badge.Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disposables) =>
            {
                var strongText = Track(new AntText { Text = "Strong", Strong = true, Pipeline = _pipeline });
                var col = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntButton { Text = "Primary", Type = AntButtonType.Primary, Size = AntButtonSize.Small, Animations = _animations, Config = _config, OnClick = () => _messageApi?.Info("Primary button clicked (Wave)") }),
                                Track(new AntButton { Text = "Default", Type = AntButtonType.Default, Size = AntButtonSize.Small, Animations = _animations, Config = _config }),
                                Track(new AntButton { Text = "Dashed", Type = AntButtonType.Dashed, Size = AntButtonSize.Small, Animations = _animations, Config = _config }),
                                Track(new AntButton { Text = "Danger", Type = AntButtonType.Primary, Danger = true, Size = AntButtonSize.Small, Animations = _animations, Config = _config }),
                                Track(new AntButton { Text = "Text", Type = AntButtonType.Text, Size = AntButtonSize.Small, Animations = _animations, Config = _config }),
                                Track(new AntButton { Text = "Link", Type = AntButtonType.Link, Size = AntButtonSize.Small, Animations = _animations, Config = _config })
                            ]
                        },
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntTag { Text = "Primary", Color = AntTagColor.Primary }),
                                Track(new AntTag { Text = "Success", Color = AntTagColor.Success }),
                                Track(new AntTag { Text = "Warning", Color = AntTagColor.Warning }),
                                Track(new AntTag { Text = "Error", Color = AntTagColor.Error }),
                                Track(new AntTag { Text = "Processing", Color = AntTagColor.Processing }),
                                Track(new AntTag { Text = "Custom", CustomColor = ColorRgba.FromHex("#722ED1") }),
                                Track(new AntTag { Text = "Closable", Color = AntTagColor.Default, Closable = true }),
                                Track(new AntCheckableTag { Text = "Checkable", Checked = true })
                            ]
                        },
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Children =
                            [
                                Track(new AntBadge
                                {
                                    Count = 128,
                                    OverflowCount = 99,
                                    DefaultSlot = (ref ComponentMountContext bctx, NodeId bparent, NodeId bbefore, ref DisposableBag _) =>
                                    {
                                        var box = bctx.CreateElement(ElementTag.Div, "InboxBadgeTarget");
                                        StyleResolver.SetNodeScope(bctx.Arena, box, GalleryStyleKey.ScopeId);
                                        bctx.Arena.ToggleClass(box, ClassBadgeBox, true);
                                        bctx.Arena.SetText(box, "Inbox");
                                        bctx.AttachChild(bparent, box, bbefore);
                                    }
                                }),
                                Track(new AntBadge
                                {
                                    Dot = true,
                                    DefaultSlot = (ref ComponentMountContext bctx, NodeId bparent, NodeId bbefore, ref DisposableBag _) =>
                                    {
                                        var box = bctx.CreateElement(ElementTag.Div, "DotBadgeTarget");
                                        StyleResolver.SetNodeScope(bctx.Arena, box, GalleryStyleKey.ScopeId);
                                        bctx.Arena.ToggleClass(box, ClassBadgeBox, true);
                                        bctx.Arena.SetText(box, "Alerts");
                                        bctx.AttachChild(bparent, box, bbefore);
                                    }
                                }),
                                Track(new AntBadge { Status = AntBadgeStatus.Success, Text = "Online" }),
                                Track(new AntBadge { Status = AntBadgeStatus.Processing, Text = "Running" }),
                                Track(new AntBadge { Status = AntBadgeStatus.Warning, Text = "Warn" })
                            ]
                        },
                        Track(new AntDivider { Text = "Typography", Orientation = AntDividerOrientation.Left, Plain = true }),
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                strongText,
                                Track(new AntText { Text = "Secondary", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                                Track(new AntText { Text = "Success", Type = AntTypographyType.Success, Pipeline = _pipeline }),
                                Track(new AntText { Text = "Warning", Type = AntTypographyType.Warning, Pipeline = _pipeline }),
                                Track(new AntText { Text = "Danger", Type = AntTypographyType.Danger, Pipeline = _pipeline }),
                                Track(new AntText { Text = "NativeAOT", Code = true, Pipeline = _pipeline })
                            ]
                        }
                    ]
                });
                col.Mount(ctx.Arena, parent, before);
                // Bold glyphs are wider than regular-weight intrinsic measure; reserve a small buffer so "Strong" stays single-line.
                if (!strongText.RootNode.IsNone)
                {
                    ref var strongExt = ref LayoutStyleTable.Edit(ctx.Arena, strongText.RootNode);
                    strongExt.MinWidth = LayoutLength.Px(56f);
                }
            }
        });
    }

    private AntCard BuildFormCard()
    {
        _formController = new AntFormController();
        var projectInput = Track(new AntInput
        {
            Clipboard = _clipboard,
            Value = "WowUI Native GPU",
            Placeholder = "Project name",
            AllowClear = true,
            Size = AntControlSize.Small,
            Config = _config
        });
        var workerCount = Track(new AntInputNumber
        {
            Clipboard = _clipboard,
            Value = 8,
            Min = 1,
            Max = 64,
            Step = 1,
            Size = AntControlSize.Small,
            Config = _config
        });
        _backendSelect = Track(new AntSelect<string>
        {
            OverlayManager = _overlays,
            ViewportRect = new LayoutRect(0f, 0f, 1280f, 900f),
            Size = AntControlSize.Small,
            AllowClear = false,
            ShowSearch = true,
            Config = _config,
            Options =
            [
                new AntSelectOption<string>("vulkan", "Vulkan (Avalonia.NImpeller)"),
                new AntSelectOption<string>("metal", "Metal (macOS / iOS)"),
                new AntSelectOption<string>("webgpu", "WebGPU (Browser WASM)")
            ],
            Value = "vulkan"
        });

        var projectItem = Track(new AntFormItem<string>
        {
            Name = "project",
            Label = "Project",
            ValueGetter = () => projectInput.Value,
            ValueSetter = v => projectInput.Value = v ?? string.Empty,
            InitialValue = "WowUI Native GPU",
            Rules = [FormRules.Required<string>("Project name is required")],
            Control = projectInput,
            Config = _config
        });

        var workersItem = Track(new AntFormItem<double?>
        {
            Name = "workers",
            Label = "Workers",
            ValueGetter = () => workerCount.Value,
            ValueSetter = v => workerCount.Value = v,
            InitialValue = 8,
            Control = workerCount,
            Config = _config
        });

        var backendItem = Track(new AntFormItem<string?>
        {
            Name = "backend",
            Label = "Renderer",
            ValueGetter = () => _backendSelect.Value,
            ValueSetter = v => _backendSelect.Value = v,
            InitialValue = "vulkan",
            Control = _backendSelect,
            Config = _config
        });

        _demoForm = Track(new AntForm(_formController)
        {
            Layout = AntFormLayout.Horizontal,
            LabelWidth = 82f,
            Config = _config,
            Children = [projectItem, workersItem, backendItem]
        });

        return Track(new AntCard
        {
            Title = "Form · Input, Number, Select, Checkbox, Radio & Switch",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disposables) =>
            {
                var validateBtn = Track(new AntButton
                {
                    Text = "Validate",
                    Type = AntButtonType.Link,
                    Size = AntButtonSize.Small,
                    Animations = _animations,
                    Config = _config,
                    OnClick = () =>
                    {
                        var ok = _demoForm.Submit();
                        if (ok) _messageApi?.Success("Form validation passed!");
                        else _messageApi?.Error("Please check required fields");
                    }
                });
                validateBtn.Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disposables) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        _demoForm,
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntCheckbox { Label = "Native AOT", Checked = true, Animations = _animations, Config = _config }),
                                Track(new AntCheckbox { Label = "Partial", Indeterminate = true, Animations = _animations, Config = _config }),
                                Track(new AntRadioGroup<string>
                                {
                                    OptionType = AntRadioOptionType.Button,
                                    ButtonStyle = AntRadioButtonStyle.Solid,
                                    FocusManager = _focus,
                                    Config = _config,
                                    Options =
                                    [
                                        new AntRadioOption<string>("dev", "Dev"),
                                        new AntRadioOption<string>("prod", "Prod")
                                    ],
                                    Value = "prod"
                                }),
                                Track(new AntSwitch
                                {
                                    Checked = true,
                                    Size = AntSwitchSize.Default,
                                    Animations = _animations,
                                    Config = _config
                                }),
                                Track(new AntText { Text = "GPU Active", Type = AntTypographyType.Secondary, Pipeline = _pipeline })
                            ]
                        }
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildFeedbackCard()
    {
        return Track(new AntCard
        {
            Title = "Feedback · Modal, Toast, Notify, Popover, Tooltip & Spin",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disposables) =>
            {
                _popover = Track(new AntPopover
                {
                    OverlayManager = _overlays,
                    TimeProvider = _clock,
                    Trigger = AntPopoverTrigger.Click,
                    Title = "Overlay Popover",
                    ContentText = "Anchored via OverlayPositioner with AutoFlip & click-outside dismissal.",
                    Placement = OverlayPlacement.Top,
                    ViewportRect = new LayoutRect(0f, 0f, 1280f, 900f),
                    DefaultSlot = (ref ComponentMountContext pctx, NodeId pparent, NodeId pbefore, ref DisposableBag _) =>
                    {
                        var btn = Track(new AntButton { Text = "Popover", Type = AntButtonType.Default, Size = AntButtonSize.Small, Animations = _animations, Config = _config });
                        btn.Mount(pctx.Arena, pparent, pbefore);
                    }
                });

                _tooltip = Track(new AntTooltip
                {
                    OverlayManager = _overlays,
                    TimeProvider = _clock,
                    Title = "12-placement Tooltip with AutoFlip",
                    Placement = OverlayPlacement.Top,
                    ViewportRect = new LayoutRect(0f, 0f, 1280f, 900f),
                    DefaultSlot = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                    {
                        var btn = Track(new AntButton { Text = "Tooltip", Type = AntButtonType.Dashed, Size = AntButtonSize.Small, Animations = _animations, Config = _config });
                        btn.Mount(tctx.Arena, tparent, tbefore);
                    }
                });

                _spinSmall = Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Small, Spinning = true });
                _spinDefault = Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Default, Spinning = true, Tip = "Loading..." });
                _spinLarge = Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Large, Spinning = true });
                _spinOverlay = Track(new AntSpin
                {
                    AnimationController = _animations,
                    Size = AntSpinSize.Small,
                    Spinning = true,
                    Tip = "Syncing GPU",
                    DefaultSlot = (ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag _) =>
                    {
                        var box = sctx.CreateElement(ElementTag.Div, "SpinContentBox");
                        StyleResolver.SetNodeScope(sctx.Arena, box, GalleryStyleKey.ScopeId);
                        sctx.Arena.ToggleClass(box, ClassSpinPreviewBox, true);
                        sctx.Arena.SetText(box, "Protected Card Content");
                        sctx.AttachChild(sparent, box, sbefore);
                    }
                });

                var highlightList = Track(new AntList<string, string>
                {
                    Bordered = true,
                    Split = true,
                    Size = AntListSize.Small,
                    KeySelector = static s => s,
                    TextSelector = static s => s,
                    Items =
                    [
                        "Zero-Reflection Native AOT (0 IL warnings)",
                        "Avalonia.NImpeller Vulkan Hardware Pipeline",
                        "22 AntD v5 [DesignToken] Component Tokens"
                    ]
                });

                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntButton
                                {
                                    Text = "Open Modal",
                                    Type = AntButtonType.Primary,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    Config = _config,
                                    OnClick = () => { if (_modal is not null) _modal.Open = true; }
                                }),
                                Track(new AntButton
                                {
                                    Text = "Message",
                                    Type = AntButtonType.Default,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    Config = _config,
                                    OnClick = () => _messageApi?.Success("AntMessage toast queued!")
                                }),
                                Track(new AntButton
                                {
                                    Text = "Notify",
                                    Type = AntButtonType.Default,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    Config = _config,
                                    OnClick = () => _notificationApi?.Info("WowUI Gallery", "4-corner AntNotification card active.")
                                }),
                                _popover,
                                _tooltip
                            ]
                        },
                        Track(new AntDivider { Text = "Spin (@keyframes) & List", Orientation = AntDividerOrientation.Left, Plain = true }),
                        new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Large,
                            Align = AntSpaceAlign.Center,
                            Children = [_spinSmall, _spinDefault, _spinLarge, _spinOverlay]
                        },
                        highlightList
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildDataDisplayCard()
    {
        var tableRows = CreateTenThousandRows();
        _virtualTable = Track(new AntTable<GalleryTableRow, int>
        {
            KeySelector = static r => r.Id,
            RowHeight = 34f,
            BodyHeight = 204f,
            Overscan = 2,
            Bordered = true,
            Zebra = true,
            Size = AntTableSize.Small,
            Columns =
            [
                new AntTableColumn<GalleryTableRow>
                {
                    Key = "id",
                    Title = "ID",
                    Width = 74f,
                    TextSelector = static r => r.Id.ToString(CultureInfo.InvariantCulture),
                    Comparer = Comparer<GalleryTableRow>.Create(static (a, b) => a.Id.CompareTo(b.Id))
                },
                new AntTableColumn<GalleryTableRow>
                {
                    Key = "component",
                    Title = "Component",
                    TextSelector = static r => r.Component,
                    Comparer = Comparer<GalleryTableRow>.Create(static (a, b) => string.Compare(a.Component, b.Component, StringComparison.Ordinal))
                },
                new AntTableColumn<GalleryTableRow>
                {
                    Key = "category",
                    Title = "Category",
                    Width = 118f,
                    TextSelector = static r => r.Category
                },
                new AntTableColumn<GalleryTableRow>
                {
                    Key = "status",
                    Title = "Status",
                    Width = 104f,
                    TextSelector = static r => r.Status
                }
            ],
            DataSource = tableRows
        });

        _dataTabs = Track(new AntTabs
        {
            TabType = AntTabType.Line,
            ActiveKey = "table",
            FocusManager = _focus,
            Items =
            [
                new AntTabItem
                {
                    Key = "table",
                    Label = "Virtual Table (10,000 rows)",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                    {
                        _virtualTable.Mount(tctx.Arena, tparent, tbefore);
                    }
                },
                new AntTabItem
                {
                    Key = "categories",
                    Label = "AntD 70 Catalog",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                    {
                        var catalog = Track(new AntList<string, string>
                        {
                            Bordered = true,
                            Split = true,
                            Size = AntListSize.Small,
                            HeaderText = "Ant Design v5/v6 Full Coverage (70 Components · 101 .wowui)",
                            KeySelector = static s => s,
                            TextSelector = static s => s,
                            Items =
                            [
                                "General (4): Button, FloatButton, Icon (68 GPU Vectors), Typography",
                                "Layout (7): Divider, Flex, Grid, Layout, Masonry, Space, Splitter",
                                "Navigation (7): Anchor, Breadcrumb, Dropdown, Menu, Pagination, Steps, Tabs",
                                "Data Entry (18): AutoComplete, Cascader, Checkbox, ColorPicker, DatePicker, Form, Input, InputNumber, Mentions, Radio, Rate, Select, Slider, Switch, TimePicker, Transfer, TreeSelect, Upload",
                                "Data Display (20): Avatar, Badge, Calendar, Card, Carousel, Collapse, Descriptions, Empty, Image, List, Popover, QRCode, Segmented, Statistic, Table, Tag, Timeline, Tooltip, Tour, Tree",
                                "Feedback (11): Alert, Drawer, Message, Modal, Notification, Popconfirm, Progress, Result, Skeleton, Spin, Watermark",
                                "Other (3): Affix, App, ConfigProvider"
                            ]
                        });
                        catalog.Mount(tctx.Arena, tparent, tbefore);
                    }
                },
                new AntTabItem
                {
                    Key = "tokens",
                    Label = "Live Tokens",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                    {
                        var summary = tctx.CreateElement(ElementTag.Text, "TokenSummary");
                        StyleResolver.SetNodeScope(tctx.Arena, summary, GalleryStyleKey.ScopeId);
                        tctx.Arena.ToggleClass(summary, ClassFooterNote, true);
                        tctx.AttachChild(tparent, summary, tbefore);
                        _tokenSummaryNode = summary;
                        var theme = _config.Theme.Value;
                        UpdateTokenSummaryText(in theme);
                    }
                }
            ]
        });

        return Track(new AntCard
        {
            Title = "Data Display · Tabs & Virtualized Table",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var meta = ctx.CreateElement(ElementTag.Text, "TableMeta");
                StyleResolver.SetNodeScope(ctx.Arena, meta, GalleryStyleKey.ScopeId);
                ctx.Arena.ToggleClass(meta, ClassFooterNote, true);
                ctx.Arena.SetText(meta, "10,000 rows | VirtualListHost");
                ctx.AttachChild(parent, meta, before);
                _tableMetaNode = meta;
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _dataTabs.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildVectorAndFeedbackShowcaseCard()
    {
        return Track(new AntCard
        {
            Title = "Vector Graphics · Icon, Progress Arcs, QRCode & Alert",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Middle,
                            Children =
                            [
                                Track(new AntProgress { Type = AntProgressType.Circle, Percent = 78f, Size = 62f }),
                                Track(new AntProgress { Type = AntProgressType.Dashboard, Percent = 64f, Size = 62f }),
                                Track(new AntQRCode { Value = "https://ant.design", Size = 66f, ErrorLevel = AntQrErrorLevel.M }),
                                Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                Track(new AntIcon { Name = AntIconName.Home, Size = 16f }),
                                                Track(new AntIcon { Name = AntIconName.Setting, Size = 16f }),
                                                Track(new AntIcon { Name = AntIconName.HeartFilled, Size = 16f, Color = ColorRgba.FromHex("#EB2F96") }),
                                                Track(new AntIcon { Name = AntIconName.StarFilled, Size = 16f, Color = ColorRgba.FromHex("#FADB14") }),
                                                Track(new AntIcon { Name = AntIconName.CheckCircleFilled, Size = 16f, Color = ColorRgba.FromHex("#52C41A") }),
                                                Track(new AntIcon { Name = AntIconName.CloudUpload, Size = 16f, Color = ColorRgba.FromHex("#1677FF") })
                                            ]
                                        }),
                                        Track(new AntAvatarGroup
                                        {
                                            MaxCount = 3,
                                            Size = AntAvatarSize.Small,
                                            Items =
                                            [
                                                new AntAvatarItem("a", Text: "W", BackgroundColor: ColorRgba.FromHex("#1677FF")),
                                                new AntAvatarItem("b", Text: "O", BackgroundColor: ColorRgba.FromHex("#722ED1")),
                                                new AntAvatarItem("c", Text: "U", BackgroundColor: ColorRgba.FromHex("#13C2C2")),
                                                new AntAvatarItem("d", Text: "I"),
                                                new AntAvatarItem("e", Text: "A")
                                            ]
                                        })
                                    ]
                                }),
                                Track(new AntStatistic { Title = "AntD", Value = 70m, Suffix = "/ 70" })
                            ]
                        }),
                        Track(new AntAlert
                        {
                            Type = AntAlertType.Info,
                            Message = "101 .wowui components compiled zero-reflection for Native AOT & Vulkan GPU.",
                            ShowIcon = true
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildNavigationAndEntryShowcaseCard()
    {
        return Track(new AntCard
        {
            Title = "Navigation & Entry · Steps, Segmented, Rate, Slider & Pagination",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntBreadcrumb
                        {
                            Items =
                            [
                                new AntBreadcrumbItem("Home", Icon: AntIconName.Home),
                                new AntBreadcrumbItem("AntDesign"),
                                new AntBreadcrumbItem("Overview (70)")
                            ]
                        }),
                        Track(new AntSteps
                        {
                            Current = 1,
                            Size = AntStepsSize.Small,
                            Items =
                            [
                                new AntStepItem("Tokens"),
                                new AntStepItem("Components"),
                                new AntStepItem("Native AOT")
                            ]
                        }),
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Middle,
                            Children =
                            [
                                Track(new AntSegmented
                                {
                                    Options =
                                    [
                                        new AntSegmentedOption("day", "Daily"),
                                        new AntSegmentedOption("week", "Weekly"),
                                        new AntSegmentedOption("month", "Monthly")
                                    ]
                                }),
                                Track(new AntRate { DefaultValue = 4.5f, AllowHalf = true }),
                                Track(new AntSlider { DefaultValue = 65f, TrackLengthPx = 120f })
                            ]
                        }),
                        Track(new AntPagination { Total = 70, DefaultCurrent = 2, DefaultPageSize = 10, Size = AntPaginationSize.Small })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private void SyncEditorState()
    {
        if (_btnLight is not null) _btnLight.Type = _themeMode == GalleryThemeMode.Light ? AntButtonType.Primary : AntButtonType.Default;
        if (_btnDark is not null) _btnDark.Type = _themeMode == GalleryThemeMode.Dark ? AntButtonType.Primary : AntButtonType.Default;
        if (_btnCompact is not null) _btnCompact.Type = _themeMode == GalleryThemeMode.DarkCompact ? AntButtonType.Primary : AntButtonType.Default;
        if (_motionSwitch is not null && _motionSwitch.Checked != _motionEnabled) _motionSwitch.Checked = _motionEnabled;
        if (_activeThemeTag is not null)
        {
            _activeThemeTag.Text = _themeMode switch
            {
                GalleryThemeMode.Dark => "Dark",
                GalleryThemeMode.DarkCompact => "Dark + Compact",
                _ => "Light"
            };
        }
        if (_primaryHexTag is not null)
        {
            _primaryHexTag.Text = _primaryColor.ToHex();
            _primaryHexTag.CustomColor = _primaryColor;
        }
    }

    private void UpdateTokenSummaryText(in ResolvedTheme theme)
    {
        if (_tokenSummaryNode.IsNone || !_arena.IsAlive(_tokenSummaryNode))
        {
            return;
        }
        var a = theme.Alias;
        _arena.SetText(
            _tokenSummaryNode,
            $"Primary={a.ColorPrimary.ToHex()} | Container={a.ColorBgContainer.ToHex()} | Layout={a.ColorBgLayout.ToHex()} | ControlH={a.ControlHeight:0}px | Radius={a.BorderRadius:0}px | Motion={(a.Map.Seed.Motion ? "ON" : "OFF")}");
    }

    private NodeId CreateScopedDiv(NodeId parent, ushort classAtom, string debugName)
    {
        var node = _arena.CreateNode(ElementTag.Div, debugName);
        StyleResolver.SetNodeScope(_arena, node, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(node, classAtom, true);
        _arena.AppendChild(parent, node);
        return node;
    }

    private T Track<T>(T component) where T : WowComponent
    {
        _ownedComponents.Add(component);
        return component;
    }

    private static GalleryTableRow[] CreateTenThousandRows()
    {
        string[] components =
        [
            "AntButton", "AntTypography", "AntSpace", "AntDivider", "AntFlex", "AntRow / AntCol",
            "AntInput", "AntInputNumber", "AntCheckbox", "AntRadio", "AntSwitch", "AntSelect", "AntForm",
            "AntModal", "AntMessage", "AntNotification", "AntTooltip", "AntPopover", "AntSpin",
            "AntTable", "AntList", "AntTabs", "AntCard", "AntTag", "AntBadge"
        ];
        string[] categories = ["Basic", "Form", "Feedback", "Data Display"];
        string[] statuses = ["Verified", "AOT Ready", "GPU Live", "Zero-Alloc"];

        var rows = new GalleryTableRow[10_000];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = new GalleryTableRow(
                Id: i + 1,
                Component: $"{components[i % components.Length]} #{i + 1:D5}",
                Category: categories[i % categories.Length],
                Status: statuses[i % statuses.Length]);
        }
        return rows;
    }

    private static ResolvedStyleSheet GenerateShellStyles(in AliasToken alias)
    {
        var css = new StyleSheetBuilder(GalleryStyleKey.ScopeId);

        css.Rule(ClassShell)
            .FlexColumn()
            .Gap(alias.MarginSM)
            .Padding(alias.PaddingSM)
            .Background(alias.ColorBgLayout)
            .Color(alias.ColorText)
            .FontSize(alias.FontSize)
            .LineHeight(alias.LineHeight);

        css.Rule(ClassEditorBar)
            .FlexRow()
            .AlignCenter()
            .Gap(alias.MarginSM)
            .Padding(alias.PaddingXS, alias.Padding)
            .Background(alias.ColorBgContainer)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadiusLG)
            .BoxShadow(alias.BoxShadowTertiary);

        css.Rule(ClassEditorGroup)
            .FlexRow()
            .AlignCenter()
            .Gap(alias.MarginXS);

        css.Rule(ClassEditorLabel)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassBadgeBox)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(4f, 10f)
            .Background(alias.ColorFillTertiary)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius)
            .Color(alias.ColorText)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassSwatch)
            .Width(10f)
            .Height(10f)
            .BorderRadius(5f)
            .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Px(4f), CssLength.Zero, CssLength.Zero));

        css.Rule(ClassSpinPreviewBox)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(172f)
            .Height(58f)
            .Background(alias.ColorFillQuaternary)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassFooterNote)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM);

        return css.Build();
    }
}
