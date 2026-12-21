using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Desktop;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for Issue #1: scoped stylesheets on statically nested, slot-projected,
/// and dynamically mounted (@if / @switch / @for) child .wowui components must automatically
/// apply on mount and update when switching themes.
/// </summary>
public sealed class Issue1ScopedChildThemeTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        return builder;
    }

    [Fact]
    public void UseAntDesign_AutoAppliesScopedStylesToStaticAndDynamicWowUiChildren_AndUpdatesOnThemeSwitch()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        using var app = builder.Build();
        using var session = app.CreateSession<ReactCompositionDemo>();
        var root = Assert.IsType<ReactCompositionDemo>(session.RootComponent);
        var provider = app.Services.GetRequiredService<ConfigProvider>();

        _ = session.RenderFrame(16.0);

        var light = provider.Theme.Value;
        Assert.NotNull(root.MainCardRef);

        // Root and statically nested WowCard receive their <style scoped> styles automatically without manual ApplyTheme
        Assert.Equal(light.Alias.ColorBgLayout.Packed, session.Arena.GetVisualStyle(root.RootNode).BackgroundRgba);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(root.MainCardRef!.RootNode).BackgroundRgba);
        Assert.Equal(light.Alias.ColorPrimary.Packed, session.Arena.GetVisualStyle(root.MainCardRef.RootNode).BorderColorRgba);

        // Dynamically mount @if branch containing another <WowCard> AFTER startup
        var baselineMounted = session.Arena.MountedComponents.Count;
        using (session.Scheduler.EnterScope())
        {
            root.ShowDynamicCard.Value = true;
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(16.0);

        // Locate the dynamically mounted WowCard via DynamicButtonRef ancestor chain
        Assert.NotNull(root.DynamicButtonRef);
        var dynamicCard = Assert.Single(
            session.Arena.MountedComponents.OfType<WowCard>(),
            c => c.Title == "Dynamic Card");
        Assert.Equal(light.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(dynamicCard.RootNode).BackgroundRgba);
        Assert.Equal(light.Alias.ColorBorderSecondary.Packed, session.Arena.GetVisualStyle(dynamicCard.RootNode).BorderColorRgba);

        // Switch theme from Light -> Dark via ConfigProvider.UpdateTheme
        using (session.Scheduler.EnterScope())
        {
            provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(16.0);

        var dark = provider.Theme.Value;
        Assert.NotEqual(light.Alias.ColorBgContainer.Packed, dark.Alias.ColorBgContainer.Packed);
        Assert.Equal(dark.Alias.ColorBgLayout.Packed, session.Arena.GetVisualStyle(root.RootNode).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(root.MainCardRef.RootNode).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(dynamicCard.RootNode).BackgroundRgba);

        // Unmount dynamic branch -> zero leaked component registrations
        using (session.Scheduler.EnterScope())
        {
            root.ShowDynamicCard.Value = false;
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(16.0);

        Assert.Equal(baselineMounted, session.Arena.MountedComponents.Count);
    }

    [Fact]
    public void SessionWithoutDesignSystem_AutoThemesNestedAndDynamicChildren()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var session = app.CreateSession<ReactCompositionDemo>();
        var root = Assert.IsType<ReactCompositionDemo>(session.RootComponent);

        _ = session.RenderFrame(16.0);

        var expected = ThemeEngine.Resolve();
        Assert.NotNull(root.MainCardRef);
        Assert.Equal(expected.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(root.MainCardRef!.RootNode).BackgroundRgba);

        using (session.Scheduler.EnterScope())
        {
            root.ShowDynamicCard.Value = true;
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(16.0);

        var dynamicCard = Assert.Single(
            session.Arena.MountedComponents.OfType<WowCard>(),
            c => c.Title == "Dynamic Card");
        Assert.Equal(expected.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(dynamicCard.RootNode).BackgroundRgba);
    }

    [Fact]
    public void StandaloneApplyTheme_CascadesToStaticAndDynamicIThemeableChildren()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var light = provider.Theme.Value;

        using var demo = new ReactCompositionDemo();
        demo.ShowDynamicCard.Value = true;
        demo.Mount(arena, root);

        // Calling ApplyTheme ONLY on the root component must cascade to both static MainCardRef and dynamic @if WowCard
        demo.ApplyTheme(arena, in light, provider.StyleCache);

        Assert.NotNull(demo.MainCardRef);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(demo.MainCardRef!.RootNode).BackgroundRgba);

        var dynamicCard = Assert.Single(
            arena.MountedComponents.OfType<WowCard>(),
            c => c.Title == "Dynamic Card");
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(dynamicCard.RootNode).BackgroundRgba);

        // Switch theme and call ApplyTheme only on root again -> children update too
        provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var dark = provider.Theme.Value;
        demo.ApplyTheme(arena, in dark, provider.StyleCache);

        Assert.Equal(dark.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(demo.MainCardRef.RootNode).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(dynamicCard.RootNode).BackgroundRgba);
    }

    [Fact]
    public void AntComponentBase_CascadeChildTheme_ThemesPlainIThemeableWowUiChild()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();

        var childCard = new WowCard { Title = "Inside AntCard", Elevated = true };
        using var antCard = new AntCard
        {
            Title = "Host Card",
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disp) =>
            {
                ctx.MountChild(childCard, parent, ref disp, before);
            }
        };

        // Also test direct MountChild ownership on an AntComponentBase wrapper
        using var wrapper = new AntCardWrapperWithWowCard();
        wrapper.Mount(arena, root);
        wrapper.ApplyTheme(arena, provider);

        var light = provider.Theme.Value;
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(wrapper.ChildCard.RootNode).BackgroundRgba);
        Assert.Equal(light.Alias.ColorPrimary.Packed, arena.GetVisualStyle(wrapper.ChildCard.RootNode).BorderColorRgba);

        // And with AntDesignSystem + slot child inside AntCard
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        using var app = builder.Build();
        using var session = app.CreateSession();
        session.Mount(antCard);
        var hostProvider = app.Services.GetRequiredService<ConfigProvider>();
        _ = session.RenderFrame(16.0);

        Assert.Equal(hostProvider.Theme.Value.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(childCard.RootNode).BackgroundRgba);

        using (session.Scheduler.EnterScope())
        {
            hostProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(16.0);

        Assert.Equal(hostProvider.Theme.Value.Alias.ColorBgContainer.Packed, session.Arena.GetVisualStyle(childCard.RootNode).BackgroundRgba);
    }

    [Fact]
    public void UseArcDesign_AutoAppliesAndSwitchesScopedWowUiChildStyles()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseArcDesign();
        using var app = builder.Build();
        using var session = app.CreateSession<ReactCompositionDemo>();
        var root = Assert.IsType<ReactCompositionDemo>(session.RootComponent);
        var arcProvider = app.Services.GetRequiredService<ArcConfigProvider>();

        _ = session.RenderFrame(16.0);
        var lightBg = session.Arena.GetVisualStyle(root.MainCardRef!.RootNode).BackgroundRgba;
        Assert.Equal(arcProvider.Theme.Value.Alias.ColorBgContainer.Packed, lightBg);

        using (session.Scheduler.EnterScope())
        {
            arcProvider.UpdateTheme(ArcThemeConfig.DarkDefault);
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(16.0);

        var darkBg = session.Arena.GetVisualStyle(root.MainCardRef.RootNode).BackgroundRgba;
        Assert.NotEqual(lightBg, darkBg);
        Assert.Equal(arcProvider.Theme.Value.Alias.ColorBgContainer.Packed, darkBg);
    }

    private sealed class AntCardWrapperWithWowCard : AntComponentBase
    {
        public WowCard ChildCard { get; } = new() { Title = "Owned Child", Elevated = true };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            AttachArena(ctx.Arena);
            var root = ctx.CreateElement(ElementTag.Div, "ant-wrapper");
            MountChild(ChildCard, ctx.Arena, root);
            return root;
        }

        protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
        {
        }
    }
}
