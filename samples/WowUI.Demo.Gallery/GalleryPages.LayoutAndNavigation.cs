using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    // =========================================================================
    // Page 3: Layout (Layout/Header/Sider/Content/Footer, Grid Row/Col, Flex, Space/Compact, Divider, Splitter, Masonry)
    // =========================================================================
    private void MountLayoutPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Layout Components",
            "Layout (Header/Sider/Content/Footer) · Grid (24-Col Row/Col) · Flex · Space & Space.Compact · Divider · Splitter · Masonry",
            "7 Components");

        // Row 1: Mini 5-part AntLayout + Grid (24-Col) & Flex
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
                            Title = "Layout · Header, Collapsible Sider, Content & Footer",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var box = ctx.CreateElement(ElementTag.Div, "MiniLayoutFrame");
                                StyleResolver.SetNodeScope(ctx.Arena, box, GalleryStyleKey.ScopeId);
                                ctx.Arena.ToggleClass(box, ClassMiniLayoutBox, true);
                                LayoutStyleTable.Edit(ctx.Arena, box).SetOverflow(OverflowMode.Hidden);
                                ctx.AttachChild(parent, box, before);

                                var miniLayout = Track(new AntLayout
                                {
                                    DefaultSlot = (ref ComponentMountContext lctx, NodeId lparent, NodeId lbefore, ref DisposableBag ldisp) =>
                                    {
                                        var hdr = Track(new AntLayoutHeader
                                        {
                                            DefaultSlot = (ref ComponentMountContext hctx, NodeId hparent, NodeId hbefore, ref DisposableBag hdisp) =>
                                                hctx.CreateText(hparent, "AntLayoutHeader (Top Bar)", "MiniHeaderText")
                                        });
                                        hdr.Mount(lctx.Arena, lparent, lbefore);
                                        ref var hLayout = ref lctx.Arena.GetLayoutSpec(hdr.RootNode);
                                        hLayout.Height = 36f;
                                        hLayout.HasExplicitHeight = true;

                                        var middle = Track(new AntLayout
                                        {
                                            HasSider = true,
                                            DefaultSlot = (ref ComponentMountContext mctx, NodeId mparent, NodeId mbefore, ref DisposableBag mdisp) =>
                                            {
                                                var miniSider = Track(new AntLayoutSider
                                                {
                                                    Width = 110f,
                                                    CollapsedWidth = 44f,
                                                    Collapsible = true,
                                                    Theme = AntSiderTheme.Dark,
                                                    DefaultSlot = (ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                                                    {
                                                        var siderTxt = sctx.CreateText(sparent, "Sider", "MiniSiderText");
                                                        sctx.Arena.GetLayoutSpec(siderTxt).Padding = new EdgeInsets(10f, 12f, 10f, 12f);
                                                    }
                                                });
                                                miniSider.Mount(mctx.Arena, mparent, mbefore);

                                                var miniContent = Track(new AntLayoutContent
                                                {
                                                    DefaultSlot = (ref ComponentMountContext cctx, NodeId cparent, NodeId cbefore, ref DisposableBag cdisp) =>
                                                    {
                                                        var inner = cctx.CreateElement(ElementTag.Div, "MiniContentInner");
                                                        StyleResolver.SetNodeScope(cctx.Arena, inner, GalleryStyleKey.ScopeId);
                                                        cctx.Arena.ToggleClass(inner, ClassDemoBoxAlt, true);
                                                        cctx.Arena.SetText(inner, "AntLayoutContent");
                                                        cctx.AttachChild(cparent, inner, cbefore);
                                                        MakeFlexFill(inner);
                                                    }
                                                });
                                                miniContent.Mount(mctx.Arena, mparent, mbefore);
                                                MakeFlexFill(miniContent.RootNode);
                                            }
                                        });
                                        middle.Mount(lctx.Arena, lparent, lbefore);
                                        MakeFlexFill(middle.RootNode);

                                        var ftr = Track(new AntLayoutFooter
                                        {
                                            DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag fdisp) =>
                                                fctx.CreateText(fparent, "AntLayoutFooter · WowUI", "MiniFooterText")
                                        });
                                        ftr.Mount(lctx.Arena, lparent, lbefore);
                                    }
                                });
                                miniLayout.Mount(ctx.Arena, box);
                                MakeFlexFill(miniLayout.RootNode);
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
                            Title = "Grid (24-Col), Flex, Space.Compact & Divider",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var gridRow = Track(new AntRow
                                {
                                    GutterHorizontal = 8f,
                                    Wrap = false,
                                    Children =
                                    [
                                        Track(new AntCol { Span = 6, DefaultSlot = MakeDemoBoxSlot("Col-6", ClassDemoBox) }),
                                        Track(new AntCol { Span = 12, DefaultSlot = MakeDemoBoxSlot("Col-12", ClassDemoBoxAlt) }),
                                        Track(new AntCol { Span = 6, DefaultSlot = MakeDemoBoxSlot("Col-6", ClassDemoBox) })
                                    ]
                                });

                                var flexRow = Track(new AntFlex
                                {
                                    Justify = JustifyContent.SpaceBetween,
                                    Align = AlignItems.Center,
                                    Gap = AntSpaceSize.Small,
                                    DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                                    {
                                        MakeDemoBoxSlot("Flex Start", ClassDemoBox)(ref fctx, fparent, fbefore, ref _);
                                        MakeDemoBoxSlot("Flex Center", ClassDemoBoxAlt)(ref fctx, fparent, fbefore, ref _);
                                        MakeDemoBoxSlot("Flex End", ClassDemoBox)(ref fctx, fparent, fbefore, ref _);
                                    }
                                });

                                var compact = Track(new AntSpaceCompact
                                {
                                    DefaultSlot = (ref ComponentMountContext cctx, NodeId cparent, NodeId cbefore, ref DisposableBag _) =>
                                    {
                                        Track(new AntButton { Text = "Copy", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => _messageApi?.Info("Copied") }).Mount(cctx.Arena, cparent, cbefore);
                                        Track(new AntButton { Text = "Paste", Size = AntButtonSize.Small, Animations = _animations, OnClick = () => _messageApi?.Info("Pasted") }).Mount(cctx.Arena, cparent, cbefore);
                                        Track(new AntButton { Text = "Apply", Type = AntButtonType.Primary, Size = AntButtonSize.Small, Animations = _animations }).Mount(cctx.Arena, cparent, cbefore);
                                    }
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        gridRow,
                                        Track(new AntDivider { Text = "AntFlex & Space.Compact", Orientation = AntDividerOrientation.Left, Plain = true, Dashed = true }),
                                        flexRow,
                                        compact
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

        // Row 2: Interactive AntSplitter + AntMasonry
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
                            Title = "Splitter · Draggable Resizable & Collapsible Panes",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _splitter = Track(new AntSplitter
                                {
                                    Layout = AntSplitterLayout.Horizontal,
                                    ContainerSize = 510f,
                                    OnResizeEnd = sizes => _messageApi?.Info($"Splitter sizes: {sizes[0]:0}px / {sizes[1]:0}px")
                                });
                                _splitter.Panels.Add(Track(new AntSplitterPanel
                                {
                                    DefaultSize = 210f,
                                    Min = 100f,
                                    Collapsible = true,
                                    DefaultSlot = MakeDemoBoxSlot("Left Pane (Drag bar or click collapse)", ClassDemoBox)
                                }));
                                _splitter.Panels.Add(Track(new AntSplitterPanel
                                {
                                    DefaultSize = 294f,
                                    Min = 120f,
                                    DefaultSlot = MakeDemoBoxSlot("Right Pane (Auto-clamped Min/Max)", ClassDemoBoxAlt)
                                }));
                                _splitter.Mount(ctx.Arena, parent, before);
                                ref var sLayout = ref ctx.Arena.GetLayoutSpec(_splitter.RootNode);
                                sLayout.Height = 140f;
                                sLayout.HasExplicitHeight = true;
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
                            Title = "Masonry (AntD v6) · Shortest-First 3-Column Layout",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var masonry = Track(new AntMasonry<string>
                                {
                                    Columns = 3,
                                    Gutter = 10f,
                                    Items = ["Tile 1 (Tall)", "Tile 2 (Short)", "Tile 3 (Med)", "Tile 4 (Short)", "Tile 5 (Med)", "Tile 6 (Short)"],
                                    EstimateHeight = s => s.Contains("Tall") ? 88f : s.Contains("Med") ? 64f : 44f,
                                    ItemRenderer = (label, idx) => Track(new AntCard
                                    {
                                        Title = $"#{idx + 1}",
                                        Size = AntCardSize.Small,
                                        Bordered = true,
                                        DefaultSlot = (ref ComponentMountContext mctx, NodeId mparent, NodeId mbefore, ref DisposableBag mdisp) =>
                                        {
                                            var body = mctx.CreateElement(ElementTag.Div, $"MasonryTileBox:{idx}");
                                            var h = label.Contains("Tall") ? 64f : label.Contains("Med") ? 42f : 22f;
                                            StyleResolver.SetInlineStyle(mctx.Arena, body, new StyleDeclaration { Height = h });
                                            mctx.AttachChild(mparent, body, mbefore);
                                            mctx.CreateText(body, label, $"MasonryTile:{idx}");
                                        }
                                    })
                                });
                                masonry.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row2.Mount(_arena, host);
    }

    // =========================================================================
    // Page 4: Navigation (Menu, Dropdown/Button, Breadcrumb, Steps, Pagination, Tabs, Anchor)
    // =========================================================================
    private void MountNavigationPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Navigation Components",
            "Menu (Horizontal & Inline) · Dropdown & Dropdown.Button · Breadcrumb · Steps · Pagination · Tabs · Anchor",
            "7 Components");

        // Card 1: Horizontal & Inline AntMenu + Dropdown / DropdownButton
        var row1 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 14,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Menu · Horizontal Bar & Inline SubMenu",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var hMenu = Track(new AntMenu
                                {
                                    Mode = AntMenuMode.Horizontal,
                                    SelectedKeys = ["dashboard"],
                                    Items =
                                    [
                                        new AntMenuItem("dashboard", "Dashboard", AntIconName.Appstore),
                                        new AntMenuItem("components", "Components", AntIconName.Star),
                                        new AntMenuItem("settings", "Settings", AntIconName.Setting),
                                        new AntMenuItem("disabled", "Disabled", AntIconName.Close, Disabled: true)
                                    ],
                                    OnClick = info => _messageApi?.Info($"Horizontal Menu: {info.Item.Label}")
                                });

                                var inlineMenu = Track(new AntMenu
                                {
                                    Mode = AntMenuMode.Inline,
                                    SelectedKeys = ["sub-1"],
                                    OpenKeys = ["grp-1"],
                                    Items =
                                    [
                                        AntMenuItem.SubMenu("grp-1", "Workspace", [
                                            new AntMenuItem("sub-1", "Overview", AntIconName.Home),
                                            new AntMenuItem("sub-2", "Analytics", AntIconName.InfoCircle)
                                        ], AntIconName.Folder),
                                        AntMenuItem.Divider("div-1"),
                                        new AntMenuItem("danger-item", "Reset State", AntIconName.Delete, Danger: true)
                                    ],
                                    OnClick = info => _messageApi?.Info($"Inline Menu: {info.Item.Label}")
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children = [hMenu, inlineMenu]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 10,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Dropdown, Dropdown.Button & Anchor",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                AntMenuItem[] dropItems =
                                [
                                    new AntMenuItem("profile", "Profile Settings", AntIconName.User),
                                    new AntMenuItem("export", "Export Tokens", AntIconName.CloudUpload),
                                    AntMenuItem.Divider("d"),
                                    new AntMenuItem("logout", "Sign Out", AntIconName.Close, Danger: true)
                                ];

                                _dropdown = Track(new AntDropdown
                                {
                                    OverlayManager = _overlays,
                                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                                    Trigger = AntDropdownTrigger.Click,
                                    MenuItems = dropItems,
                                    OnMenuClick = info => _messageApi?.Success($"Dropdown selected: {info.Item.Label}"),
                                    DefaultSlot = (ref ComponentMountContext dctx, NodeId dparent, NodeId dbefore, ref DisposableBag _) =>
                                        Track(new AntButton { Text = "Click Dropdown ▾", Size = AntButtonSize.Small, Animations = _animations }).Mount(dctx.Arena, dparent, dbefore)
                                });

                                _dropdownButton = Track(new AntDropdownButton
                                {
                                    OverlayManager = _overlays,
                                    Text = "Publish",
                                    Type = AntButtonType.Primary,
                                    Size = AntButtonSize.Small,
                                    MenuItems = dropItems,
                                    OnClick = () => _messageApi?.Success("Primary Split Action clicked"),
                                    OnMenuClick = info => _messageApi?.Info($"DropdownButton menu: {info.Item.Label}")
                                });

                                _anchor = Track(new AntAnchor
                                {
                                    Direction = AntAnchorDirection.Vertical,
                                    ActiveKey = "intro",
                                    Items =
                                    [
                                        new AntAnchorItem("intro", "#intro", "Introduction"),
                                        new AntAnchorItem("tokens", "#tokens", "Design Tokens",
                                        [
                                            new AntAnchorItem("seed", "#seed", "Seed & Map Tokens"),
                                            new AntAnchorItem("comp", "#comp", "57 Component Tokens")
                                        ]),
                                        new AntAnchorItem("aot", "#aot", "Native AOT Pipeline")
                                    ],
                                    OnClick = item => _messageApi?.Info($"Anchor jump -> {item.Href}")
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
                                            Children = [_dropdown, _dropdownButton]
                                        }),
                                        Track(new AntDivider { Text = "AntAnchor (Nested Scroll-Spy)", Orientation = AntDividerOrientation.Left, Plain = true }),
                                        _anchor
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

        // Card 2: Breadcrumb, Steps (Horizontal + Clickable) & Pagination
        var navCard = Track(new AntCard
        {
            Title = "Breadcrumb, Steps (Interactive) & Pagination",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _steps = Track(new AntSteps
                {
                    Current = 1,
                    Items =
                    [
                        new AntStepItem("Finished", Description: "Design tokens compiled"),
                        new AntStepItem("In Progress", SubTitle: "Live GPU", Description: "Rendering 70 AntD demos"),
                        new AntStepItem("Waiting", Description: "Native AOT verification")
                    ],
                    OnChange = idx =>
                    {
                        if (_steps is not null) _steps.Current = idx;
                        _messageApi?.Info($"Step switched to #{idx + 1}");
                    }
                });

                _pagination = Track(new AntPagination
                {
                    Total = 120,
                    DefaultCurrent = 3,
                    DefaultPageSize = 10,
                    ShowTotal = (total, range) => $"{range.Start}-{range.End} of {total} items",
                    OnChange = (page, size) => _messageApi?.Info($"Page {page} (size {size})")
                });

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
                                new AntBreadcrumbItem("Components"),
                                new AntBreadcrumbItem("Navigation")
                            ],
                            OnItemClick = item => _messageApi?.Info($"Breadcrumb: {item.Title}")
                        }),
                        _steps,
                        Track(new AntDivider { Plain = true }),
                        _pagination
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
        navCard.Mount(_arena, host);

        // Card 3: Tabs (Card & Line)
        var tabsCard = Track(new AntCard
        {
            Title = "Tabs · Card Style & Dynamic Panels",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _dataTabs = Track(new AntTabs
                {
                    TabType = AntTabType.Card,
                    ActiveKey = "t1",
                    FocusManager = _focus,
                    Items =
                    [
                        new AntTabItem
                        {
                            Key = "t1",
                            Label = "Overview Tab",
                            Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                                Track(new AntParagraph { Text = "AntTabs supports Line, Card, and EditableCard modes with keyboard Left/Right switching.", Pipeline = _pipeline }).Mount(tctx.Arena, tparent, tbefore)
                        },
                        new AntTabItem
                        {
                            Key = "t2",
                            Label = "GPU Metrics",
                            Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                                Track(new AntParagraph { Text = "Dual-thread pipelined Vulkan Impeller backend with RepaintBoundary display-list caching.", Pipeline = _pipeline }).Mount(tctx.Arena, tparent, tbefore)
                        },
                        new AntTabItem
                        {
                            Key = "t3",
                            Label = "AOT Safety",
                            Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                                Track(new AntParagraph { Text = "100% source-generated .wowui components with 0 reflection and 0 IL trim warnings.", Pipeline = _pipeline }).Mount(tctx.Arena, tparent, tbefore)
                        }
                    ]
                });
                _dataTabs.Mount(ctx.Arena, parent, before);
            }
        });
        tabsCard.Mount(_arena, host);
    }

    private static WowSlot MakeDemoBoxSlot(string text, ushort classAtom)
    {
        return (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
        {
            var box = ctx.CreateElement(ElementTag.Div, $"DemoBox:{text}");
            StyleResolver.SetNodeScope(ctx.Arena, box, GalleryStyleKey.ScopeId);
            ctx.Arena.ToggleClass(box, classAtom, true);
            ctx.Arena.SetText(box, text);
            ctx.AttachChild(parent, box, before);
        };
    }
}
