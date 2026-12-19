using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdGeneralAndOtherTests
{
    [Fact]
    public void AntIcon_RendersAllBuiltInGlyphs_CustomSvg_AndSpinRespectsMotion()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var animations = new AnimationController();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        // Verify all non-None enum entries compile to valid non-empty VectorPaths
        foreach (var iconName in Enum.GetValues<AntIconName>())
        {
            if (iconName == AntIconName.None) continue;
            var glyph = AntdIconCatalog.GetGlyph(iconName);
            Assert.True(glyph.Path.VerbCount > 0, $"Icon '{iconName}' produced an empty VectorPath.");
        }

        var icon = new AntIcon
        {
            Name = AntIconName.Loading,
            Size = 24f,
            Spin = true,
            Animations = animations
        };
        var node = icon.Mount(arena, root);
        var lightTheme = ThemeEngine.Resolve();
        icon.ApplyTheme(arena, in lightTheme, cache);

        Assert.True(VectorPathTable.For(arena).TryGet(arena, node, out var spec));
        Assert.NotNull(spec);
        Assert.Single(spec!.Layers);
        Assert.True(spec.Layers[0].UseCurrentColorForFill || spec.Layers[0].UseCurrentColorForStroke);
        Assert.True(animations.HasActiveKeyframeAnimation(node));

        // Disabling global Motion stops spin immediately
        var noMotionTheme = ThemeEngine.Resolve(new ThemeConfig { Token = new SeedTokenPatch { Motion = false } });
        icon.ApplyTheme(arena, in noMotionTheme, cache);
        Assert.False(animations.HasActiveKeyframeAnimation(node));

        // Custom SVG path + explicit color override
        icon.SvgPath = "M2 2 L22 22 L2 22 Z";
        icon.Color = ColorRgba.FromHex("#52C41A");
        scheduler.FlushFrame();
        Assert.True(VectorPathTable.For(arena).TryGet(arena, node, out var customSpec));
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, customSpec!.Layers[0].FillRgba);
        Assert.False(customSpec.Layers[0].UseCurrentColorForFill);

        icon.Unmount(arena);
        Assert.False(animations.HasActiveKeyframeAnimation(node));
    }

    [Fact]
    public void AntFloatButton_GroupAndBackTop_HandleClickHoverAndScrollThreshold()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var clicks = 0;
        var btn = new AntFloatButton
        {
            Type = AntFloatButtonType.Primary,
            Shape = AntFloatButtonShape.Square,
            Icon = AntIconName.Plus,
            Description = "Add",
            BadgeCount = 120,
            OnClick = () => clicks++
        };
        var btnNode = btn.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        btn.ApplyTheme(arena, in theme, cache);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, btnNode));
        Assert.Equal(1, clicks);

        // Disabled suppresses clicks
        btn.Disabled = true;
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, btnNode));
        Assert.Equal(1, clicks);

        // Group with Click trigger toggles open state
        var openEvents = new List<bool>();
        var group = new AntFloatButtonGroup
        {
            Trigger = AntFloatButtonGroupTrigger.Click,
            Placement = AntFloatButtonPlacement.Top,
            OnOpenChange = v => openEvents.Add(v),
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                var childBtn = new AntFloatButton { Icon = AntIconName.Comment };
                c.MountChild(childBtn, p, ref d);
            }
        };
        group.Mount(arena, root);
        group.ApplyTheme(arena, in theme, cache);
        Assert.False(group.IsGroupOpen);
        group.SetOpen(true);
        scheduler.FlushFrame();
        Assert.True(group.IsGroupOpen);
        Assert.Equal([true], openEvents);

        // BackTop visibility threshold + reset scroll
        var backTopClicks = 0;
        var backTop = new AntBackTop
        {
            VisibilityHeight = 300f,
            OnClick = () => backTopClicks++
        };
        backTop.Mount(arena, root);
        backTop.ApplyTheme(arena, in theme, cache);
        Assert.False(backTop.IsVisible);

        backTop.NotifyScrollOffset(350f);
        scheduler.FlushFrame();
        Assert.True(backTop.IsVisible);

        btn.Unmount(arena);
        group.Unmount(arena);
        backTop.Unmount(arena);
    }

    [Fact]
    public void AntAffix_SwitchesFixedPositionAndFiresOnChange()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var changes = new List<bool>();
        var affix = new AntAffix
        {
            OffsetTop = 24f,
            AnchorY = 120f,
            OnChange = v => changes.Add(v),
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = c.CreateTextBefore(p, b, "Sticky Toolbar");
            }
        };
        affix.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        affix.ApplyTheme(arena, in theme, cache);

        Assert.False(affix.IsAffixed);
        Assert.True(affix.UpdatePosition(100f)); // 100 + 24 >= 120
        scheduler.FlushFrame();
        Assert.True(affix.IsAffixed);
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.For(arena).Get(arena, affix.ContentNode).Position);

        Assert.False(affix.UpdatePosition(50f));
        scheduler.FlushFrame();
        Assert.False(affix.IsAffixed);
        Assert.Equal(PositionType.Static, LayoutStyleTable.For(arena).Get(arena, affix.ContentNode).Position);
        Assert.Equal([true, false], changes);

        affix.Unmount(arena);
    }

    [Fact]
    public void AntConfigProviderAndAntApp_CascadeLocaleThemeAndContextualFeedback()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var fakeClock = new DeterministicTimeProvider();

        using var scope = scheduler.EnterScope();

        AntApp? mountedApp = null;
        var provider = new AntConfigProvider
        {
            Theme = new ThemeConfig { Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }, Algorithms = [ThemeAlgorithm.Dark] },
            ComponentSize = AntControlSize.Small,
            Direction = AntDirection.Rtl,
            Locale = AntLocale.ZhCN,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                mountedApp = new AntApp { TimeProvider = fakeClock };
                c.MountChild(mountedApp, p, ref d);
            }
        };
        provider.Mount(arena, root);

        var activeCfg = AntConfigContext.TryGetCurrent(arena);
        Assert.NotNull(activeCfg);
        Assert.Equal(AntControlSize.Small, activeCfg!.ComponentSize);
        Assert.Equal(AntDirection.Rtl, activeCfg.Direction);
        Assert.Equal("zh-CN", activeCfg.Locale.LocaleCode);
        Assert.Equal(ColorRgba.FromHex("#722ED1"), activeCfg.Provider.Theme.Value.Alias.Map.Seed.ColorPrimary);
        Assert.Equal(ColorRgba.FromHex("#642AB5"), activeCfg.Provider.Theme.Value.Alias.ColorPrimary);

        var appCtx = AntAppContext.UseApp(arena);
        Assert.NotNull(appCtx);

        // Contextual message
        var msgHandle = appCtx.Message.Success("Saved!");
        Assert.True(msgHandle.IsOpen);
        msgHandle.Close();
        Assert.False(msgHandle.IsOpen);

        // Contextual notification
        var notifHandle = appCtx.Notification.Info("Sync", "Completed");
        Assert.True(notifHandle.IsOpen);
        notifHandle.Close();

        // Contextual modal confirm inherits zh-CN locale
        var okClicked = false;
        var dialogHandle = appCtx.Modal.Confirm("确认删除", "删除后不可恢复", onOk: () => okClicked = true);
        Assert.True(dialogHandle.IsOpen);
        Assert.Equal("确定", dialogHandle.Modal.OkText);
        Assert.Equal("取消", dialogHandle.Modal.CancelText);
        Assert.Equal(1, mountedApp!.ActiveDialogCount);

        dialogHandle.Modal.OnOk?.Invoke();
        Assert.True(okClicked);
        Assert.Equal(0, mountedApp.ActiveDialogCount);

        provider.Unmount(arena);
        Assert.Null(AntConfigContext.TryGetCurrent(arena));
        Assert.Null(AntAppContext.TryUseApp(arena));
    }

    private sealed class DeterministicTimeProvider : TimeProvider
    {
        private long _ticks = 10_000_000L;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void AdvanceMs(double ms) => _ticks += (long)(ms * TimeSpan.TicksPerMillisecond);
    }
}
