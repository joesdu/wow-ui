using System.Collections.ObjectModel;
using System.Globalization;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Unit and theme-matrix tests for M7-05 Ant Design Data Display components
/// (<see cref="AntCard"/>, <see cref="AntTag"/>, <see cref="AntCheckableTag"/>,
/// <see cref="AntBadge"/>, <see cref="AntTabs"/>, <see cref="AntList{TItem, TKey}"/>, and <see cref="AntTable{TRow, TKey}"/>).
/// </summary>
public sealed class AntdDataDisplayTests
{
    private static readonly ResolvedTheme LightTheme = ThemeEngine.Resolve();

    private static readonly ResolvedTheme DarkTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark]
    });

    private static readonly ResolvedTheme DarkCompactTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact]
    });

    [Fact]
    public void AntCard_HeaderExtraBodyHoverShadowSizeAndThreeThemes_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        AntCard card;
        NodeId extraBtn = NodeId.None;
        NodeId bodyText = NodeId.None;
        using (scheduler.EnterScope())
        {
            card = new AntCard
            {
                Title = "Overview",
                Bordered = true,
                Hoverable = true,
                Size = AntCardSize.Default,
                Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    extraBtn = ctx.CreateElement(ElementTag.Button, "MoreBtn");
                    arena.SetText(extraBtn, "More");
                    ctx.AttachChild(parent, extraBtn, before);
                },
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    bodyText = ctx.CreateElement(ElementTag.Text, "BodyText");
                    arena.SetText(bodyText, "Card content body");
                    ctx.AttachChild(parent, bodyText, before);
                }
            };
            card.Mount(arena, host);
        }

        // Light theme
        card.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 600f, 400f);

        var lightToken = CardToken.FromAlias(LightTheme.Alias);
        var rootStyle = StyleResolver.GetComputedStyle(arena, card.RootNode);
        Assert.Equal(LightTheme.Alias.ColorBgContainer.Packed, rootStyle.BackgroundRgba);
        Assert.Equal(LightTheme.Alias.ColorBorderSecondary.Packed, rootStyle.BorderColorRgba);
        Assert.Equal(lightToken.BorderRadiusLG, rootStyle.BorderRadius);
        Assert.Equal(BoxShadowToken.None, rootStyle.BoxShadow);

        Assert.False(card.HeaderNode.IsNone);
        Assert.Equal("Overview", arena.GetText(card.TitleNode));
        Assert.True(arena.IsAlive(extraBtn));
        Assert.True(arena.IsAlive(bodyText));
        Assert.Equal(lightToken.HeaderHeight, StyleResolver.GetComputedStyle(arena, card.HeaderNode).Height);
        Assert.Equal(EdgeInsets.All(lightToken.BodyPadding), StyleResolver.GetComputedStyle(arena, card.BodyNode).Padding);

        // Hoverable elevation via BoxShadow
        arena.SetStateFlag(card.RootNode, ElementStateFlags.Hover, true);
        StyleResolver.ResolveDirtyTree(arena, card.RootNode);
        var hoverStyle = StyleResolver.GetComputedStyle(arena, card.RootNode);
        Assert.Equal(lightToken.HoverShadow, hoverStyle.BoxShadow);
        Assert.Equal(0u, hoverStyle.BorderColorRgba);

        arena.SetStateFlag(card.RootNode, ElementStateFlags.Hover, false);
        StyleResolver.ResolveDirtyTree(arena, card.RootNode);
        Assert.Equal(BoxShadowToken.None, StyleResolver.GetComputedStyle(arena, card.RootNode).BoxShadow);
        Assert.Equal(LightTheme.Alias.ColorBorderSecondary.Packed, StyleResolver.GetComputedStyle(arena, card.RootNode).BorderColorRgba);

        // Size = Small + Bordered = false
        using (scheduler.EnterScope())
        {
            card.Size = AntCardSize.Small;
            card.Bordered = false;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, card.RootNode);
        Assert.Equal(lightToken.HeaderHeightSM, StyleResolver.GetComputedStyle(arena, card.HeaderNode).Height);
        Assert.Equal(EdgeInsets.All(lightToken.BodyPaddingSM), StyleResolver.GetComputedStyle(arena, card.BodyNode).Padding);
        Assert.Equal(EdgeInsets.Zero, StyleResolver.GetComputedStyle(arena, card.RootNode).Border);

        // Dark & Dark+Compact themes + CardTokenPatch override
        card.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(arena, card.RootNode).BackgroundRgba);

        var customPatch = new CardTokenPatch { BodyPaddingSM = 6f };
        card.ApplyTheme(arena, in DarkCompactTheme, cache, in customPatch);
        Assert.Equal(EdgeInsets.All(6f), StyleResolver.GetComputedStyle(arena, card.BodyNode).Padding);

        // Removing Title and Extra unmounts header cleanly
        using (scheduler.EnterScope())
        {
            card.Title = null;
            card.Extra = null;
            scheduler.FlushFrame();
        }
        Assert.True(card.HeaderNode.IsNone);
        Assert.False(arena.IsAlive(extraBtn));

        card.Unmount(arena);
        card.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntTag_And_AntCheckableTag_PresetsCustomColorCloseAndToggle_WorkAcrossThemes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        var allowClose = false;
        var closeCalls = 0;
        var checkChanges = new List<bool>();

        AntTag tag;
        AntCheckableTag checkable;
        using (scheduler.EnterScope())
        {
            tag = new AntTag
            {
                Text = "Success",
                Color = AntTagColor.Success,
                Bordered = true,
                Closable = true,
                OnClose = e =>
                {
                    closeCalls++;
                    if (!allowClose)
                    {
                        e.PreventDefault();
                    }
                }
            };
            tag.Mount(arena, host);

            checkable = new AntCheckableTag
            {
                Text = "Featured",
                Checked = false,
                OnChange = v => checkChanges.Add(v)
            };
            checkable.Mount(arena, host);
        }

        tag.ApplyTheme(arena, in LightTheme, cache);
        checkable.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 400f, 200f);

        // Verify semantic Success preset
        var tagStyle = StyleResolver.GetComputedStyle(arena, tag.RootNode);
        Assert.Equal(LightTheme.Alias.ColorSuccessBg.Packed, tagStyle.BackgroundRgba);
        Assert.Equal(LightTheme.Alias.ColorSuccessBorder.Packed, tagStyle.BorderColorRgba);
        Assert.Equal(LightTheme.Alias.ColorSuccess.Packed, tagStyle.TextColorRgba);
        Assert.Equal("Success", arena.GetText(tag.LabelNode));
        Assert.False(tag.CloseButtonNode.IsNone);

        // Verify all remaining semantic presets
        AntTagColor[] presets = [AntTagColor.Primary, AntTagColor.Warning, AntTagColor.Error, AntTagColor.Processing, AntTagColor.Default];
        uint[] expectedColors =
        [
            LightTheme.Alias.ColorPrimary.Packed,
            LightTheme.Alias.ColorWarning.Packed,
            LightTheme.Alias.ColorError.Packed,
            LightTheme.Alias.ColorInfo.Packed,
            TagToken.FromAlias(LightTheme.Alias).DefaultColor.Packed
        ];
        for (var i = 0; i < presets.Length; i++)
        {
            using (scheduler.EnterScope())
            {
                tag.Color = presets[i];
                scheduler.FlushFrame();
            }
            StyleResolver.ResolveDirtyTree(arena, tag.RootNode);
            Assert.Equal(expectedColors[i], StyleResolver.GetComputedStyle(arena, tag.RootNode).TextColorRgba);
        }

        // Custom solid color override (dark purple -> white text; light yellow -> dark text)
        var purple = ColorRgba.FromHex("#722ED1");
        using (scheduler.EnterScope())
        {
            tag.CustomColor = purple;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, tag.RootNode);
        var customStyle = StyleResolver.GetComputedStyle(arena, tag.RootNode);
        Assert.Equal(purple.Packed, customStyle.BackgroundRgba);
        Assert.Equal(new ColorRgba(255, 255, 255, 255).Packed, customStyle.TextColorRgba);

        // Clearing custom color + Bordered = false
        using (scheduler.EnterScope())
        {
            tag.CustomColor = null;
            tag.Color = AntTagColor.Error;
            tag.Bordered = false;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, tag.RootNode);
        var borderlessStyle = StyleResolver.GetComputedStyle(arena, tag.RootNode);
        Assert.Equal(LightTheme.Alias.ColorErrorBg.Packed, borderlessStyle.BackgroundRgba);
        Assert.Equal(EdgeInsets.Zero, borderlessStyle.Border);

        // Close cancelled by PreventDefault, then allowed
        var closeBtn = tag.CloseButtonNode;
        arena.DispatchEvent(closeBtn, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.Equal(1, closeCalls);
        Assert.False(tag.IsClosed);
        Assert.True(arena.IsAlive(closeBtn));

        allowClose = true;
        arena.DispatchEvent(closeBtn, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.Equal(2, closeCalls);
        Assert.True(tag.IsClosed);
        Assert.True(tag.CloseButtonNode.IsNone);
        Assert.False(arena.IsAlive(closeBtn));

        // Checkable tag click + keyboard toggle
        Assert.False(checkable.Checked);
        arena.DispatchEvent(checkable.RootNode, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        StyleResolver.ResolveDirtyTree(arena, checkable.RootNode);
        Assert.True(checkable.Checked);
        Assert.True((arena.GetState(checkable.RootNode) & ElementStateFlags.Checked) != 0);
        Assert.Equal(LightTheme.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(arena, checkable.RootNode).BackgroundRgba);

        var spaceKey = new RoutedEvent(EventKind.KeyDown, checkable.RootNode) { KeyCode = (ushort)VirtualKey.Space };
        arena.DispatchEvent(spaceKey);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.False(checkable.Checked);
        Assert.Equal([true, false], checkChanges);

        // Dark & Compact themes
        checkable.Checked = true;
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        checkable.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(arena, checkable.RootNode).BackgroundRgba);

        checkable.ApplyTheme(arena, in DarkCompactTheme, cache);
        Assert.Equal(TagToken.FromAlias(DarkCompactTheme.Alias).PaddingInline, StyleResolver.GetComputedStyle(arena, checkable.RootNode).Padding.Left);

        tag.Unmount(arena);
        tag.Dispose();
        checkable.Unmount(arena);
        checkable.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntBadge_CountOverflowShowZeroDotStatusAndChildSlot_WorkAcrossThemes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        AntBadge wrappedBadge;
        AntBadge statusBadge;
        NodeId avatarBox = NodeId.None;

        using (scheduler.EnterScope())
        {
            wrappedBadge = new AntBadge
            {
                Count = 120,
                OverflowCount = 99,
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    avatarBox = ctx.CreateElement(ElementTag.Div, "Avatar");
                    StyleResolver.SetInlineStyle(arena, avatarBox, new StyleDeclaration { Width = 40f, Height = 40f });
                    ctx.AttachChild(parent, avatarBox, before);
                }
            };
            wrappedBadge.Mount(arena, host);

            statusBadge = new AntBadge
            {
                Status = AntBadgeStatus.Success,
                Text = "Online"
            };
            statusBadge.Mount(arena, host);
        }

        wrappedBadge.ApplyTheme(arena, in LightTheme, cache);
        statusBadge.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 400f, 200f);

        // Overflow count formatting ("99+") and absolute corner positioning over child
        Assert.False(wrappedBadge.IndicatorNode.IsNone);
        Assert.Equal("99+", arena.GetText(wrappedBadge.IndicatorNode));
        Assert.Equal("99+", wrappedBadge.FormatDisplayCount());
        Assert.Equal(PositionType.Relative, LayoutStyleTable.GetStyle(arena, wrappedBadge.RootNode).Position);
        var indExt = LayoutStyleTable.GetStyle(arena, wrappedBadge.IndicatorNode);
        Assert.Equal(PositionType.Absolute, indExt.Position);
        Assert.True(indExt.HasZIndex && indExt.ZIndex == 10);
        Assert.Equal(LightTheme.Alias.ColorError.Packed, StyleResolver.GetComputedStyle(arena, wrappedBadge.IndicatorNode).BackgroundRgba);

        // Count = 0 hidden unless ShowZero = true
        using (scheduler.EnterScope())
        {
            wrappedBadge.Count = 0;
            scheduler.FlushFrame();
        }
        Assert.True(wrappedBadge.IndicatorNode.IsNone);

        using (scheduler.EnterScope())
        {
            wrappedBadge.ShowZero = true;
            scheduler.FlushFrame();
        }
        Assert.False(wrappedBadge.IndicatorNode.IsNone);
        Assert.Equal("0", arena.GetText(wrappedBadge.IndicatorNode));

        // Dot mode
        using (scheduler.EnterScope())
        {
            wrappedBadge.Dot = true;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, wrappedBadge.RootNode);
        var dotStyle = StyleResolver.GetComputedStyle(arena, wrappedBadge.IndicatorNode);
        Assert.Equal(6f, dotStyle.Width);
        Assert.Equal(6f, dotStyle.Height);

        // Standalone status badge colors across Light & Dark themes
        Assert.Equal(LightTheme.Alias.ColorSuccess.Packed, StyleResolver.GetComputedStyle(arena, statusBadge.StatusDotNode).BackgroundRgba);
        Assert.Equal("Online", arena.GetText(statusBadge.StatusTextNode));

        using (scheduler.EnterScope())
        {
            statusBadge.Status = AntBadgeStatus.Warning;
            statusBadge.Text = "Degraded";
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, statusBadge.RootNode);
        Assert.Equal(LightTheme.Alias.ColorWarning.Packed, StyleResolver.GetComputedStyle(arena, statusBadge.StatusDotNode).BackgroundRgba);
        Assert.Equal("Degraded", arena.GetText(statusBadge.StatusTextNode));

        statusBadge.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorWarning.Packed, StyleResolver.GetComputedStyle(arena, statusBadge.StatusDotNode).BackgroundRgba);

        statusBadge.ApplyTheme(arena, in DarkCompactTheme, cache);
        Assert.Equal(DarkCompactTheme.Alias.ColorText.Packed, StyleResolver.GetComputedStyle(arena, statusBadge.StatusTextNode).TextColorRgba);

        wrappedBadge.Unmount(arena);
        wrappedBadge.Dispose();
        statusBadge.Unmount(arena);
        statusBadge.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntTabs_LineAndCardKeyboardNavAndKeepAliveVsDestroy_WorkAcrossThemes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var focus = new FocusManager(arena);

        var pane1Mounts = 0;
        var pane2Mounts = 0;
        var changes = new List<string>();

        AntTabs tabs;
        using (scheduler.EnterScope())
        {
            tabs = new AntTabs
            {
                TabType = AntTabType.Line,
                ActiveKey = "t1",
                DestroyInactiveTabPane = false,
                FocusManager = focus,
                OnChange = key => changes.Add(key),
                Items =
                [
                    new AntTabItem
                    {
                        Key = "t1",
                        Label = "Overview",
                        Content = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                        {
                            pane1Mounts++;
                            var t = ctx.CreateElement(ElementTag.Text, "Pane1");
                            arena.SetText(t, $"Pane1#{pane1Mounts}");
                            ctx.AttachChild(parent, t, before);
                        }
                    },
                    new AntTabItem
                    {
                        Key = "t2",
                        Label = "Disabled",
                        Disabled = true,
                        ContentText = "Disabled pane"
                    },
                    new AntTabItem
                    {
                        Key = "t3",
                        Label = "Metrics",
                        Content = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                        {
                            pane2Mounts++;
                            var t = ctx.CreateElement(ElementTag.Text, "Pane3");
                            arena.SetText(t, $"Pane3#{pane2Mounts}");
                            ctx.AttachChild(parent, t, before);
                        }
                    }
                ]
            };
            tabs.Mount(arena, host);
        }

        tabs.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 600f, 300f);

        // Line mode ink bar active on t1, transparent on t3
        Assert.Equal(LightTheme.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(arena, tabs.GetInkBarNode("t1")).BackgroundRgba);
        Assert.Equal(0u, StyleResolver.GetComputedStyle(arena, tabs.GetInkBarNode("t3")).BackgroundRgba);
        Assert.Equal(1, pane1Mounts);
        Assert.Equal(0, pane2Mounts);
        var pane1Node = tabs.GetTabPaneNode("t1");
        Assert.True(arena.IsAlive(pane1Node));

        // Disabled tab click is ignored
        arena.DispatchEvent(tabs.GetTabHeaderNode("t2"), EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.Equal("t1", tabs.ActiveKey);
        Assert.Empty(changes);

        // Keyboard Right from t1 skips disabled t2 and activates t3 + updates FocusManager!
        focus.Focus(tabs.GetTabHeaderNode("t1"), FocusOrigin.Keyboard);
        var rightEvt = new RoutedEvent(EventKind.KeyDown, tabs.GetTabHeaderNode("t1")) { KeyCode = (ushort)VirtualKey.Right };
        arena.DispatchEvent(rightEvt);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        StyleResolver.ResolveDirtyTree(arena, tabs.RootNode);

        Assert.Equal("t3", tabs.ActiveKey);
        Assert.Equal(["t3"], changes);
        Assert.Equal(tabs.GetTabHeaderNode("t3"), focus.FocusedNode);
        Assert.Equal(LightTheme.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(arena, tabs.GetInkBarNode("t3")).BackgroundRgba);
        Assert.Equal(0u, StyleResolver.GetComputedStyle(arena, tabs.GetInkBarNode("t1")).BackgroundRgba);

        // Keep-alive: pane1 stayed alive & hidden; pane3 mounted lazily
        Assert.Equal(2, tabs.MountedPaneCount);
        Assert.True(arena.IsAlive(pane1Node));
        Assert.Equal(0f, StyleResolver.GetComputedStyle(arena, pane1Node).Opacity);
        Assert.Equal(1, pane2Mounts);

        // Keyboard Left wraps back to t1 without remounting pane1!
        var leftEvt = new RoutedEvent(EventKind.KeyDown, tabs.GetTabHeaderNode("t3")) { KeyCode = (ushort)VirtualKey.Left };
        arena.DispatchEvent(leftEvt);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        StyleResolver.ResolveDirtyTree(arena, tabs.RootNode);
        Assert.Equal("t1", tabs.ActiveKey);
        Assert.Equal(pane1Node, tabs.GetTabPaneNode("t1"));
        Assert.Equal(1, pane1Mounts);
        Assert.Equal(1f, StyleResolver.GetComputedStyle(arena, pane1Node).Opacity);

        // Switch to DestroyInactiveTabPane = true (lazy destroy mode)
        using (scheduler.EnterScope())
        {
            tabs.DestroyInactiveTabPane = true;
            scheduler.FlushFrame();
        }
        Assert.Equal(1, tabs.MountedPaneCount);
        var destroyPane1 = tabs.GetTabPaneNode("t1");
        Assert.True(arena.IsAlive(destroyPane1));
        Assert.True(tabs.GetTabPaneNode("t3").IsNone);

        using (scheduler.EnterScope())
        {
            tabs.ActiveKey = "t3";
            scheduler.FlushFrame();
        }
        Assert.Equal(1, tabs.MountedPaneCount);
        Assert.False(arena.IsAlive(destroyPane1));
        Assert.True(tabs.GetTabPaneNode("t1").IsNone);
        Assert.False(tabs.GetTabPaneNode("t3").IsNone);

        // Card type & Dark/Compact themes
        using (scheduler.EnterScope())
        {
            tabs.TabType = AntTabType.Card;
            scheduler.FlushFrame();
        }
        tabs.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(0f, StyleResolver.GetComputedStyle(arena, tabs.GetInkBarNode("t3")).Height);

        tabs.ApplyTheme(arena, in DarkCompactTheme, cache);
        var compactTabs = TabsToken.FromAlias(DarkCompactTheme.Alias);
        var tabWrapper = arena.GetTopology(tabs.GetTabHeaderNode("t3")).Parent;
        Assert.Equal(compactTabs.CardHeight, StyleResolver.GetComputedStyle(arena, tabWrapper).Height);

        tabs.Unmount(arena);
        tabs.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntTabs_SameKeyContentTextAndContentUpdates_RefreshMountedPanesInKeepAliveAndDestroyModes()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;

        string ReadPaneText(NodeId paneNode)
        {
            var child = arena.GetTopology(paneNode).FirstChild;
            return child.IsNone ? string.Empty : (arena.GetText(child) ?? string.Empty);
        }

        // 1. Default keep-alive mode (DestroyInactiveTabPane = false)
        var customSlotMounts = 0;
        WowSlot preservedSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
        {
            customSlotMounts++;
            var t = ctx.CreateElement(ElementTag.Text, "SlotPane");
            arena.SetText(t, $"Slot#{customSlotMounts}");
            ctx.AttachChild(parent, t, before);
        };

        var tabs = new AntTabs
        {
            ActiveKey = "t1",
            DestroyInactiveTabPane = false,
            Items =
            [
                new AntTabItem { Key = "t1", Label = "First", ContentText = "A" },
                new AntTabItem { Key = "t2", Label = "Second", Content = preservedSlot }
            ]
        };
        tabs.Mount(arena, host);
        scheduler.FlushFrame();

        var pane1 = tabs.GetTabPaneNode("t1");
        Assert.Equal("A", ReadPaneText(pane1));

        // Visit t2 so both t1 and t2 are mounted in keep-alive mode, then return to t1
        tabs.ActiveKey = "t2";
        scheduler.FlushFrame();
        var pane2 = tabs.GetTabPaneNode("t2");
        Assert.Equal(1, customSlotMounts);
        Assert.Equal("Slot#1", ReadPaneText(pane2));

        // Replace Items with same keys: t1 ContentText "A" -> "B" (while inactive!), t2 keeps same Content delegate
        tabs.Items =
        [
            new AntTabItem { Key = "t1", Label = "First Updated", ContentText = "B" },
            new AntTabItem { Key = "t2", Label = "Second Updated", Content = preservedSlot }
        ];
        scheduler.FlushFrame();

        // Pane nodes stay preserved (keep-alive), t2 slot was NOT remounted, and t1 text updated to "B"
        Assert.Equal(pane1, tabs.GetTabPaneNode("t1"));
        Assert.Equal(pane2, tabs.GetTabPaneNode("t2"));
        Assert.Equal(1, customSlotMounts);
        Assert.Equal("B", ReadPaneText(pane1));

        tabs.ActiveKey = "t1";
        scheduler.FlushFrame();
        Assert.Equal("B", ReadPaneText(tabs.GetTabPaneNode("t1")));

        // Active pane update ("B" -> "C") and empty -> non-empty transition
        tabs.Items =
        [
            new AntTabItem { Key = "t1", Label = "First V3", ContentText = "" },
            new AntTabItem { Key = "t2", Label = "Second Updated", Content = preservedSlot }
        ];
        scheduler.FlushFrame();
        Assert.Equal(string.Empty, ReadPaneText(pane1));

        tabs.Items =
        [
            new AntTabItem { Key = "t1", Label = "First V4", ContentText = "C" },
            new AntTabItem { Key = "t2", Label = "Second Updated", Content = preservedSlot }
        ];
        scheduler.FlushFrame();
        Assert.Equal("C", ReadPaneText(pane1));

        // 2. DestroyInactiveTabPane = true mode: replacing Items at same index & same key also updates ContentText
        tabs.DestroyInactiveTabPane = true;
        scheduler.FlushFrame();
        Assert.Equal("C", ReadPaneText(tabs.GetTabPaneNode("t1")));

        tabs.Items =
        [
            new AntTabItem { Key = "t1", Label = "First DestroyMode", ContentText = "D" },
            new AntTabItem { Key = "t2", Label = "Second Updated", Content = preservedSlot }
        ];
        scheduler.FlushFrame();
        Assert.Equal("D", ReadPaneText(tabs.GetTabPaneNode("t1")));

        tabs.Unmount(arena);
        tabs.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    [Fact]
    public void AntList_SlotsBorderedSplitSizesEmptyStateAndObservableKeyedUpdates_WorkAcrossThemes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        var items = new ObservableCollection<string>(["Alpha", "Beta", "Gamma"]);
        AntList<string, string> list;
        using (scheduler.EnterScope())
        {
            list = new AntList<string, string>
            {
                Items = items,
                KeySelector = static s => s,
                TextSelector = static s => $"Item: {s}",
                HeaderText = "Top Header",
                FooterText = "Bottom Footer",
                Bordered = true,
                Split = true,
                Size = AntListSize.Default,
                EmptyText = "Nothing here"
            };
            list.Mount(arena, host);
        }

        list.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 500f, 400f);

        Assert.False(list.HeaderNode.IsNone);
        Assert.False(list.FooterNode.IsNone);
        Assert.True(list.EmptyNode.IsNone);

        var betaNodeBefore = list.GetItemNode("Beta");
        Assert.False(betaNodeBefore.IsNone);
        Assert.Equal(LightTheme.Alias.ColorBorder.Packed, StyleResolver.GetComputedStyle(arena, list.RootNode).BorderColorRgba);

        // ObservableCollection Move preserves exact keyed NodeId!
        using (scheduler.EnterScope())
        {
            items.Move(1, 0);
            scheduler.FlushFrame();
        }
        Assert.Equal(betaNodeBefore, list.GetItemNode("Beta"));

        // Sizes: Small vs Large + DarkCompact theme
        using (scheduler.EnterScope())
        {
            list.Size = AntListSize.Small;
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, list.RootNode);
        var lightListToken = ListToken.FromAlias(LightTheme.Alias);
        Assert.Equal(lightListToken.ItemPaddingSMVertical, StyleResolver.GetComputedStyle(arena, betaNodeBefore).Padding.Top);

        using (scheduler.EnterScope())
        {
            list.Size = AntListSize.Large;
            scheduler.FlushFrame();
        }
        list.ApplyTheme(arena, in DarkCompactTheme, cache);
        var compactListToken = ListToken.FromAlias(DarkCompactTheme.Alias);
        Assert.Equal(compactListToken.ItemPaddingLGVertical, StyleResolver.GetComputedStyle(arena, betaNodeBefore).Padding.Top);
        Assert.Equal(DarkCompactTheme.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(arena, list.RootNode).BackgroundRgba);

        // Clearing ObservableCollection shows EmptyText reactively
        using (scheduler.EnterScope())
        {
            items.Clear();
            scheduler.FlushFrame();
        }
        Assert.False(list.EmptyNode.IsNone);
        Assert.Equal("Nothing here", arena.GetText(list.EmptyNode));

        // Adding back hides EmptyText
        using (scheduler.EnterScope())
        {
            items.Add("Delta");
            scheduler.FlushFrame();
        }
        Assert.True(list.EmptyNode.IsNone);
        Assert.False(list.GetItemNode("Delta").IsNone);

        list.Unmount(arena);
        list.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }

    private sealed record EmployeeRow(int Id, string Name, int Score, string Department);

    [Fact]
    public void AntTable_TenThousandRowsVirtualized_KeepsConstantArenaCountAndSupportsScrollSortFilterThemes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var baseline = arena.ActiveCount;
        var cache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        const int totalRows = 10_000;
        var rows = new EmployeeRow[totalRows];
        string[] depts = ["Core", "Render", "Style", "Compiler"];
        for (var i = 0; i < totalRows; i++)
        {
            rows[i] = new EmployeeRow(
                Id: i + 1,
                Name: $"Engineer-{i + 1:D5}",
                Score: (i * 37) % 1000,
                Department: depts[i % depts.Length]);
        }

        var sortEvents = new List<(string? Key, AntTableSortOrder Order)>();
        var clickedIds = new List<int>();
        var coreOnlyCol = new AntTableColumn<EmployeeRow>
        {
            Key = "dept",
            Title = "Department",
            Width = 140f,
            TextSelector = static r => r.Department,
            FilterPredicate = static r => string.Equals(r.Department, "Core", StringComparison.Ordinal),
            FilterEnabled = false
        };

        AntTable<EmployeeRow, int> table;
        using (scheduler.EnterScope())
        {
            table = new AntTable<EmployeeRow, int>
            {
                KeySelector = static r => r.Id,
                RowHeight = 40f,
                BodyHeight = 240f,
                Overscan = 2,
                Bordered = true,
                Zebra = true,
                EmptyText = "No Matching Records",
                Columns =
                [
                    new AntTableColumn<EmployeeRow>
                    {
                        Key = "id",
                        Title = "ID",
                        Width = 80f,
                        TextSelector = static r => r.Id.ToString(CultureInfo.InvariantCulture),
                        Comparer = Comparer<EmployeeRow>.Create(static (a, b) => a.Id.CompareTo(b.Id))
                    },
                    new AntTableColumn<EmployeeRow>
                    {
                        Key = "name",
                        Title = "Name",
                        TextSelector = static r => r.Name
                    },
                    new AntTableColumn<EmployeeRow>
                    {
                        Key = "score",
                        Title = "Score",
                        Width = 100f,
                        TextSelector = static r => r.Score.ToString(CultureInfo.InvariantCulture),
                        Comparer = Comparer<EmployeeRow>.Create(static (a, b) => a.Score.CompareTo(b.Score))
                    },
                    coreOnlyCol
                ],
                DataSource = rows,
                OnSortChange = (k, o) => sortEvents.Add((k, o)),
                OnRowClick = (r, _) => clickedIds.Add(r.Id)
            };
            table.Mount(arena, host);
        }

        table.ApplyTheme(arena, in LightTheme, cache);
        layout.ComputeLayout(arena, host, 800f, 500f);
        table.SyncWithLayout();
        layout.ComputeLayout(arena, host, 800f, 500f);

        Assert.NotNull(table.VirtualList);
        Assert.Equal(totalRows, table.ProcessedRows.Count);
        Assert.Equal(totalRows * 40f, table.VirtualList!.TotalContentHeight);

        // 1. Constant O(visible) active NodeArena count for 10,000 rows!
        var mountedAtTop = table.VirtualList.MountedItemCount;
        var activeAtTop = arena.ActiveCount;
        Assert.InRange(mountedAtTop, 6, 15);
        Assert.True(activeAtTop < 220, $"Expected constant small arena count for 10,000 rows, got {activeAtTop}.");

        // Verify zebra + hover + selection styles on visible rows
        Assert.True(table.TryGetMountedRowNode(0, out var row0));
        Assert.True(table.TryGetMountedRowNode(1, out var row1));
        var lightTableToken = TableToken.FromAlias(LightTheme.Alias);
        Assert.Equal(lightTableToken.BodyBg.Packed, StyleResolver.GetComputedStyle(arena, row0).BackgroundRgba);
        Assert.Equal(lightTableToken.RowZebraBg.Packed, StyleResolver.GetComputedStyle(arena, row1).BackgroundRgba);

        arena.SetStateFlag(row0, ElementStateFlags.Hover, true);
        StyleResolver.ResolveDirtyTree(arena, row0);
        Assert.Equal(lightTableToken.RowHoverBg.Packed, StyleResolver.GetComputedStyle(arena, row0).BackgroundRgba);
        arena.SetStateFlag(row0, ElementStateFlags.Hover, false);
        StyleResolver.ResolveDirtyTree(arena, row0);

        arena.DispatchEvent(row1, EventKind.Click);
        Assert.Equal([2], clickedIds);

        using (scheduler.EnterScope())
        {
            table.SelectRow(2);
            scheduler.FlushFrame();
        }
        StyleResolver.ResolveDirtyTree(arena, row1);
        Assert.Equal(lightTableToken.RowSelectedBg.Packed, StyleResolver.GetComputedStyle(arena, row1).BackgroundRgba);

        // 2. Scroll deep into 10,000 rows (index 5,000 & 9,995) — active NodeArena count stays constant!
        table.ScrollToRow(5_000, ScrollAlignment.Start);
        layout.ComputeLayout(arena, host, 800f, 500f);
        table.SyncWithLayout();
        layout.ComputeLayout(arena, host, 800f, 500f);

        Assert.True(table.TryGetMountedRowNode(5_000, out var row5000));
        Assert.False(table.TryGetMountedRowNode(0, out _));
        Assert.InRange(arena.ActiveCount, activeAtTop - 40, activeAtTop + 40);
        var topSpacerH = arena.GetBoxModel(table.VirtualList.TopSpacerNode).BorderBox.Height;
        Assert.Equal(table.VirtualList.CurrentRange.StartIndex * 40f, topSpacerH);
        Assert.True(arena.IsAlive(row5000));

        table.ScrollToRow(9_999, ScrollAlignment.End);
        layout.ComputeLayout(arena, host, 800f, 500f);
        table.SyncWithLayout();
        layout.ComputeLayout(arena, host, 800f, 500f);

        Assert.True(table.TryGetMountedRowNode(9_995, out _));
        Assert.True(table.TryGetMountedRowNode(9_999, out _));
        Assert.InRange(arena.ActiveCount, activeAtTop - 40, activeAtTop + 40);

        // 3. Three-state sorting via header click: None -> Ascend -> Descend -> None
        var scoreTh = table.GetHeaderCellNode("score");
        Assert.False(scoreTh.IsNone);

        arena.DispatchEvent(scoreTh, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        StyleResolver.ResolveDirtyTree(arena, table.RootNode);
        Assert.Equal("score", table.SortColumnKey);
        Assert.Equal(AntTableSortOrder.Ascend, table.SortOrder);
        Assert.Equal(0, table.ProcessedRows[0].Score);
        Assert.Equal(999, table.ProcessedRows[^1].Score);
        Assert.Contains("▲", arena.GetText(scoreTh) ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(lightTableToken.HeaderSortActiveBg.Packed, StyleResolver.GetComputedStyle(arena, scoreTh).BackgroundRgba);

        arena.DispatchEvent(scoreTh, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.Equal(AntTableSortOrder.Descend, table.SortOrder);
        Assert.Equal(999, table.ProcessedRows[0].Score);
        Assert.Equal(0, table.ProcessedRows[^1].Score);
        Assert.Contains("▼", arena.GetText(scoreTh) ?? string.Empty, StringComparison.Ordinal);

        arena.DispatchEvent(scoreTh, EventKind.Click);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.Null(table.SortColumnKey);
        Assert.Equal(AntTableSortOrder.None, table.SortOrder);
        Assert.Equal(1, table.ProcessedRows[0].Id);
        Assert.Equal(3, sortEvents.Count);

        // 4. Column FilterPredicate + table-level RowFilter + Empty State
        using (scheduler.EnterScope())
        {
            table.SetColumnFilterEnabled("dept", true);
            scheduler.FlushFrame();
        }
        Assert.Equal(2_500, table.ProcessedRows.Count);
        Assert.All(table.ProcessedRows.Take(20), static r => Assert.Equal("Core", r.Department));

        using (scheduler.EnterScope())
        {
            table.RowFilter = static r => r.Score > 10_000;
            scheduler.FlushFrame();
        }
        Assert.Empty(table.ProcessedRows);
        Assert.False(table.EmptyNode.IsNone);
        Assert.Equal("No Matching Records", arena.GetText(table.EmptyNode));

        using (scheduler.EnterScope())
        {
            table.RowFilter = null;
            table.SetColumnFilterEnabled("dept", false);
            scheduler.FlushFrame();
        }
        Assert.Equal(totalRows, table.ProcessedRows.Count);
        Assert.True(table.EmptyNode.IsNone);

        // 5. Light / Dark / Dark+Compact themes + TableTokenPatch + DataDisplayThemeRegistry
        table.ApplyTheme(arena, in DarkTheme, cache);
        Assert.Equal(DarkTheme.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(arena, table.RootNode).BackgroundRgba);

        var customTablePatch = new TableTokenPatch { HeaderBg = ColorRgba.FromHex("#222244") };
        table.ApplyTheme(arena, in DarkCompactTheme, cache, in customTablePatch);
        Assert.Equal(ColorRgba.FromHex("#222244").Packed, StyleResolver.GetComputedStyle(arena, table.HeaderRowNode).BackgroundRgba);

        var coordinator = new ThemeSwitchCoordinator();
        DataDisplayThemeRegistry.RegisterDataDisplayComponents(coordinator);
        Assert.Equal(6, coordinator.RegisteredComponentTypeCount);

        table.Unmount(arena);
        table.Dispose();
        Assert.Equal(baseline, arena.ActiveCount);
    }
}
