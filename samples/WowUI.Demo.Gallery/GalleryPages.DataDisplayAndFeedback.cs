using System.Globalization;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    // =========================================================================
    // Page 6: Data Display (ALL 20 AntD Data Display components / 27 .wowui types)
    // =========================================================================
    private void MountDataDisplayPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Data Display Components",
            "Table (10k) · List · Card / Meta / Grid · Tag · Badge / Ribbon · Avatar · Descriptions · Statistic / Countdown · Segmented · Timeline · Collapse · Carousel · Empty · Image · QRCode · Calendar · Tree / DirectoryTree · Tour",
            "20 Components");

        // Row 1: Descriptions + Statistic / Countdown + Segmented + Badge.Ribbon + Card.Meta / Card.Grid
        var row1 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 13,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Descriptions, Statistic, Countdown & Segmented",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                Track(new AntButton
                                {
                                    Text = "Launch Tour",
                                    Type = AntButtonType.Primary,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () => { if (_tour is not null) _tour.Open = true; ThemeChanged?.Invoke(); }
                                }).Mount(ctx.Arena, parent, before);
                            },
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _countdown = Track(new AntStatisticCountdown
                                {
                                    Title = "Release Sprint",
                                    Duration = TimeSpan.FromHours(2) + TimeSpan.FromMinutes(45),
                                    TimeProvider = _clock
                                });
                                _segmented = Track(new AntSegmented
                                {
                                    Options =
                                    [
                                        new AntSegmentedOption("list", "List"),
                                        new AntSegmentedOption("kanban", "Kanban"),
                                        new AntSegmentedOption("grid", "Grid")
                                    ]
                                });

                                var descriptions = Track(new AntDescriptions
                                {
                                    Bordered = true,
                                    Column = 2,
                                    Size = AntDescriptionsSize.Small,
                                    Items =
                                    [
                                        new AntDescriptionItem("k1", "Framework", "WowUI (.NET 11)"),
                                        new AntDescriptionItem("k2", "Renderer", "Avalonia.NImpeller Vulkan"),
                                        new AntDescriptionItem("k3", "Components", "70 AntD (102 .wowui)"),
                                        new AntDescriptionItem("k4", "AOT Status", "0 IL2xxx / IL3xxx warnings")
                                    ]
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Middle,
                                    Children =
                                    [
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Large,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntStatistic { Title = "Design Tokens", Value = 57m }),
                                                Track(new AntStatistic { Title = "Vector Icons", Value = 86m }),
                                                _countdown,
                                                _segmented
                                            ]
                                        }),
                                        descriptions
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 11,
                    Children =
                    [
                        Track(new AntBadgeRibbon
                        {
                            Text = "AntD v5/v6",
                            DefaultSlot = (ref ComponentMountContext rctx, NodeId rparent, NodeId rbefore, ref DisposableBag _) =>
                            {
                                var card = Track(new AntCard
                                {
                                    Title = "Card.Meta, Card.Grid, Avatar & Empty",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        var meta = Track(new AntCardMeta
                                        {
                                            AvatarText = "W",
                                            Title = "WowUI Design System",
                                            Description = "Zero-reflection declarative .wowui components"
                                        });
                                        var grid = Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                Track(new AntCardGrid { DefaultSlot = MakeDemoBoxSlot("Grid A", ClassDemoBox), OnClick = () => _messageApi?.Info("CardGrid A") }),
                                                Track(new AntCardGrid { DefaultSlot = MakeDemoBoxSlot("Grid B", ClassDemoBoxAlt), OnClick = () => _messageApi?.Info("CardGrid B") }),
                                                Track(new AntAvatar { Text = "JD", BackgroundColor = ColorRgba.FromHex("#1677FF") }),
                                                Track(new AntAvatar { Icon = AntIconName.User, Shape = AntAvatarShape.Square })
                                            ]
                                        });
                                        var empty = Track(new AntEmpty
                                        {
                                            ImagePreset = AntEmptyImagePreset.Simple,
                                            Description = "No pending alerts"
                                        });

                                        var stack = Track(new AntSpace
                                        {
                                            Direction = AntSpaceDirection.Vertical,
                                            Size = AntSpaceSize.Small,
                                            Children = [meta, grid, empty]
                                        });
                                        stack.Mount(ctx.Arena, parent, before);
                                    }
                                });
                                card.Mount(rctx.Arena, rparent, rbefore);
                            }
                        })
                    ]
                })
            ]
        });
        row1.Mount(_arena, host);

        // Row 2: Calendar + Tree & DirectoryTree + Timeline & Collapse
        var row2 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 9,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Calendar · Interactive Month/Year Grid",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _calendar = Track(new AntCalendar
                                {
                                    Fullscreen = false,
                                    Today = new DateOnly(2026, 12, 17),
                                    DefaultValue = new DateOnly(2026, 12, 17),
                                    OnSelect = d => _messageApi?.Info($"Calendar selected: {d:yyyy-MM-dd}")
                                });
                                _calendar.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 7,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Tree (Checkable) & DirectoryTree",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                AntTreeNode[] sampleNodes =
                                [
                                    new AntTreeNode("src", "src",
                                    [
                                        new AntTreeNode("core", "WowUI.Core"),
                                        new AntTreeNode("antd", "WowUI.AntDesign")
                                    ]),
                                    new AntTreeNode("samples", "samples",
                                    [
                                        new AntTreeNode("gallery", "WowUI.Demo.Gallery")
                                    ])
                                ];

                                _tree = Track(new AntTree
                                {
                                    Checkable = true,
                                    DefaultExpandAll = true,
                                    TreeData = sampleNodes,
                                    CheckedKeys = ["core"]
                                });

                                var dirTree = Track(new AntDirectoryTree
                                {
                                    DefaultExpandAll = true,
                                    TreeData = [new AntTreeNode("docs", "docs", [new AntTreeNode("arch", "ARCHITECTURE.md"), new AntTreeNode("comp", "COMPONENTS.md")])]
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children = [_tree, Track(new AntDivider { Text = "DirectoryTree", Orientation = AntDividerOrientation.Left, Plain = true }), dirTree]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 8,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Timeline & Collapse (Accordion)",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var timeline = Track(new AntTimeline
                                {
                                    Items =
                                    [
                                        new AntTimelineItem("t1", "Compiler & .wowui DSL ready", Color: "green"),
                                        new AntTimelineItem("t2", "70 AntD components implemented", Color: "blue"),
                                        new AntTimelineItem("t3", "Vulkan GPU & Native AOT verified", Color: "green")
                                    ]
                                });

                                _collapse = Track(new AntCollapse
                                {
                                    Accordion = true,
                                    ActiveKeys = ["c1"],
                                    Items =
                                    [
                                        new AntCollapseItem("c1", "How does CSS-in-C# work?", "Scoped stylesheets hash by ThemeHash + TokenHash for O(mounted-types) theme switches."),
                                        new AntCollapseItem("c2", "Is Native AOT reflection-free?", "Yes — 0 IL2xxx/IL3xxx warnings across all 102 .wowui components.")
                                    ]
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children = [timeline, _collapse]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row2.Mount(_arena, host);

        // Row 3: Carousel + Image/PreviewGroup + QRCode Matrix
        var row3 = Track(new AntRow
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
                            Title = "Carousel & Image Preview Lightbox",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _carousel = Track(new AntCarousel
                                {
                                    Arrows = true,
                                    Dots = true,
                                    Slides =
                                    [
                                        new AntCarouselSlide("s1", "Slide 1 · Vulkan Impeller", "Hardware GPU VectorPath & Text", ColorRgba.FromHex("#1677FF")),
                                        new AntCarouselSlide("s2", "Slide 2 · 57 Design Tokens", "Light, Dark & Compact Algorithms", ColorRgba.FromHex("#722ED1")),
                                        new AntCarouselSlide("s3", "Slide 3 · Native AOT", "Single-binary zero-reflection build", ColorRgba.FromHex("#13C2C2"))
                                    ]
                                });

                                _previewImage = Track(new AntImage
                                {
                                    OverlayManager = _overlays,
                                    Src = "vulkan-preview.png",
                                    Alt = "Click to open AntImage Preview Lightbox",
                                    Width = 180f,
                                    Height = 76f,
                                    Preview = true
                                });

                                _previewImageGroup = Track(new AntImagePreviewGroup
                                {
                                    OverlayManager = _overlays,
                                    ItemWidth = 86f,
                                    ItemHeight = 60f,
                                    Items = ["Frame A", "Frame B", "Frame C"]
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        _carousel,
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Middle,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children = [_previewImage, _previewImageGroup]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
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
                            Title = "QRCode · Pure-C# ISO/IEC 18004 Vector Matrix (Active / Expired / Loading / Scanned)",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _qrCode = Track(new AntQRCode { Value = "https://ant.design", Size = 104f, ErrorLevel = AntQrErrorLevel.M, Icon = AntIconName.StarFilled, IconSize = 22f });
                                var qrExpired = Track(new AntQRCode
                                {
                                    Value = "https://wowui.dev/expired",
                                    Size = 104f,
                                    Status = AntQrCodeStatus.Expired,
                                    OnRefresh = () => _messageApi?.Success("QRCode refreshed!")
                                });
                                var qrLoading = Track(new AntQRCode { Value = "https://wowui.dev/loading", Size = 104f, Status = AntQrCodeStatus.Loading });
                                var qrScanned = Track(new AntQRCode { Value = "https://wowui.dev/scanned", Size = 104f, Status = AntQrCodeStatus.Scanned });

                                var row = Track(new AntSpace
                                {
                                    Size = AntSpaceSize.Middle,
                                    Align = AntSpaceAlign.Center,
                                    Wrap = true,
                                    Children = [_qrCode, qrExpired, qrLoading, qrScanned]
                                });
                                row.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row3.Mount(_arena, host);
    }

    // =========================================================================
    // Page 7: Feedback (ALL 11 AntD Feedback components / 13 .wowui types)
    // =========================================================================
    private void MountFeedbackPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Feedback Components",
            "Alert · Modal · Drawer · Message · Notification · Popover · Tooltip · Popconfirm · Progress · Result · Skeleton · Spin · Watermark",
            "11 Components");

        // Row 1: Alerts + Overlay Triggers (Modal, Drawer, Message, Notification, Popover, Tooltip, Popconfirm)
        var row1 = Track(new AntRow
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
                            Title = "Alert · Semantic Statuses & Closable",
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
                                        Track(new AntAlert { Type = AntAlertType.Success, Message = "Success: Native AOT build verified with 0 IL warnings.", ShowIcon = true }),
                                        Track(new AntAlert { Type = AntAlertType.Info, Message = "Info: Theme tokens adapt automatically in Light, Dark & Compact.", ShowIcon = true, Closable = true }),
                                        Track(new AntAlert { Type = AntAlertType.Warning, Message = "Warning: Closable alert with description.", Description = "Click the close icon on the right to dismiss.", ShowIcon = true, Closable = true }),
                                        Track(new AntAlert { Type = AntAlertType.Error, Message = "Error: Sample error alert state.", ShowIcon = true })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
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
                            Title = "Overlays · Modal, Drawer (4 Edges), Popconfirm, Popover, Tooltip, Message & Notify",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _popconfirm = Track(new AntPopconfirm
                                {
                                    OverlayManager = _overlays,
                                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                                    Title = "Delete this item?",
                                    Description = "This action can be cancelled via Cancel or Escape.",
                                    Placement = OverlayPlacement.Bottom,
                                    OnConfirm = () => _messageApi?.Success("Popconfirm confirmed!"),
                                    OnCancel = () => _messageApi?.Info("Popconfirm cancelled"),
                                    DefaultSlot = (ref ComponentMountContext pctx, NodeId pparent, NodeId pbefore, ref DisposableBag _) =>
                                        Track(new AntButton { Text = "Popconfirm", Danger = true, Size = AntButtonSize.Small, Animations = _animations }).Mount(pctx.Arena, pparent, pbefore)
                                });

                                _popover = Track(new AntPopover
                                {
                                    OverlayManager = _overlays,
                                    TimeProvider = _clock,
                                    Trigger = AntPopoverTrigger.Click,
                                    Title = "Interactive Popover",
                                    ContentText = "Anchored card with AutoFlip, AutoShift, and click-outside dismissal.",
                                    Placement = OverlayPlacement.Bottom,
                                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                                    DefaultSlot = (ref ComponentMountContext pctx, NodeId pparent, NodeId pbefore, ref DisposableBag _) =>
                                        Track(new AntButton { Text = "Popover", Size = AntButtonSize.Small, Animations = _animations }).Mount(pctx.Arena, pparent, pbefore)
                                });

                                _tooltip = Track(new AntTooltip
                                {
                                    OverlayManager = _overlays,
                                    TimeProvider = _clock,
                                    Title = "Hover or focus to show AntTooltip",
                                    Placement = OverlayPlacement.Top,
                                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                                    DefaultSlot = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                                        Track(new AntButton { Text = "Tooltip", Type = AntButtonType.Dashed, Size = AntButtonSize.Small, Animations = _animations }).Mount(tctx.Arena, tparent, tbefore)
                                });

                                void OpenDrawerAt(AntDrawerPlacement placement)
                                {
                                    if (_drawer is null) return;
                                    _drawer.Placement = placement;
                                    _drawer.Title = $"Drawer ({placement})";
                                    _drawer.Open = true;
                                }

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntButton { Text = "Open Modal", Type = AntButtonType.Primary, Size = AntButtonSize.Small, Animations = _animations, OnClick = () => { if (_modal is not null) _modal.Open = true; } }),
                                                Track(new AntButton { Text = "Drawer Right", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => OpenDrawerAt(AntDrawerPlacement.Right) }),
                                                Track(new AntButton { Text = "Drawer Left", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => OpenDrawerAt(AntDrawerPlacement.Left) }),
                                                Track(new AntButton { Text = "Drawer Bottom", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => OpenDrawerAt(AntDrawerPlacement.Bottom) })
                                            ]
                                        }),
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntButton { Text = "Success Toast", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => _messageApi?.Success("Saved successfully") }),
                                                Track(new AntButton { Text = "Warning Toast", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => _messageApi?.Warning("Low disk warning") }),
                                                Track(new AntButton { Text = "Notify Card", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => _notificationApi?.Success("Build Green", "All 70 AntD component demos verified.") }),
                                                _popconfirm,
                                                _popover,
                                                _tooltip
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
        row1.Mount(_arena, host);

        // Row 2: Progress (Line, Steps, Circle, Dashboard) + Result
        var row2 = Track(new AntRow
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
                            Title = "Progress · Line, Steps, Circle & Dashboard",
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
                                        Track(new AntProgress { Type = AntProgressType.Line, Percent = 62f }),
                                        Track(new AntProgress { Type = AntProgressType.Line, Percent = 100f }),
                                        Track(new AntProgress { Type = AntProgressType.Line, Percent = 45f, Status = AntProgressStatus.Exception }),
                                        Track(new AntProgress { Type = AntProgressType.Line, Percent = 60f, Steps = 5 }),
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Large,
                                            Align = AntSpaceAlign.Center,
                                            Children =
                                            [
                                                Track(new AntProgress { Type = AntProgressType.Circle, Percent = 75f, Size = 78f }),
                                                Track(new AntProgress { Type = AntProgressType.Circle, Percent = 100f, Size = 78f }),
                                                Track(new AntProgress { Type = AntProgressType.Dashboard, Percent = 82f, Size = 78f })
                                            ]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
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
                            Title = "Result · Status Feedback View",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var switcher = Track(new AntSpace
                                {
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        Track(new AntButton { Text = "Success", Size = AntButtonSize.Small, Type = AntButtonType.Link, OnClick = () => SetResultStatus(AntResultStatus.Success, "Successfully Deployed!", "70 Ant Design components running on Vulkan Impeller.") }),
                                        Track(new AntButton { Text = "404", Size = AntButtonSize.Small, Type = AntButtonType.Link, OnClick = () => SetResultStatus(AntResultStatus.Status404, "404", "Sorry, the page you visited does not exist.") }),
                                        Track(new AntButton { Text = "500", Size = AntButtonSize.Small, Type = AntButtonType.Link, OnClick = () => SetResultStatus(AntResultStatus.Status500, "500", "Sorry, something went wrong.") })
                                    ]
                                });
                                switcher.Mount(ctx.Arena, parent, before);
                            },
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _result = Track(new AntResult
                                {
                                    Status = AntResultStatus.Success,
                                    Title = "Successfully Deployed!",
                                    SubTitle = "70 Ant Design components running on Vulkan Impeller."
                                });
                                _result.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row2.Mount(_arena, host);

        // Row 3: Skeleton & Spin + Watermark (with interactive button inside proving IgnoreHitTest pass-through!)
        var row3 = Track(new AntRow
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
                            Title = "Skeleton & Spin",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _skeleton = Track(new AntSkeleton
                                {
                                    Loading = true,
                                    Active = true,
                                    Avatar = true,
                                    ParagraphRows = 3
                                });
                                _spinDefault = Track(new AntSpin
                                {
                                    AnimationController = _animations,
                                    Size = AntSpinSize.Default,
                                    Spinning = true,
                                    Tip = "Loading..."
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Middle,
                                    Children =
                                    [
                                        _skeleton,
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Large,
                                            Align = AntSpaceAlign.Center,
                                            Children =
                                            [
                                                Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Small, Spinning = true }),
                                                _spinDefault,
                                                Track(new AntSpin { AnimationController = _animations, Size = AntSpinSize.Large, Spinning = true })
                                            ]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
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
                            Title = "Watermark · Non-Blocking Pointer Pass-Through Overlay",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _watermarkInnerButton = Track(new AntButton
                                {
                                    Text = "Click Through Watermark",
                                    Type = AntButtonType.Primary,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () => _messageApi?.Success("Clicked button underneath AntWatermark!")
                                });

                                _watermark = Track(new AntWatermark
                                {
                                    Content = "WowUI AntD",
                                    Rows = 2,
                                    Columns = 3,
                                    DefaultSlot = (ref ComponentMountContext wctx, NodeId wparent, NodeId wbefore, ref DisposableBag _) =>
                                    {
                                        var body = wctx.CreateElement(ElementTag.Div, "WatermarkDemoBody");
                                        StyleResolver.SetNodeScope(wctx.Arena, body, GalleryStyleKey.ScopeId);
                                        wctx.Arena.ToggleClass(body, ClassWatermarkBody, true);
                                        wctx.AttachChild(wparent, body, wbefore);

                                        Track(new AntParagraph
                                        {
                                            Text = "Watermark overlay uses NodeBoundaryFlags.IgnoreHitTest so controls underneath stay 100% interactive and text adapts automatically in Dark mode.",
                                            Pipeline = _pipeline
                                        }).Mount(wctx.Arena, body);
                                        _watermarkInnerButton.Mount(wctx.Arena, body);
                                    }
                                });
                                _watermark.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row3.Mount(_arena, host);
    }

    private void SetResultStatus(AntResultStatus status, string title, string subTitle)
    {
        if (_result is null) return;
        _result.Status = status;
        _result.Title = title;
        _result.SubTitle = subTitle;
        ThemeChanged?.Invoke();
    }
}
