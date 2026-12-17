using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdSubcomponentsAndRegistryTests
{
    [Fact]
    public void AllNineSubcomponents_RenderInteractAndSwitchThemeCleanly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var light = ThemeEngine.Resolve();
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });

        using var scope = scheduler.EnterScope();

        var linkClicked = false;
        var link = new AntLink { Text = "Ant Design", Href = "https://ant.design", OnClick = () => linkClicked = true };
        var linkNode = link.Mount(arena, root);
        link.ApplyTheme(arena, in light, cache);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, linkNode));
        Assert.True(linkClicked);

        var compact = new AntSpaceCompact { Block = true };
        compact.Mount(arena, root);
        compact.ApplyTheme(arena, in light, cache);

        var ta = new AntTextArea { MaxLength = 10, ShowCount = true, AllowClear = true };
        ta.Mount(arena, root);
        ta.ApplyTheme(arena, in light, cache);
        ta.TextValue = "0123456789ABCDEF";
        Assert.Equal("0123456789", ta.TextValue);
        Assert.Equal("10 / 10", ta.CountLabel);

        var pwd = new AntInputPassword { DefaultValue = "secret" };
        pwd.Mount(arena, root);
        pwd.ApplyTheme(arena, in light, cache);
        Assert.Equal("••••••", pwd.DisplayValue);
        pwd.ToggleVisibility();
        Assert.Equal("secret", pwd.DisplayValue);

        var searched = string.Empty;
        var search = new AntInputSearch { EnterButtonText = "Go", OnSearch = q => searched = q };
        search.Mount(arena, root);
        search.ApplyTheme(arena, in light, cache);
        search.Query = "wowui";
        search.SubmitSearch();
        Assert.Equal("wowui", searched);

        var otp = new AntInputOtp { Length = 4, Mask = true, Formatter = s => s.ToUpperInvariant() };
        otp.Mount(arena, root);
        otp.ApplyTheme(arena, in light, cache);
        otp.SetCode("ab1299");
        Assert.Equal("AB12", otp.OtpValue);
        otp.Backspace();
        Assert.Equal("AB1", otp.OtpValue);

        var ribbon = new AntBadgeRibbon { Text = "VIP", Placement = AntBadgeRibbonPlacement.Start };
        ribbon.Mount(arena, root);
        ribbon.ApplyTheme(arena, in dark, cache);

        var meta = new AntCardMeta { AvatarText = "W", Title = "WowUI", Description = "Native GPU UI" };
        meta.Mount(arena, root);
        meta.ApplyTheme(arena, in dark, cache);

        var gridClicked = false;
        var cardGrid = new AntCardGrid { Hoverable = true, OnClick = () => gridClicked = true };
        var cgNode = cardGrid.Mount(arena, root);
        cardGrid.ApplyTheme(arena, in dark, cache);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, cgNode));
        Assert.True(gridClicked);

        link.Unmount(arena);
        compact.Unmount(arena);
        ta.Unmount(arena);
        pwd.Unmount(arena);
        search.Unmount(arena);
        otp.Unmount(arena);
        ribbon.Unmount(arena);
        meta.Unmount(arena);
        cardGrid.Unmount(arena);
    }

    [Fact]
    public void AntdFullThemeRegistry_RegistersAll70PlusComponentStyleFactories()
    {
        var cache = new StyleSheetCache();
        var coordinator = new ThemeSwitchCoordinator();
        var config = new ConfigProvider();

        AntdFullThemeRegistry.RegisterAllComponents(coordinator, config);

        // Verify mounted-only switch updates mounted styles with zero errors
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var icon = new AntIcon { Name = AntIconName.Check };
        icon.Mount(arena, root);
        coordinator.MountComponentType(AntIcon.StyleKey);

        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var stats = coordinator.SwitchTheme(arena, root, in dark, cache);
        Assert.Equal(1, stats.MountedComponentTypeCount);
        Assert.True(stats.UnmountedComponentTypeCount >= 70);

        coordinator.UnmountComponentType(AntIcon.StyleKey);
        icon.Unmount(arena);
    }
}
