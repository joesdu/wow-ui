using System.Globalization;
using System.Numerics;
using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Lucide.Icons;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    private void MountOverviewPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Ant Design Ecosystem Overview",
            "70 Core AntD (102 .wowui) · 42 Charts + Container · 12 Web3 + Provider · 16 X AI + Provider · Pure-C# Native AOT + Vulkan GPU",
            "Full Ecosystem");

        // Row 1: Basic highlights + Form & Controls highlights
        var topRow = Track(new AntRow
        {
            GutterHorizontal = 14f,
            GutterVertical = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol { Span = 12, Children = [BuildOverviewBasicCard()] }),
                Track(new AntCol { Span = 12, Children = [BuildOverviewFormCard()] })
            ]
        });
        topRow.Mount(_arena, host);

        // Row 2: Feedback highlights + 10,000-Row Virtualized Table & Tabs
        var midRow = Track(new AntRow
        {
            GutterHorizontal = 14f,
            GutterVertical = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol { Span = 10, Children = [BuildOverviewFeedbackCard()] }),
                Track(new AntCol { Span = 14, Children = [BuildOverviewDataDisplayCard()] })
            ]
        });
        midRow.Mount(_arena, host);

        // Row 3: Vector Graphics + Navigation & Entry highlights
        var bottomRow = Track(new AntRow
        {
            GutterHorizontal = 14f,
            GutterVertical = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol { Span = 12, Children = [BuildOverviewVectorCard()] }),
                Track(new AntCol { Span = 12, Children = [BuildOverviewNavEntryCard()] })
            ]
        });
        bottomRow.Mount(_arena, host);

        // Row 4: Ecosystem Live Previews (Charts, Web3, Ant Design X)
        var ecosystemRow = Track(new AntRow
        {
            GutterHorizontal = 14f,
            GutterVertical = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol { Span = 8, Children = [BuildOverviewChartsCard()] }),
                Track(new AntCol { Span = 8, Children = [BuildOverviewWeb3Card()] }),
                Track(new AntCol { Span = 8, Children = [BuildOverviewXCard()] })
            ]
        });
        ecosystemRow.Mount(_arena, host);
    }

    private AntCard BuildOverviewBasicCard()
    {
        return Track(new AntCard
        {
            Title = "Basic · Buttons, Typography, Tags & Badges",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var badge = Track(new AntBadge { Status = AntBadgeStatus.Success, Text = "70 AntD Ready" });
                badge.Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var strongText = Track(new AntText { Text = "Strong", Strong = true, Pipeline = _pipeline });
                var col = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntButton { Text = "Primary", Type = AntButtonType.Primary, Size = AntButtonSize.Small, Animations = _animations, OnClick = () => _messageApi?.Info("Primary button clicked (Wave)") }),
                                Track(new AntButton { Text = "Default", Type = AntButtonType.Default, Size = AntButtonSize.Small, Animations = _animations, OnClick = () => NavigateTo(GalleryPage.General) }),
                                Track(new AntButton { Text = "Dashed", Type = AntButtonType.Dashed, Size = AntButtonSize.Small, Animations = _animations }),
                                Track(new AntButton { Text = "Danger", Type = AntButtonType.Primary, Danger = true, Size = AntButtonSize.Small, Animations = _animations }),
                                Track(new AntButton { Text = "Text", Type = AntButtonType.Text, Size = AntButtonSize.Small, Animations = _animations }),
                                Track(new AntButton { Text = "Link", Type = AntButtonType.Link, Size = AntButtonSize.Small, Animations = _animations, OnClick = () => NavigateTo(GalleryPage.DataEntry) })
                            ]
                        }),
                        Track(new AntSpace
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
                                Track(new AntTag { Text = "Custom", CustomColor = ColorRgba.FromHex("#722ED1") }),
                                Track(new AntTag { Text = "Closable", Color = AntTagColor.Default, Closable = true }),
                                Track(new AntCheckableTag { Text = "Checkable", Checked = true })
                            ]
                        }),
                        Track(new AntSpace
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
                        }),
                        Track(new AntDivider { Text = "Typography", Orientation = AntDividerOrientation.Left, Plain = true }),
                        Track(new AntSpace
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
                        })
                    ]
                });
                col.Mount(ctx.Arena, parent, before);
                // Add top breathing room on the badge row so the negative-offset 99+ pill clears the tag row above.
                var badgeRowNode = ctx.Arena.GetTopology(col.RootNode).FirstChild;
                for (var idx = 0; idx < 2 && !badgeRowNode.IsNone; idx++)
                {
                    badgeRowNode = ctx.Arena.GetTopology(badgeRowNode).NextSibling;
                }
                if (!badgeRowNode.IsNone && ctx.Arena.IsAlive(badgeRowNode))
                {
                    ref var pad = ref ctx.Arena.GetLayoutSpec(badgeRowNode).Padding;
                    pad = new EdgeInsets(10f, pad.Right, pad.Bottom, pad.Left);
                }
                if (!strongText.RootNode.IsNone)
                {
                    ref var strongExt = ref LayoutStyleTable.Edit(ctx.Arena, strongText.RootNode);
                    strongExt.MinWidth = LayoutLength.Px(56f);
                }
            }
        });
    }

    private AntCard BuildOverviewFormCard()
    {
        _formController = new AntFormController();
        _projectInput = Track(new AntInput
        {
            Clipboard = _clipboard,
            ImeBridge = _imeBridge,
            TextMeasurer = _pipeline?.TextMeasurer ?? EstimatedTextMeasurer.Instance,
            Value = "WowUI Native GPU",
            Placeholder = "Project name",
            AllowClear = true,
            Size = AntControlSize.Small
        });
        _inputNumber = Track(new AntInputNumber
        {
            Clipboard = _clipboard,
            TextMeasurer = _pipeline?.TextMeasurer ?? EstimatedTextMeasurer.Instance,
            Value = 8,
            Min = 1,
            Max = 64,
            Step = 1,
            Size = AntControlSize.Small
        });
        _backendSelect = Track(new AntSelect<string>
        {
            OverlayManager = _overlays,
            ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
            Size = AntControlSize.Small,
            AllowClear = false,
            ShowSearch = true,
            Options =
            [
                new AntSelectOption<string>("vulkan", "Vulkan (Avalonia.NImpeller)"),
                new AntSelectOption<string>("metal", "Metal (macOS / iOS)"),
                new AntSelectOption<string>("skwasm", "Skwasm (Browser WASM)")
            ],
            Value = "vulkan"
        });

        var projectItem = Track(new AntFormItem<string>
        {
            Name = "project",
            Label = "Project",
            ValueGetter = () => _projectInput.Value,
            ValueSetter = v => _projectInput.Value = v ?? string.Empty,
            InitialValue = "WowUI Native GPU",
            Rules = [FormRules.Required<string>("Project name is required")],
            Control = _projectInput
        });
        var workersItem = Track(new AntFormItem<double?>
        {
            Name = "workers",
            Label = "Workers",
            ValueGetter = () => _inputNumber.Value,
            ValueSetter = v => _inputNumber.Value = v,
            InitialValue = 8,
            Control = _inputNumber
        });
        var backendItem = Track(new AntFormItem<string?>
        {
            Name = "backend",
            Label = "Renderer",
            ValueGetter = () => _backendSelect.Value,
            ValueSetter = v => _backendSelect.Value = v,
            InitialValue = "vulkan",
            Control = _backendSelect
        });

        _demoForm = Track(new AntForm(_formController)
        {
            Layout = AntFormLayout.Horizontal,
            LabelWidth = 82f,
            Children = [projectItem, workersItem, backendItem]
        });

        return Track(new AntCard
        {
            Title = "Form · Input, Number, Select, Checkbox, Radio & Switch",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var validateBtn = Track(new AntButton
                {
                    Text = "Validate",
                    Type = AntButtonType.Link,
                    Size = AntButtonSize.Small,
                    Animations = _animations,
                    OnClick = () =>
                    {
                        var ok = _demoForm.Submit();
                        if (ok) _messageApi?.Success("Form validation passed!");
                        else _messageApi?.Error("Please check required fields");
                    }
                });
                validateBtn.Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        _demoForm,
                        Track(new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntCheckbox { Label = "Native AOT", Checked = true, Animations = _animations }),
                                Track(new AntCheckbox { Label = "Partial", Indeterminate = true, Animations = _animations }),
                                Track(new AntRadioGroup<string>
                                {
                                    OptionType = AntRadioOptionType.Button,
                                    ButtonStyle = AntRadioButtonStyle.Solid,
                                    FocusManager = _focus,
                                    Options =
                                    [
                                        new AntRadioOption<string>("dev", "Dev"),
                                        new AntRadioOption<string>("prod", "Prod")
                                    ],
                                    Value = "prod"
                                }),
                                Track(new AntSwitch { Checked = true, Size = AntSwitchSize.Default, Animations = _animations }),
                                Track(new AntText { Text = "GPU Active", Type = AntTypographyType.Secondary, Pipeline = _pipeline })
                            ]
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildOverviewFeedbackCard()
    {
        return Track(new AntCard
        {
            Title = "Feedback · Modal, Drawer, Toast, Popover, Tooltip & Spin",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _popover = Track(new AntPopover
                {
                    OverlayManager = _overlays,
                    TimeProvider = _clock,
                    Trigger = AntPopoverTrigger.Click,
                    Title = "Overlay Popover",
                    ContentText = "Anchored via OverlayPositioner with AutoFlip & click-outside dismissal.",
                    Placement = OverlayPlacement.Top,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    DefaultSlot = (ref ComponentMountContext pctx, NodeId pparent, NodeId pbefore, ref DisposableBag _) =>
                    {
                        var btn = Track(new AntButton { Text = "Popover", Type = AntButtonType.Default, Size = AntButtonSize.Small, Animations = _animations });
                        btn.Mount(pctx.Arena, pparent, pbefore);
                    }
                });

                _tooltip = Track(new AntTooltip
                {
                    OverlayManager = _overlays,
                    TimeProvider = _clock,
                    Title = "12-placement Tooltip with AutoFlip",
                    Placement = OverlayPlacement.Top,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    DefaultSlot = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                    {
                        var btn = Track(new AntButton { Text = "Tooltip", Type = AntButtonType.Dashed, Size = AntButtonSize.Small, Animations = _animations });
                        btn.Mount(tctx.Arena, tparent, tbefore);
                    }
                });

                var spinSmall = Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Small, Spinning = true });
                _spinDefault = Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Default, Spinning = true, Tip = "Loading..." });
                var spinLarge = Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Large, Spinning = true });
                var spinOverlay = Track(new AntSpin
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
                        "57 AntD v5/v6 [DesignToken] Component Tokens"
                    ]
                });

                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntButton
                                {
                                    Text = "Modal",
                                    Type = AntButtonType.Primary,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () => { if (_modal is not null) _modal.Open = true; }
                                }),
                                Track(new AntButton
                                {
                                    Text = "Drawer",
                                    Type = AntButtonType.Default,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () => { if (_drawer is not null) _drawer.Open = true; }
                                }),
                                Track(new AntButton
                                {
                                    Text = "Message",
                                    Type = AntButtonType.Default,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () => _messageApi?.Success("AntMessage toast queued via AntApp!")
                                }),
                                Track(new AntButton
                                {
                                    Text = "Notify",
                                    Type = AntButtonType.Default,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () => _notificationApi?.Info("WowUI Gallery", "4-corner AntNotification card active.")
                                }),
                                _popover,
                                _tooltip
                            ]
                        }),
                        Track(new AntDivider { Text = "Spin (@keyframes) & List", Orientation = AntDividerOrientation.Left, Plain = true }),
                        Track(new AntSpace
                        {
                            Direction = AntSpaceDirection.Horizontal,
                            Size = AntSpaceSize.Large,
                            Align = AntSpaceAlign.Center,
                            Children = [spinSmall, _spinDefault, spinLarge, spinOverlay]
                        }),
                        highlightList
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildOverviewDataDisplayCard()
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
                    Width = 112f,
                    TextSelector = static r => r.Category
                },
                new AntTableColumn<GalleryTableRow>
                {
                    Key = "status",
                    Title = "Status",
                    Width = 96f,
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
                            HeaderText = "Ant Design Full Ecosystem Coverage (Core 102 + Charts 42 + Web3 12 + X 16)",
                            KeySelector = static s => s,
                            TextSelector = static s => s,
                            Items =
                            [
                                "General (4): Button, FloatButton, Icon (86 AntD + 2,199 Lucide), Typography",
                                "Layout (7): Divider, Flex, Grid, Layout, Masonry, Space, Splitter",
                                "Navigation (7): Anchor, Breadcrumb, Dropdown, Menu, Pagination, Steps, Tabs",
                                "Data Entry (18): AutoComplete, Cascader, Checkbox, ColorPicker, DatePicker, Form, Input, InputNumber, Mentions, Radio, Rate, Select, Slider, Switch, TimePicker, Transfer, TreeSelect, Upload",
                                "Data Display (20): Avatar, Badge, Calendar, Card, Carousel, Collapse, Descriptions, Empty, Image, List, Popover, QRCode, Segmented, Statistic, Table, Tag, Timeline, Tooltip, Tour, Tree",
                                "Feedback (11): Alert, Drawer, Message, Modal, Notification, Popconfirm, Progress, Result, Skeleton, Spin, Watermark",
                                "Other (3): Affix, App, ConfigProvider",
                                "Charts (42 + Container): 28 Plot Families (33 Classes), 8 Relation Graphs, DotMap, ChartContainer",
                                "Web3 (12 + Provider): ConnectButton/Modal, Connector, Address, BrowserLink, CryptoPrice/Input, TokenSelect, Swap, PayPanel, NftImage/Card",
                                "Ant Design X (16 + Provider): Welcome, Prompts, Conversations, Bubble/List, Sender, Suggestion, Attachments, FileCard, Think, ThoughtChain, Sources, Actions, Notification, CodeHighlighter, Mermaid"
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

    private AntCard BuildOverviewVectorCard()
    {
        return Track(new AntCard
        {
            Title = "Vector Graphics · Icon, Progress Arcs, QRCode & Alert",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _qrCode = Track(new AntQRCode { Value = "https://ant.design", Size = 72f, ErrorLevel = AntQrErrorLevel.M });
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Children =
                            [
                                Track(new AntProgress { Type = AntProgressType.Circle, Percent = 78f, Size = 68f }),
                                Track(new AntProgress { Type = AntProgressType.Dashboard, Percent = 64f, Size = 68f }),
                                _qrCode,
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
                            Message = "102 .wowui components compiled zero-reflection for Native AOT & Vulkan GPU.",
                            ShowIcon = true
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildOverviewNavEntryCard()
    {
        return Track(new AntCard
        {
            Title = "Navigation & Entry · Steps, Segmented, Rate, Slider & Pagination",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _steps = Track(new AntSteps
                {
                    Current = 1,
                    Size = AntStepsSize.Small,
                    Items =
                    [
                        new AntStepItem("Tokens"),
                        new AntStepItem("Components"),
                        new AntStepItem("Native AOT")
                    ]
                });
                _segmented = Track(new AntSegmented
                {
                    Options =
                    [
                        new AntSegmentedOption("day", "Daily"),
                        new AntSegmentedOption("week", "Weekly"),
                        new AntSegmentedOption("month", "Monthly")
                    ]
                });
                _rate = Track(new AntRate { DefaultValue = 4.5f, AllowHalf = true });
                _slider = Track(new AntSlider { DefaultValue = 65f, TrackLengthPx = 120f });
                _pagination = Track(new AntPagination { Total = 70, DefaultCurrent = 2, DefaultPageSize = 10, Size = AntPaginationSize.Small });

                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Middle,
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
                        _steps,
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Wrap = true,
                            Children = [_segmented, _rate, _slider]
                        }),
                        _pagination
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildOverviewChartsCard()
    {
        return Track(new AntCard
        {
            Title = "Charts · 42 GPU Plots",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                Track(new AntButton
                {
                    Text = "Explore →",
                    Type = AntButtonType.Link,
                    Size = AntButtonSize.Small,
                    Animations = _animations,
                    OnClick = () => NavigateTo(GalleryPage.Charts)
                }).Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                double[] sparkline = [18.0, 26.0, 22.0, 34.0, 31.0, 46.0, 42.0, 54.0];
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Small,
                            Align = AntSpaceAlign.Center,
                            Wrap = false,
                            Children =
                            [
                                Track(new TinyAreaChart { Width = 104f, Height = 48f, Data = sparkline, Smooth = true }),
                                Track(new TinyColumnChart { Width = 92f, Height = 48f, Data = sparkline }),
                                Track(new TinyRingChart { Width = 48f, Height = 48f, Percent = 0.84 })
                            ]
                        }),
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntTag { Text = "28 Plot Families", Color = AntTagColor.Primary }),
                                Track(new AntTag { Text = "8 Relation Graphs", Color = AntTagColor.Success }),
                                Track(new AntTag { Text = "DotMap", Color = AntTagColor.Warning })
                            ]
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildOverviewWeb3Card()
    {
        return Track(new AntCard
        {
            Title = "Web3 · 12 Multi-Chain UIs",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                Track(new AntButton
                {
                    Text = "Explore →",
                    Type = AntButtonType.Link,
                    Size = AntButtonSize.Small,
                    Animations = _animations,
                    OnClick = () => NavigateTo(GalleryPage.Web3)
                }).Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new Web3Address
                        {
                            Address = "0x71C7656EC7ab88b098defB751B7401B5f6d8976F",
                            Ellipsis = true,
                            Copyable = true,
                            Clipboard = _clipboard,
                            OnCopy = _ => _messageApi?.Success("Copied EVM address")
                        }),
                        Track(new Web3CryptoPrice
                        {
                            Value = BigInteger.Parse("2500000000000000000", CultureInfo.InvariantCulture),
                            Decimals = 18,
                            Symbol = "ETH",
                            Fixed = 4,
                            FiatUnitPriceUsd = 3200m,
                            ShowFiat = true
                        }),
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntTag { Text = "EVM · Solana · BTC", Color = AntTagColor.Primary }),
                                Track(new AntTag { Text = "Swap & PayPanel", Color = AntTagColor.Success })
                            ]
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    private AntCard BuildOverviewXCard()
    {
        return Track(new AntCard
        {
            Title = "Ant Design X · 16 AI UIs",
            Bordered = true,
            Hoverable = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                Track(new AntButton
                {
                    Text = "Explore →",
                    Type = AntButtonType.Link,
                    Size = AntButtonSize.Small,
                    Animations = _animations,
                    OnClick = () => NavigateTo(GalleryPage.AntDesignX)
                }).Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new XBubble
                        {
                            Placement = XBubblePlacement.Start,
                            Variant = XBubbleVariant.Filled,
                            Avatar = "AI",
                            Content = "SSE streaming, ThoughtChain, Code & Mermaid."
                        }),
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntTag { Text = "XChatController", Color = AntTagColor.Primary }),
                                Track(new AntTag { Text = "Mermaid GPU", Color = AntTagColor.Success }),
                                Track(new AntTag { Text = "RAG Sources", Color = AntTagColor.Warning })
                            ]
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
    }

    // =========================================================================
    // Page 2: General & Other (Button, FloatButton/Group/BackTop, Icon, Typography/Link/Paragraph, Affix, App, ConfigProvider)
    // =========================================================================
    private void MountGeneralPage(NodeId host)
    {
        MountPageBanner(
            host,
            "General & Other Components",
            "Button · FloatButton / Group / BackTop · Icon (86 AntD + 2,199 Lucide GPU Vectors) · Typography · Affix · App · ConfigProvider",
            "7 Components");

        // Card 1: Button matrix
        var btnCard = Track(new AntCard
        {
            Title = "Button · Types, Shapes, Sizes, States & Icons",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Middle,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Small,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntButton { Text = "Primary", Type = AntButtonType.Primary, Animations = _animations, OnClick = () => _messageApi?.Success("Primary Button") }),
                                Track(new AntButton { Text = "Default", Type = AntButtonType.Default, Animations = _animations }),
                                Track(new AntButton { Text = "Dashed", Type = AntButtonType.Dashed, Animations = _animations }),
                                Track(new AntButton { Text = "Text", Type = AntButtonType.Text, Animations = _animations }),
                                Track(new AntButton { Text = "Link", Type = AntButtonType.Link, Animations = _animations }),
                                Track(new AntButton { Text = "Danger", Type = AntButtonType.Primary, Danger = true, Animations = _animations }),
                                Track(new AntButton { Text = "Loading", Type = AntButtonType.Primary, Loading = true, Animations = _animations }),
                                Track(new AntButton { Text = "Disabled", Type = AntButtonType.Default, Disabled = true })
                            ]
                        }),
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Small,
                            Align = AntSpaceAlign.Center,
                            Wrap = true,
                            Children =
                            [
                                Track(new AntButton { Text = "Large", Type = AntButtonType.Primary, Size = AntButtonSize.Large, Animations = _animations }),
                                Track(new AntButton { Text = "Middle", Type = AntButtonType.Primary, Size = AntButtonSize.Middle, Animations = _animations }),
                                Track(new AntButton { Text = "Small", Type = AntButtonType.Primary, Size = AntButtonSize.Small, Animations = _animations }),
                                Track(new AntButton { Text = "Round Pill", Type = AntButtonType.Primary, Shape = AntButtonShape.Round, Animations = _animations }),
                                Track(new AntButton { Text = "+", Type = AntButtonType.Default, Shape = AntButtonShape.Circle, Animations = _animations })
                            ]
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
        btnCard.Mount(_arena, host);

        // Card 2: Icon showcase (native GPU vector icons)
        var iconCard = Track(new AntCard
        {
            Title = "Icon · Native GPU VectorPath Library (86 Built-In Icons)",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                AntIconName[] sampleIcons =
                [
                    AntIconName.Home, AntIconName.Setting, AntIconName.Search, AntIconName.User,
                    AntIconName.Bell, AntIconName.Calendar, AntIconName.ClockCircle, AntIconName.CloudUpload,
                    AntIconName.CheckCircleFilled, AntIconName.InfoCircleFilled, AntIconName.ExclamationCircleFilled, AntIconName.CloseCircleFilled,
                    AntIconName.HeartFilled, AntIconName.StarFilled, AntIconName.Eye, AntIconName.EyeInvisible,
                    AntIconName.Folder, AntIconName.FolderOpen, AntIconName.File, AntIconName.Delete,
                    AntIconName.Edit, AntIconName.Sync, AntIconName.Bars, AntIconName.Appstore
                ];

                var wrap = Track(new AntFlex
                {
                    Wrap = FlexWrap.Wrap,
                    Gap = AntSpaceSize.FromPixels(8f),
                    DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                    {
                        for (var i = 0; i < sampleIcons.Length; i++)
                        {
                            var iconName = sampleIcons[i];
                            var tile = fctx.CreateElement(ElementTag.Div, $"IconTile:{iconName}");
                            StyleResolver.SetNodeScope(fctx.Arena, tile, GalleryStyleKey.ScopeId);
                            fctx.Arena.ToggleClass(tile, ClassIconTile, true);
                            fctx.AttachChild(fparent, tile, fbefore);

                            var ic = Track(new AntIcon
                            {
                                Name = iconName,
                                Size = 20f,
                                Spin = iconName == AntIconName.Sync,
                                OnClick = () => _messageApi?.Info($"Clicked AntIcon.{iconName}")
                            });
                            ic.Mount(fctx.Arena, tile);

                            var lbl = fctx.CreateText(tile, iconName.ToString(), $"IconLbl:{iconName}");
                            StyleResolver.SetNodeScope(fctx.Arena, lbl, GalleryStyleKey.ScopeId);
                            fctx.Arena.ToggleClass(lbl, ClassIconLabel, true);
                        }
                    }
                });
                wrap.Mount(ctx.Arena, parent, before);
            }
        });
        iconCard.Mount(_arena, host);

        // Card 2b: Lucide Icons showcase (on-demand tree-shakeable native GPU vectors — no LucideIconCatalog call)
        var lucideCard = Track(new AntCard
        {
            Title = "Lucide Icons · v1.94.0 (2,199 GPU Vectors · On-Demand Import)",
            Bordered = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var badges = Track(new AntSpace
                {
                    Size = AntSpaceSize.Small,
                    Align = AntSpaceAlign.Center,
                    Children =
                    [
                        Track(new AntTag { Text = "Alias: LucideHome → LucideHouse", Color = AntTagColor.Primary }),
                        Track(new AntTag { Text = "20 / 2,199 Tree-Shaken", Color = AntTagColor.Success })
                    ]
                });
                badges.Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                (string Label, string ToastName, LucideIconBase Icon)[] standardIcons =
                [
                    ("House · Home", "House (alias: LucideHome)", new LucideHouse()),
                    ("Search", "Search", new LucideSearch()),
                    ("Settings", "Settings", new LucideSettings()),
                    ("Rocket", "Rocket", new LucideRocket()),
                    ("Sparkles", "Sparkles", new LucideSparkles()),
                    ("Terminal", "Terminal", new LucideTerminal()),
                    ("ShieldCheck", "ShieldCheck", new LucideShieldCheck()),
                    ("Cpu", "Cpu", new LucideCpu()),
                    ("Layers", "Layers", new LucideLayers()),
                    ("Sun", "Sun", new LucideSun()),
                    ("Moon", "Moon", new LucideMoon()),
                    ("Bell", "Bell", new LucideBell()),
                    ("RefreshCw · Spin", "RefreshCw (Spin)", new LucideRefreshCw { Spin = true, Animations = _animations }),
                    ("Palette · 2-Layer", "Palette (fill=\"currentColor\" 2-layer)", new LucidePalette()),
                    ("BrainCircuit · 2L", "BrainCircuit (fill=\"currentColor\" 2-layer)", new LucideBrainCircuit()),
                    ("Vault · 2-Layer", "Vault (fill=\"currentColor\" 2-layer)", new LucideVault())
                ];

                (string Label, string ToastName, float TileWidth, LucideIconBase Icon)[] styledDemos =
                [
                    (
                        "Heart · Custom Fill",
                        "Heart (Color=#EB2F96, Fill=#FFADD2)",
                        190f,
                        new LucideHeart
                        {
                            Size = 28f,
                            Color = ColorRgba.FromHex("#EB2F96"),
                            Fill = ColorRgba.FromHex("#FFADD2")
                        }
                    ),
                    (
                        "Star · Custom Fill",
                        "Star (Color=#FAAD14, Fill=#FFF1B8)",
                        190f,
                        new LucideStar
                        {
                            Size = 28f,
                            Color = ColorRgba.FromHex("#FAAD14"),
                            Fill = ColorRgba.FromHex("#FFF1B8")
                        }
                    ),
                    (
                        "Compass 32px · Scaled",
                        "Compass (Size=32, StrokeWidth=2, AbsoluteStrokeWidth=false)",
                        216f,
                        new LucideCompass
                        {
                            Size = 32f,
                            StrokeWidth = 2f,
                            AbsoluteStrokeWidth = false
                        }
                    ),
                    (
                        "Compass 32px · Absolute",
                        "Compass (Size=32, StrokeWidth=2, AbsoluteStrokeWidth=true)",
                        216f,
                        new LucideCompass
                        {
                            Size = 32f,
                            StrokeWidth = 2f,
                            AbsoluteStrokeWidth = true
                        }
                    ),
                    (
                        "ArrowRight · Rotate 45°",
                        "ArrowRight (Rotate=45deg)",
                        196f,
                        new LucideArrowRight
                        {
                            Size = 28f,
                            Rotate = 45f
                        }
                    )
                ];

                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Middle,
                    Children =
                    [
                        Track(new AntFlex
                        {
                            Wrap = FlexWrap.Wrap,
                            Gap = AntSpaceSize.FromPixels(8f),
                            DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                            {
                                for (var i = 0; i < standardIcons.Length; i++)
                                {
                                    var (label, toastName, icon) = standardIcons[i];
                                    var tile = fctx.CreateElement(ElementTag.Div, $"LucideTile:{label}");
                                    StyleResolver.SetNodeScope(fctx.Arena, tile, GalleryStyleKey.ScopeId);
                                    fctx.Arena.ToggleClass(tile, ClassIconTile, true);
                                    fctx.AttachChild(fparent, tile, fbefore);

                                    icon.Size ??= 22f;
                                    icon.Theme = _config.Theme;
                                    icon.OnClick = () => _messageApi?.Info($"Clicked Lucide {toastName}");
                                    Track(icon).Mount(fctx.Arena, tile);

                                    var lbl = fctx.CreateText(tile, label, $"LucideLbl:{label}");
                                    StyleResolver.SetNodeScope(fctx.Arena, lbl, GalleryStyleKey.ScopeId);
                                    fctx.Arena.ToggleClass(lbl, ClassIconLabel, true);
                                }
                            }
                        }),
                        Track(new AntFlex
                        {
                            Wrap = FlexWrap.Wrap,
                            Gap = AntSpaceSize.FromPixels(10f),
                            DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                            {
                                for (var i = 0; i < styledDemos.Length; i++)
                                {
                                    var (label, toastName, tileWidth, icon) = styledDemos[i];
                                    var tile = fctx.CreateElement(ElementTag.Div, $"LucideStyledTile:{label}");
                                    StyleResolver.SetNodeScope(fctx.Arena, tile, GalleryStyleKey.ScopeId);
                                    fctx.Arena.ToggleClass(tile, ClassIconTile, true);
                                    StyleResolver.SetInlineStyle(fctx.Arena, tile, new StyleDeclaration
                                    {
                                        Width = tileWidth,
                                        Height = 82f
                                    });
                                    fctx.AttachChild(fparent, tile, fbefore);

                                    icon.Theme = _config.Theme;
                                    icon.OnClick = () => _messageApi?.Info($"Clicked Lucide {toastName}");
                                    Track(icon).Mount(fctx.Arena, tile);

                                    var lbl = fctx.CreateText(tile, label, $"LucideStyledLbl:{label}");
                                    StyleResolver.SetNodeScope(fctx.Arena, lbl, GalleryStyleKey.ScopeId);
                                    fctx.Arena.ToggleClass(lbl, ClassIconLabel, true);
                                }
                            }
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
        lucideCard.Mount(_arena, host);

        // Row: Typography + Other (Affix, App.useApp, ConfigProvider, FloatButton)
        var row = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Typography · Title, Paragraph, Text & Link",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var generalStrong = Track(new AntText { Text = "Strong", Strong = true, Pipeline = _pipeline });
                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        Track(new AntTitle { Level = 3, Text = "h3. Ant Design Title", Pipeline = _pipeline }),
                                        Track(new AntTitle { Level = 5, Text = "h5. Sub-heading with Theme Token Scale", Pipeline = _pipeline }),
                                        Track(new AntParagraph
                                        {
                                            Text = "AntParagraph supports multi-line typography, semantic tones, code blocks, and ellipsis truncation.",
                                            Pipeline = _pipeline
                                        }),
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                generalStrong,
                                                Track(new AntText { Text = "Secondary", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                                                Track(new AntText { Text = "Success", Type = AntTypographyType.Success, Pipeline = _pipeline }),
                                                Track(new AntText { Text = "Warning", Type = AntTypographyType.Warning, Pipeline = _pipeline }),
                                                Track(new AntText { Text = "Danger", Type = AntTypographyType.Danger, Pipeline = _pipeline }),
                                                Track(new AntText { Text = "Code()", Code = true, Pipeline = _pipeline }),
                                                Track(new AntLink { Text = "Ant Design Docs", Href = "https://ant.design", Underline = true, OnClick = () => _messageApi?.Info("AntLink clicked: https://ant.design") })
                                            ]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                                if (!generalStrong.RootNode.IsNone)
                                {
                                    LayoutStyleTable.Edit(ctx.Arena, generalStrong.RootNode).MinWidth = LayoutLength.Px(56f);
                                }
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Other · App.useApp(), Affix, ConfigProvider & FloatButton",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _affix = Track(new AntAffix
                                {
                                    TargetScrollView = _contentScroll,
                                    OffsetTop = 12f,
                                    AnchorY = 420f,
                                    DefaultSlot = (ref ComponentMountContext actx, NodeId aparent, NodeId abefore, ref DisposableBag _) =>
                                    {
                                        var b = Track(new AntButton
                                        {
                                            Text = "Affix Target (OffsetTop=12)",
                                            Type = AntButtonType.Default,
                                            Size = AntButtonSize.Small,
                                            Animations = _animations,
                                            OnClick = () => _messageApi?.Info($"AntAffix.IsAffixed = {_affix?.IsAffixed}")
                                        });
                                        b.Mount(actx.Arena, aparent, abefore);
                                    }
                                });

                                var nestedConfig = Track(new AntConfigProvider
                                {
                                    Provider = _config,
                                    ComponentSize = AntControlSize.Small,
                                    Locale = AntLocale.EnUS,
                                    DefaultSlot = (ref ComponentMountContext nctx, NodeId nparent, NodeId nbefore, ref DisposableBag _) =>
                                    {
                                        var rowSpace = Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Align = AntSpaceAlign.Center,
                                            Children =
                                            [
                                                Track(new AntTag { Text = "ConfigProvider (Small · EnUS)", CustomColor = ColorRgba.FromHex("#EB2F96") }),
                                                Track(new AntText { Text = "Inherits live theme & locale context", Type = AntTypographyType.Secondary, Pipeline = _pipeline })
                                            ]
                                        });
                                        rowSpace.Mount(nctx.Arena, nparent, nbefore);
                                    }
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Middle,
                                    Children =
                                    [
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntButton
                                                {
                                                    Text = "App.Message",
                                                    Type = AntButtonType.Primary,
                                                    Size = AntButtonSize.Small,
                                                    Animations = _animations,
                                                    OnClick = () => AntAppContext.UseApp(_arena).Message.Success("Hello from AntAppContext.UseApp()!")
                                                }),
                                                Track(new AntButton
                                                {
                                                    Text = "App.Notify",
                                                    Size = AntButtonSize.Small,
                                                    Animations = _animations,
                                                    OnClick = () => AntAppContext.UseApp(_arena).Notification.Info("AntApp Context", "Notification inheriting active theme.")
                                                }),
                                                Track(new AntButton
                                                {
                                                    Text = "App.Modal.Confirm",
                                                    Size = AntButtonSize.Small,
                                                    Animations = _animations,
                                                    OnClick = () => AntAppContext.UseApp(_arena).Modal.Confirm(
                                                        "Confirm Action",
                                                        "Imperative modal opened via AntAppContext.UseApp().Modal.Confirm.",
                                                        onOk: () => _messageApi?.Success("Imperative modal confirmed"))
                                                })
                                            ]
                                        }),
                                        _affix,
                                        nestedConfig,
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Middle,
                                            Align = AntSpaceAlign.Center,
                                            Children =
                                            [
                                                Track(new AntFloatButton { Icon = AntIconName.QuestionCircle, Type = AntFloatButtonType.Primary, BadgeDot = true, OnClick = () => _messageApi?.Info("FloatButton Primary clicked") }),
                                                Track(new AntFloatButton { Icon = AntIconName.FileText, Shape = AntFloatButtonShape.Square, Description = "Docs", BadgeCount = 5, OnClick = () => _messageApi?.Info("FloatButton Square clicked") }),
                                                Track(new AntText { Text = "Live FloatButtonGroup & BackTop docked bottom-right", Type = AntTypographyType.Secondary, Pipeline = _pipeline })
                                            ]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row.Mount(_arena, host);
    }
}
