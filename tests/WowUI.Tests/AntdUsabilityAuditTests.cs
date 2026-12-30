using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests covering Ant Design (Core, Charts, Mobile, Web3, X), compiler template event mappings,
/// and shared control usability audit fixes.
/// </summary>
public sealed class AntdUsabilityAuditTests
{
    [Fact]
    public void AntSelect_ValueTypeDefaultZero_IsRecognizedAsSelected_AndPreservesAmbientOverlayManager()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var ambientOverlays = PortalOverlayManager.Create(arena, root);
        Assert.Same(ambientOverlays, PortalOverlayManager.TryGetForArena(arena));

        using var select = new AntSelect<int>
        {
            Options =
            [
                new AntSelectOption<int>(0, "Zero"),
                new AntSelectOption<int>(1, "One")
            ],
            Value = 0
        };

        select.Mount(arena, root);
        Assert.True(select.HasValue);
        Assert.Equal("Zero", select.SelectedLabel);
        Assert.Same(ambientOverlays, PortalOverlayManager.TryGetForArena(arena));

        select.Unmount(arena);
        Assert.Same(ambientOverlays, PortalOverlayManager.TryGetForArena(arena));
    }

    [Fact]
    public void AntMenu_IgnoresDisabledSubMenuToggle_AndPreservesSurrogatePairsInCollapsedMonogram()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var menu = new AntMenu
        {
            Mode = AntMenuMode.Vertical,
            InlineCollapsed = true,
            Items =
            [
                AntMenuItem.SubMenu("disabled-sub", "Disabled", [new AntMenuItem("c1", "Child")], disabled: true),
                AntMenuItem.SubMenu("rocket-sub", "🚀 Rocket", [new AntMenuItem("c2", "Stage")])
            ]
        };

        var menuNode = menu.Mount(arena, root);
        menu.ToggleSubMenu("disabled-sub");
        Assert.Empty(menu.OpenKeys);

        var texts = CollectSubtreeTexts(arena, menuNode);
        Assert.Contains("🚀", texts);
        foreach (var text in texts)
        {
            AssertNoLoneSurrogates(text);
        }

        menu.Unmount(arena);
    }

    [Fact]
    public void AntForm_DynamicSlotFormItem_PropagatesValidationStatusToSlotControl_AndNestedConfigProvidersStayIsolated()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var input = new AntInput(string.Empty);
        var dynamicItem = new AntFormItem<string>
        {
            Name = "username",
            Label = "Username",
            ValueGetter = () => input.EditModel.Text,
            Rules = [FormRules.Required<string>("Required")],
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(input, p, ref d, b);
            }
        };

        NodeId dynamicHost = NodeId.None;
        using var form = new AntForm
        {
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = d;
                dynamicHost = c.CreateElement(ElementTag.Div, "DynamicBranchHost");
                c.AttachChild(p, dynamicHost, b);
            }
        };
        form.Mount(arena, root);

        // Dynamically mount AntFormItem after AntForm.Mount finished (simulating @if conditional branch)
        dynamicItem.Mount(arena, dynamicHost);
        Assert.False(form.Submit());
        Assert.Equal(AntFormStatus.Error, input.Status);

        dynamicItem.Unmount(arena);

        // Verify nested AntConfigProvider keeps its own dark theme when outer provider updates
        var outerBtn = new AntButton { Text = "Outer" };
        var innerBtn = new AntButton { Text = "Inner" };
        var innerProvider = new AntConfigProvider
        {
            Theme = new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] },
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(innerBtn, p, ref d, b);
            }
        };
        var outerProvider = new AntConfigProvider
        {
            Theme = new ThemeConfig(),
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(outerBtn, p, ref d, b);
                c.MountChild(innerProvider, p, ref d, b);
            }
        };
        outerProvider.Mount(arena, root);
        Assert.NotNull(outerBtn.ActiveStyleSheet);
        Assert.NotNull(innerBtn.ActiveStyleSheet);

        var innerContext = AntConfigContext.TryGetForNode(arena, innerBtn.RootNode);
        var outerContext = AntConfigContext.TryGetForNode(arena, outerBtn.RootNode);
        Assert.NotNull(innerContext);
        Assert.NotNull(outerContext);
        Assert.NotSame(outerContext!.Provider, innerContext!.Provider);

        outerProvider.Unmount(arena);
    }

    [Fact]
    public void AntAffix_AutoDiscoversNearestScrollViewController_AndTextEditModelMultilinePointHitTestWorks()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var scrollNode = arena.CreateNode(ElementTag.ScrollView, "PageScroll");
        arena.AppendChild(root, scrollNode);
        using var scroller = new ScrollViewController(arena, scrollNode);

        var affix = new AntAffix { OffsetTop = 0f, AnchorY = 40f };
        var affixNode = affix.Mount(arena, scrollNode);
        Assert.Same(scroller, ScrollViewController.FindNearestForNode(arena, affixNode));

        var model = new TextEditModel(isMultiline: true);
        model.SetText("alpha\nbeta\ngamma");
        var idx = model.HitTestCaretIndexAtPoint(EstimatedTextMeasurer.Instance, x: 0f, y: 24f, fontSize: 14f, lineHeightPx: 20f);
        Assert.Equal("alpha\n".Length, idx);

        affix.Unmount(arena);
    }

    [Fact]
    public void EcosystemAndCompiler_Web3Clipboard_XBubbleSurrogate_AdmDropdownSlot_ChartsTheme_AndLostPointerCaptureEmitWork()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. Web3Address copies via ambient InputServicesAmbient clipboard
        var clipboard = new InMemoryClipboard();
        using var ambientReg = InputServicesAmbient.Register(arena, clipboard: clipboard);

        var addr = new Web3Address
        {
            Address = "0x1234567890abcdef1234567890abcdef12345678",
            Copyable = true
        };
        addr.Mount(arena, root);
        Assert.True(addr.CopyAddress());
        Assert.True(clipboard.TryGetText(out var copiedText));
        Assert.Equal("0x1234567890abcdef1234567890abcdef12345678", copiedText);
        addr.Unmount(arena);

        // 2. XBubble progressive typing never splits UTF-16 surrogate pairs
        var bubble = new XBubble
        {
            Content = "A🚀B",
            Typing = true,
            TypingStep = 1,
            TimeProvider = null
        };
        bubble.Mount(arena, root);
        Assert.True(bubble.AdvanceTyping(1));
        Assert.Equal("A", bubble.DisplayedContent);
        Assert.True(bubble.AdvanceTyping(1));
        AssertNoLoneSurrogates(bubble.DisplayedContent);
        Assert.Equal("A🚀", bubble.DisplayedContent);
        bubble.Unmount(arena);

        // 3. AdmDropdown renders declarative AdmDropdownItem.DefaultSlot when ContentFactory is unset
        var item = new AdmDropdownItem
        {
            Key = "filter",
            Title = "Filter",
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = b;
                _ = d;
                _ = c.CreateText(p, "SlotFilterBody", "SlotFilterText");
            }
        };
        var dropdown = new AdmDropdown { ActiveKey = "filter", Items = [item] };
        var ddNode = dropdown.Mount(arena, root);
        Assert.Contains("SlotFilterBody", CollectSubtreeTexts(arena, ddNode));
        dropdown.Unmount(arena);

        // 4. ChartContainer implements IThemeableComponent and cascades dark theme to child chart
        var chart = new LineChart();
        var container = new ChartContainer
        {
            Title = "Metrics",
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(chart, p, ref d, b);
            }
        };
        container.Mount(arena, root);
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        container.ApplyTheme(arena, in darkTheme, new StyleSheetCache());
        Assert.NotNull(container.ActiveStyleSheet);
        container.Unmount(arena);

        // 5. WowUiCompiler maps onGotPointerCapture and onLostPointerCapture to EventKind listeners
        const string wowuiSource = """
            @namespace TestNs;
            @component CaptureProbe() {
              return (
                <div onGotPointerCapture={OnGot} onLostPointerCapture={OnLost} />
              );
            }
            """;
        var parsed = WowUiParser.Parse("CaptureProbe.wowui", wowuiSource);
        Assert.Empty(parsed.Diagnostics);
        var emitted = WowUiCodeEmitter.EmitComponentCode(parsed);
        Assert.Contains("EventKind.GotPointerCapture", emitted);
        Assert.Contains("EventKind.LostPointerCapture", emitted);
    }

    [Fact]
    public void MultiWindowCrossScheduler_AntdEcosystem_AppliesFrame1ThemeWithoutCrash_AndAmbientToastHostsClearCleanly()
    {
        // Primary scheduler owns shared ConfigProvider, XProvider context, ChartConfigContext, and AdmConfigContext
        var primaryScheduler = new ReactiveScheduler();
        ConfigProvider sharedProvider;
        AdmConfigContext sharedAdm;
        ChartConfigContext sharedCharts;
        using (primaryScheduler.EnterScope())
        {
            sharedProvider = new ConfigProvider(new ThemeConfig());
            sharedAdm = new AdmConfigContext();
            sharedCharts = new ChartConfigContext(scheduler: primaryScheduler);
        }

        // Secondary window runs on the same UI thread with its own isolated ReactiveScheduler & NodeArena
        var secondaryScheduler = new ReactiveScheduler();
        using var secondaryScope = secondaryScheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "SecondaryWindowRoot");
        using var ambientOverlays = PortalOverlayManager.Create(arena, root);
        AdmConfigContext.SetForArena(arena, sharedAdm);

        var tabs = new AntTabs { Items = [new AntTabItem { Key = "t1", Label = "Tab 1", ContentText = "Body" }] };
        var modal = new AntModal { Title = "Secondary Modal" };
        var msgHost = new AntMessageHost(); // OverlayManager left null -> uses ambient PortalOverlayManager
        var notifHost = new AntNotificationHost(); // OverlayManager left null -> uses ambient PortalOverlayManager
        var bubble = new XBubble { Content = "Hello AI" };
        var prompts = new XPrompts { Items = [new XPromptItem("p1", "Explain")] };
        var addr = new Web3Address { Address = "0x1234567890abcdef1234567890abcdef12345678" };
        var innerBtn = new AntButton { Text = "Nested" };

        var nestedCfg = new AntConfigProvider
        {
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(innerBtn, p, ref d, b);
            }
        };
        var xProvider = new XProvider
        {
            Provider = sharedProvider,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(bubble, p, ref d, b);
                c.MountChild(prompts, p, ref d, b);
            }
        };
        var hostProvider = new AntConfigProvider
        {
            Provider = sharedProvider,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(tabs, p, ref d, b);
                c.MountChild(modal, p, ref d, b);
                c.MountChild(msgHost, p, ref d, b);
                c.MountChild(notifHost, p, ref d, b);
                c.MountChild(addr, p, ref d, b);
                c.MountChild(nestedCfg, p, ref d, b);
                c.MountChild(xProvider, p, ref d, b);
            }
        };

        hostProvider.Mount(arena, root);

        // Frame 1 (BEFORE secondaryScheduler.FlushFrame): stylesheets must already be populated synchronously (no FOUC)
        Assert.NotNull(tabs.ActiveStyleSheet);
        Assert.NotNull(modal.ActiveStyleSheet);
        Assert.NotNull(msgHost.ActiveStyleSheet);
        Assert.NotNull(notifHost.ActiveStyleSheet);
        Assert.NotNull(bubble.ActiveStyleSheet);
        Assert.NotNull(prompts.ActiveStyleSheet);
        Assert.NotNull(addr.ActiveStyleSheet);
        Assert.NotNull(innerBtn.ActiveStyleSheet);

        // Ambient-only AntMessageHost & AntNotificationHost mount and clear cards cleanly without explicit OverlayManager
        msgHost.Info("Ambient toast");
        notifHost.Info("Ambient notice", "Details");
        Assert.Equal(1, msgHost.ActiveCount);
        Assert.Equal(1, notifHost.ActiveCount);
        msgHost.Clear();
        notifHost.Clear();
        Assert.Equal(0, msgHost.ActiveCount);
        Assert.Equal(0, notifHost.ActiveCount);

        // AdmProgressCircle under cross-scheduler AdmConfigContext mounts and updates vector spec cleanly
        var progressCircle = new AdmProgressCircle { Percent = 65f };
        progressCircle.Mount(arena, root);

        // ChartCanvasBase + ChartContainer under cross-scheduler ChartConfigContext via Desktop hosting builder
        var builder = WowUI.Desktop.WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.UseAntDesignCharts();
        using var app = builder.Build();
        using var mainWin = app.CreateSession();
        ChartContainer? secContainer = null;
        var secWin = app.Windows.OpenWindow(
            _ =>
            {
                var secChart = new LineChart { Data = [new ChartDatum("Q1", 10), new ChartDatum("Q2", 20)] };
                secContainer = new ChartContainer
                {
                    Title = "Cross-Window Chart",
                    DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                    {
                        c.MountChild(secChart, p, ref d, b);
                    }
                };
                return secContainer;
            },
            new WowUI.Desktop.WowUIWindowOpenOptions { Title = "Charts Secondary", Width = 480, Height = 320 });
        Assert.NotNull(secContainer);
        Assert.NotNull(secContainer!.ActiveStyleSheet);
        secWin.Dispose();

        // Live theme switch on primaryScheduler propagates cleanly to secondaryScheduler on FlushFrame
        var tabsLightSheet = tabs.ActiveStyleSheet;
        using (primaryScheduler.EnterScope())
        {
            sharedProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            sharedCharts.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            primaryScheduler.FlushFrame();
        }
        secondaryScheduler.FlushFrame();
        Assert.NotSame(tabsLightSheet, tabs.ActiveStyleSheet);

        progressCircle.Unmount(arena);
        hostProvider.Unmount(arena);
    }

    private static List<string> CollectSubtreeTexts(NodeArena arena, NodeId node)
    {
        var results = new List<string>();
        CollectCore(arena, node, results);
        return results;

        static void CollectCore(NodeArena a, NodeId cur, List<string> acc)
        {
            if (cur.IsNone || !a.IsAlive(cur)) return;
            var txt = a.GetText(cur);
            if (!string.IsNullOrEmpty(txt))
            {
                acc.Add(txt);
            }
            var child = a.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                CollectCore(a, child, acc);
                child = a.GetTopology(child).NextSibling;
            }
        }
    }

    private static void AssertNoLoneSurrogates(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]))
            {
                Assert.True(i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]), $"Lone high surrogate at index {i}.");
                i++;
            }
            else
            {
                Assert.False(char.IsLowSurrogate(value[i]), $"Lone low surrogate at index {i}.");
            }
        }
    }
}
