using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Mvvm;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdBasicAndWaveTests
{
    private static ThemeConfig LightConfig(bool motion = true) => new()
    {
        Algorithms = [ThemeAlgorithm.Default],
        Token = new SeedTokenPatch { Motion = motion }
    };

    private static ThemeConfig DarkConfig(bool motion = true) => new()
    {
        Algorithms = [ThemeAlgorithm.Dark],
        Token = new SeedTokenPatch { Motion = motion }
    };

    private static ThemeConfig CompactConfig(bool motion = true) => new()
    {
        Algorithms = [ThemeAlgorithm.Default, ThemeAlgorithm.Compact],
        Token = new SeedTokenPatch { Motion = motion }
    };

    private static NodeId CreateBox(NodeArena arena, NodeId parent, float width, float height, string name = "item")
    {
        var node = arena.CreateNode(ElementTag.Div, name);
        arena.GetLayoutSpec(node) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = width,
            Height = height,
            FlexShrink = 0f
        };
        arena.AppendChild(parent, node);
        return node;
    }

    // -------------------------------------------------------------------------
    // 1. AntD v5 ComponentToken Defaults, Generated *Patch & Theme Registry
    // -------------------------------------------------------------------------

    [Fact]
    public void ComponentTokens_MatchAntdV5Defaults_AcrossLightDarkCompactAndPatches()
    {
        var light = ThemeEngine.Resolve(LightConfig());
        var dark = ThemeEngine.Resolve(DarkConfig());
        var compact = ThemeEngine.Resolve(CompactConfig());

        // ButtonToken
        var btnLight = ThemeEngine.ResolveComponentToken<ButtonToken>(in light);
        var btnDark = ThemeEngine.ResolveComponentToken<ButtonToken>(in dark);
        var btnCompact = ThemeEngine.ResolveComponentToken<ButtonToken>(in compact);
        Assert.Equal(32f, btnLight.ControlHeight);
        Assert.Equal(24f, btnLight.ControlHeightSM);
        Assert.Equal(40f, btnLight.ControlHeightLG);
        Assert.Equal(15f, btnLight.PaddingInline);
        Assert.Equal(7f, btnLight.PaddingInlineSM);
        Assert.Equal(6f, btnLight.BorderRadius);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF"), btnLight.PrimaryColor);
        Assert.Equal(ColorRgba.FromHex("#141414"), btnDark.DefaultBg);
        Assert.Equal(28f, btnCompact.ControlHeight);
        Assert.Equal(20f, btnCompact.ControlHeightSM);
        Assert.Equal(36f, btnCompact.ControlHeightLG);
        Assert.Equal(11f, btnCompact.PaddingInline);

        // TypographyToken
        var typoLight = ThemeEngine.ResolveComponentToken<TypographyToken>(in light);
        var typoDark = ThemeEngine.ResolveComponentToken<TypographyToken>(in dark);
        Assert.Equal(600, typoLight.TitleFontWeight);
        Assert.Equal(1.2f, typoLight.TitleMarginTopEm);
        Assert.Equal(0.5f, typoLight.TitleMarginBottomEm);
        Assert.Equal(light.Alias.ColorSuccess, typoLight.SuccessColor);
        Assert.Equal(light.Alias.ColorWarning, typoLight.WarningColor);
        Assert.Equal(light.Alias.ColorError, typoLight.DangerColor);
        Assert.Equal(dark.Alias.ColorTextHeading, typoDark.TitleColor);
        Assert.NotEqual(typoLight.TextColor, typoDark.TextColor);

        // DividerToken
        var divLight = ThemeEngine.ResolveComponentToken<DividerToken>(in light);
        var divCompact = ThemeEngine.ResolveComponentToken<DividerToken>(in compact);
        Assert.Equal(24f, divLight.HorizontalMarginBlock);
        Assert.Equal(16f, divLight.HorizontalWithTextMarginBlock);
        Assert.Equal(8f, divLight.VerticalMarginInline);
        Assert.Equal(0.05f, divLight.OrientationMarginPercent);
        Assert.Equal(16f, divCompact.HorizontalMarginBlock);
        Assert.Equal(4f, divCompact.VerticalMarginInline);

        // SpaceToken
        var spaceLight = ThemeEngine.ResolveComponentToken<SpaceToken>(in light);
        var spaceCompact = ThemeEngine.ResolveComponentToken<SpaceToken>(in compact);
        Assert.Equal(8f, spaceLight.GapSmall);
        Assert.Equal(16f, spaceLight.GapMiddle);
        Assert.Equal(24f, spaceLight.GapLarge);
        Assert.Equal(4f, spaceCompact.GapSmall);
        Assert.Equal(12f, spaceCompact.GapMiddle);
        Assert.Equal(20f, spaceCompact.GapLarge);

        // Form ComponentTokens (Input, Checkbox, Radio, Switch, Select, Form)
        var inputLight = ThemeEngine.ResolveComponentToken<InputToken>(in light);
        var inputCompact = ThemeEngine.ResolveComponentToken<InputToken>(in compact);
        Assert.Equal(32f, inputLight.ControlHeight);
        Assert.Equal(11f, inputLight.PaddingInline);
        Assert.Equal(4f, inputLight.PaddingBlock);
        Assert.Equal(28f, inputCompact.ControlHeight);
        Assert.Equal(7f, inputCompact.PaddingInline);

        var cbLight = ThemeEngine.ResolveComponentToken<CheckboxToken>(in light);
        var cbCompact = ThemeEngine.ResolveComponentToken<CheckboxToken>(in compact);
        Assert.Equal(16f, cbLight.CheckboxSize);
        Assert.Equal(4f, cbLight.BorderRadius);
        Assert.Equal(14f, cbCompact.CheckboxSize);

        var radioLight = ThemeEngine.ResolveComponentToken<RadioToken>(in light);
        Assert.Equal(16f, radioLight.RadioSize);
        Assert.Equal(6f, radioLight.DotSize);

        var swLight = ThemeEngine.ResolveComponentToken<SwitchToken>(in light);
        Assert.Equal(22f, swLight.TrackHeight);
        Assert.Equal(44f, swLight.TrackMinWidth);
        Assert.Equal(18f, swLight.HandleSize);
        Assert.Equal(16f, swLight.TrackHeightSM);
        Assert.Equal(28f, swLight.TrackMinWidthSM);
        Assert.Equal(12f, swLight.HandleSizeSM);

        var selectLight = ThemeEngine.ResolveComponentToken<SelectToken>(in light);
        var selectDark = ThemeEngine.ResolveComponentToken<SelectToken>(in dark);
        Assert.Equal(32f, selectLight.OptionHeight);
        Assert.Equal(256f, selectLight.DropdownMaxHeight);
        Assert.Equal(1050, selectLight.ZIndexPopup);
        Assert.Equal(ColorRgba.FromHex("#1F1F1F"), selectDark.DropdownBg);

        var formLight = ThemeEngine.ResolveComponentToken<FormToken>(in light);
        var formCompact = ThemeEngine.ResolveComponentToken<FormToken>(in compact);
        Assert.Equal(24f, formLight.ItemMarginBottom);
        Assert.Equal(32f, formLight.LabelHeight);
        Assert.Equal(16f, formCompact.ItemMarginBottom);

        // Generated *Patch overrides preserve Alias and produce distinct deterministic hashes
        var typoPatch = new TypographyTokenPatch { TitleFontWeight = 700, ParagraphMarginBottom = 20f };
        Assert.True(typoPatch.HasAnyOverride);
        var patchedTypo = TypographyToken.FromAlias(light.Alias, in typoPatch);
        Assert.Equal(light.Alias, patchedTypo.Alias);
        Assert.Equal(700, patchedTypo.TitleFontWeight);
        Assert.Equal(20f, patchedTypo.ParagraphMarginBottom);
        Assert.NotEqual(default(TypographyTokenPatch).GetHash(), typoPatch.GetHash());

        var inputPatch = new InputTokenPatch { ControlHeight = 38f, PaddingInline = 14f };
        var patchedInput = InputToken.FromAlias(light.Alias, in inputPatch);
        Assert.Equal(38f, patchedInput.ControlHeight);
        Assert.Equal(14f, patchedInput.PaddingInline);
        Assert.Equal(inputLight.BorderRadius, patchedInput.BorderRadius);

        var swPatch = new SwitchTokenPatch { TrackMinWidth = 52f };
        Assert.Equal(52f, SwitchToken.FromAlias(light.Alias, in swPatch).TrackMinWidth);

        var selPatch = new SelectTokenPatch { DropdownMaxHeight = 320f };
        Assert.Equal(320f, SelectToken.FromAlias(light.Alias, in selPatch).DropdownMaxHeight);

        var formPatch = new FormTokenPatch { ItemMarginBottom = 18f };
        Assert.Equal(18f, FormToken.FromAlias(light.Alias, in formPatch).ItemMarginBottom);

        // ConfigProvider extensions + AntdThemeRegistry
        var config = new ConfigProvider(LightConfig());
        config.UpdateTheme(LightConfig(), new AntdComponentTokenPatches
        {
            Space = new SpaceTokenPatch { GapMiddle = 20f },
            Divider = new DividerTokenPatch { HorizontalMarginBlock = 30f }
        });
        Assert.Equal(20f, config.ResolveSpaceToken().GapMiddle);
        Assert.Equal(30f, config.ResolveDividerToken().HorizontalMarginBlock);
        _ = config.UseSpaceStyle(out var usedSpace);
        Assert.Equal(20f, usedSpace.GapMiddle);

        var coordinator = new ThemeSwitchCoordinator();
        AntdThemeRegistry.RegisterBasicComponents(coordinator, config);
        Assert.Equal(6, coordinator.RegisteredComponentTypeCount);
    }

    // -------------------------------------------------------------------------
    // 2. AntWaveEffect: AnimationController Timing, Zero Relayout & Suppression
    // -------------------------------------------------------------------------

    [Fact]
    public void AntWaveEffect_ExpandsAndFadesOverMotionDurationSlow_WithoutRelayout()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        pipeline.Animations = animations;

        var config = new ConfigProvider(LightConfig(motion: true));
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var clicks = 0;
        using var btn = new AntButton
        {
            Text = "Submit",
            Type = AntButtonType.Primary,
            OnClick = () => clicks++
        };
        btn.Mount(arena, root);
        btn.ApplyTheme(arena, config);

        // Initial layout frame
        _ = pipeline.TickFrame(root, 800, 600, 1f, deltaMs: 0);
        Assert.False(animations.HasActiveAnimations);

        // Click button -> triggers AntWaveEffect
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, btn.RootNode));
        Assert.Equal(1, clicks);
        Assert.Equal(1, btn.Wave.TriggerCount);
        Assert.True(btn.Wave.IsActive(animations));
        Assert.True(animations.HasActiveAnimations);
        Assert.False(btn.Wave.WaveNode.IsNone);

        // Initial visual state at t=0: opacity = 0.45, border color = ColorPrimary, scale = 1.0
        var waveNode = btn.Wave.WaveNode;
        Assert.Equal(AntWaveEffect.DefaultInitialOpacity, arena.GetVisualStyle(waveNode).Opacity, 3);
        Assert.Equal(config.Theme.Value.Alias.ColorPrimary.Packed, arena.GetVisualStyle(waveNode).BorderColorRgba);

        // First frame after wave node creation lays out the newly attached wave child; subsequent frames are 0 relayout!
        _ = pipeline.TickFrame(root, 800, 600, 1f, deltaMs: 16);

        // Mid-wave frame at ~150ms (half of MotionDurationSlowMs = 300ms) -> 0 nodes laid out!
        var midFrame = pipeline.TickFrame(root, 800, 600, 1f, deltaMs: 134);
        Assert.Equal(0, midFrame.NodesLaidOut);
        var midOpacity = arena.GetVisualStyle(waveNode).Opacity;
        var midTransform = StyleResolver.GetCompositorTransform(arena, waveNode);
        Assert.InRange(midOpacity, 0.01f, AntWaveEffect.DefaultInitialOpacity - 0.01f);
        Assert.True(midTransform.ScaleX > 1.0f);
        Assert.True(midTransform.ScaleY > 1.0f);
        Assert.True(arena.GetVisualStyle(waveNode).BorderRadius > 6f);

        // Re-click mid-wave restarts cleanly without creating extra nodes
        var activeBeforeReclick = arena.ActiveCount;
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, btn.RootNode));
        Assert.Equal(2, btn.Wave.TriggerCount);
        Assert.Equal(activeBeforeReclick, arena.ActiveCount);
        Assert.Equal(AntWaveEffect.DefaultInitialOpacity, arena.GetVisualStyle(waveNode).Opacity, 3);

        // Advance past MotionDurationSlowMs (300ms) -> completes and settles to opacity 0
        var endFrame = pipeline.TickFrame(root, 800, 600, 1f, deltaMs: 320);
        Assert.Equal(0, endFrame.NodesLaidOut);
        Assert.False(btn.Wave.IsActive(animations));
        Assert.False(animations.HasActiveAnimations);
        Assert.Equal(0f, arena.GetVisualStyle(waveNode).Opacity, 4);

        // Idle wave stays invisible even after a full ResolveTree pass
        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(0f, arena.GetVisualStyle(waveNode).Opacity, 4);

        // Wave sits at z-index -1 so hit-testing center of button hits button/label, not the wave ring
        var btnBox = arena.GetBoxModel(btn.RootNode).BorderBox;
        var hit = layout.HitTest(arena, root, btnBox.X + btnBox.Width * 0.5f, btnBox.Y + btnBox.Height * 0.5f);
        Assert.NotEqual(waveNode, hit);
    }

    [Fact]
    public void AntWaveEffect_IsSuppressed_WhenMotionFalse_Disabled_Loading_OrTextLink()
    {
        var arena = new NodeArena();
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. SeedToken.Motion == false suppresses wave
        var noMotionConfig = new ConfigProvider(LightConfig(motion: false));
        var noMotionClicks = 0;
        using var noMotionBtn = new AntButton
        {
            Text = "NoMotion",
            Type = AntButtonType.Primary,
            OnClick = () => noMotionClicks++
        };
        noMotionBtn.Mount(arena, root);
        noMotionBtn.ApplyTheme(arena, noMotionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, noMotionBtn.RootNode));
        Assert.Equal(1, noMotionClicks);
        Assert.Equal(0, noMotionBtn.Wave.TriggerCount);
        Assert.False(animations.HasActiveAnimations);

        // 2. Disabled suppresses both click and wave
        var motionConfig = new ConfigProvider(LightConfig(motion: true));
        var disabledClicks = 0;
        using var disabledBtn = new AntButton
        {
            Text = "Disabled",
            Type = AntButtonType.Primary,
            Disabled = true,
            OnClick = () => disabledClicks++
        };
        disabledBtn.Mount(arena, root);
        disabledBtn.ApplyTheme(arena, motionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, disabledBtn.RootNode));
        Assert.Equal(0, disabledClicks);
        Assert.Equal(0, disabledBtn.Wave.TriggerCount);
        Assert.False(animations.HasActiveAnimations);

        // 3. Loading suppresses both click and wave
        var loadingClicks = 0;
        using var loadingBtn = new AntButton
        {
            Text = "Loading",
            Type = AntButtonType.Primary,
            Loading = true,
            OnClick = () => loadingClicks++
        };
        loadingBtn.Mount(arena, root);
        loadingBtn.ApplyTheme(arena, motionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, loadingBtn.RootNode));
        Assert.Equal(0, loadingClicks);
        Assert.Equal(0, loadingBtn.Wave.TriggerCount);
        Assert.False(animations.HasActiveAnimations);

        // 4. Text & Link buttons fire OnClick but suppress wave (AntD v5 rule)
        var textClicks = 0;
        using var textBtn = new AntButton { Text = "Text", Type = AntButtonType.Text, OnClick = () => textClicks++ };
        textBtn.Mount(arena, root);
        textBtn.ApplyTheme(arena, motionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, textBtn.RootNode));
        Assert.Equal(1, textClicks);
        Assert.Equal(0, textBtn.Wave.TriggerCount);

        var linkClicks = 0;
        using var linkBtn = new AntButton { Text = "Link", Type = AntButtonType.Link, OnClick = () => linkClicks++ };
        linkBtn.Mount(arena, root);
        linkBtn.ApplyTheme(arena, motionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, linkBtn.RootNode));
        Assert.Equal(1, linkClicks);
        Assert.Equal(0, linkBtn.Wave.TriggerCount);

        // 5. Danger button uses ColorError for wave ring
        using var dangerBtn = new AntButton { Text = "Delete", Type = AntButtonType.Primary, Danger = true };
        dangerBtn.Mount(arena, root);
        dangerBtn.ApplyTheme(arena, motionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, dangerBtn.RootNode));
        Assert.Equal(1, dangerBtn.Wave.TriggerCount);
        Assert.Equal(motionConfig.Theme.Value.Alias.ColorError.Packed, arena.GetVisualStyle(dangerBtn.Wave.WaveNode).BorderColorRgba);
    }

    // -------------------------------------------------------------------------
    // 3. AntButton Variants, Interactions, Command & Three-Theme Switching
    // -------------------------------------------------------------------------

    [Fact]
    public void AntButton_SupportsAllTypesSizesShapesStates_CommandAndThreeThemes()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var config = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Primary Large Round
        using var primaryLgRound = new AntButton
        {
            Text = "Primary",
            Type = AntButtonType.Primary,
            Size = AntButtonSize.Large,
            Shape = AntButtonShape.Round
        };
        primaryLgRound.Mount(arena, root);
        primaryLgRound.ApplyTheme(arena, config);
        var pStyle = arena.GetVisualStyle(primaryLgRound.RootNode);
        var pLayout = arena.GetLayoutSpec(primaryLgRound.RootNode);
        Assert.Equal(config.Theme.Value.Alias.ColorPrimary.Packed, pStyle.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, pStyle.TextColorRgba);
        Assert.Equal(40f, pLayout.Height);
        Assert.Equal(20f, pStyle.BorderRadius);

        // Circle Small
        using var circleSm = new AntButton
        {
            Text = "+",
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Shape = AntButtonShape.Circle
        };
        circleSm.Mount(arena, root);
        circleSm.ApplyTheme(arena, config);
        Assert.Equal(24f, arena.GetLayoutSpec(circleSm.RootNode).Width);
        Assert.Equal(24f, arena.GetLayoutSpec(circleSm.RootNode).Height);
        Assert.Equal(12f, arena.GetVisualStyle(circleSm.RootNode).BorderRadius);

        // Dashed + Danger + Ghost
        using var dashed = new AntButton { Text = "Dashed", Type = AntButtonType.Dashed };
        dashed.Mount(arena, root);
        dashed.ApplyTheme(arena, config);
        Assert.Equal("dashed", StyleResolver.GetDataAttribute(arena, dashed.RootNode, "data-border-style"));

        using var dangerPrimary = new AntButton { Text = "Del", Type = AntButtonType.Primary, Danger = true };
        dangerPrimary.Mount(arena, root);
        dangerPrimary.ApplyTheme(arena, config);
        Assert.Equal(config.Theme.Value.Alias.ColorError.Packed, arena.GetVisualStyle(dangerPrimary.RootNode).BackgroundRgba);

        using var ghostPrimary = new AntButton { Text = "Ghost", Type = AntButtonType.Primary, Ghost = true };
        ghostPrimary.Mount(arena, root);
        ghostPrimary.ApplyTheme(arena, config);
        Assert.Equal(0u, arena.GetVisualStyle(ghostPrimary.RootNode).BackgroundRgba);
        Assert.Equal(config.Theme.Value.Alias.ColorPrimary.Packed, arena.GetVisualStyle(ghostPrimary.RootNode).TextColorRgba);
        Assert.Equal(config.Theme.Value.Alias.ColorPrimary.Packed, arena.GetVisualStyle(ghostPrimary.RootNode).BorderColorRgba);

        // Block spans 100% of container width
        using var blockBtn = new AntButton { Text = "Full Width", Block = true };
        blockBtn.Mount(arena, root);
        blockBtn.ApplyTheme(arena, config);
        layout.ComputeLayout(arena, root, 480f, 600f);
        Assert.Equal(480f, arena.GetBoxModel(blockBtn.RootNode).BorderBox.Width, 2);

        // Loading dims opacity
        using var loadingBtn = new AntButton { Text = "Saving", Loading = true };
        loadingBtn.Mount(arena, root);
        loadingBtn.ApplyTheme(arena, config);
        Assert.Equal(0.65f, arena.GetVisualStyle(loadingBtn.RootNode).Opacity, 2);

        // Hover & Disabled state transitions
        arena.SetStateFlag(primaryLgRound.RootNode, ElementStateFlags.Hover, true);
        StyleResolver.ResolveNode(arena, primaryLgRound.RootNode);
        Assert.Equal(config.Theme.Value.Alias.ColorPrimaryHover.Packed, arena.GetVisualStyle(primaryLgRound.RootNode).BackgroundRgba);
        arena.SetStateFlag(primaryLgRound.RootNode, ElementStateFlags.Hover, false);

        primaryLgRound.Disabled = true;
        Assert.Equal(config.Theme.Value.Alias.ColorBgContainerDisabled.Packed, arena.GetVisualStyle(primaryLgRound.RootNode).BackgroundRgba);
        Assert.Equal(config.Theme.Value.Alias.ColorTextDisabled.Packed, arena.GetVisualStyle(primaryLgRound.RootNode).TextColorRgba);
        primaryLgRound.Disabled = false;

        // Keyboard Enter activation + MVVM RelayCommand CanExecute synchronization
        var canExec = false;
        var cmdRuns = 0;
        var cmd = new RelayCommand(() => cmdRuns++, () => canExec);
        using var cmdBtn = new AntButton { Text = "Run", Command = cmd };
        cmdBtn.Mount(arena, root);
        cmdBtn.ApplyTheme(arena, config);
        Assert.True((arena.GetState(cmdBtn.RootNode) & ElementStateFlags.Disabled) != 0);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, cmdBtn.RootNode));
        Assert.Equal(0, cmdRuns);

        canExec = true;
        cmd.NotifyCanExecuteChanged();
        ReactiveScheduler.Current.FlushFrame();
        Assert.True((arena.GetState(cmdBtn.RootNode) & ElementStateFlags.Disabled) == 0);
        var enterEvt = new RoutedEvent(EventKind.KeyDown, cmdBtn.RootNode) { KeyCode = (ushort)VirtualKey.Enter };
        _ = arena.DispatchEvent(enterEvt);
        Assert.Equal(1, cmdRuns);

        // Live Dark & Compact switching via reactive Config binding + zero leak on Unmount
        var reactiveConfig = new ConfigProvider(LightConfig());
        using var reactiveBtn = new AntButton { Text = "Themed", Config = reactiveConfig };
        reactiveBtn.Mount(arena, root);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(reactiveBtn.RootNode).BackgroundRgba);
        Assert.Equal(32f, arena.GetLayoutSpec(reactiveBtn.RootNode).Height);

        reactiveConfig.UpdateTheme(DarkConfig());
        ReactiveScheduler.Current.FlushFrame();
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(reactiveBtn.RootNode).BackgroundRgba);

        reactiveConfig.UpdateTheme(CompactConfig());
        ReactiveScheduler.Current.FlushFrame();
        Assert.Equal(28f, arena.GetLayoutSpec(reactiveBtn.RootNode).Height);

        reactiveBtn.Unmount(arena);
        Assert.Equal(0, ((Signal<ResolvedTheme>)reactiveConfig.Theme).SubscriberCount);
    }

    // -------------------------------------------------------------------------
    // 4. AntTypography (AntTitle, AntText, AntParagraph)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntTypography_TitleLevels_TextModifiers_AndParagraphEllipsis_MatchAntdV5()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var light = new ConfigProvider(LightConfig());
        var dark = new ConfigProvider(DarkConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Title levels 1..5 match AntD v5 FontSizeHeading1..5 and LineHeightHeading1..5
        var expectedSizes = new[]
        {
            light.Theme.Value.Alias.FontSizeHeading1,
            light.Theme.Value.Alias.FontSizeHeading2,
            light.Theme.Value.Alias.FontSizeHeading3,
            light.Theme.Value.Alias.FontSizeHeading4,
            light.Theme.Value.Alias.FontSizeHeading5
        };
        var expectedLineHeights = new[]
        {
            light.Theme.Value.Alias.LineHeightHeading1,
            light.Theme.Value.Alias.LineHeightHeading2,
            light.Theme.Value.Alias.LineHeightHeading3,
            light.Theme.Value.Alias.LineHeightHeading4,
            light.Theme.Value.Alias.LineHeightHeading5
        };

        for (var level = 1; level <= 5; level++)
        {
            using var title = new AntTitle { Level = level, Text = $"Heading {level}", Pipeline = pipeline };
            title.Mount(arena, root);
            title.ApplyTheme(arena, light);

            var computed = StyleResolver.GetComputedStyle(arena, title.RootNode);
            Assert.Equal(expectedSizes[level - 1], computed.FontSize);
            Assert.Equal(expectedLineHeights[level - 1], computed.LineHeight, 4);
            Assert.Equal(600, computed.FontWeight);
            Assert.Equal(light.Theme.Value.Alias.ColorTextHeading.Packed, computed.TextColorRgba);

            title.ApplyTheme(arena, dark);
            Assert.Equal(dark.Theme.Value.Alias.ColorTextHeading.Packed, arena.GetVisualStyle(title.RootNode).TextColorRgba);
            title.Unmount(arena);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new AntTitle { Level = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new AntTitle { Level = 6 });

        // AntTitle Ellipsis toggle restores OverflowMode.Visible and preserves patched TypographyToken on prop mutation
        using var patchedTitle = new AntTitle { Level = 2, Text = "Patched", Ellipsis = true, Pipeline = pipeline };
        patchedTitle.Mount(arena, root);
        var titlePatch = new TypographyTokenPatch { TitleFontWeight = 700 };
        var customTypoToken = TypographyToken.FromAlias(light.Theme.Value.Alias, in titlePatch);
        var lightThemeVal = light.Theme.Value;
        patchedTitle.ApplyTheme(arena, in lightThemeVal, in customTypoToken, light.StyleCache, titlePatch.GetHash());
        Assert.Equal(OverflowMode.Hidden, LayoutStyleTable.GetStyle(arena, patchedTitle.RootNode).OverflowX);
        Assert.Equal(700, pipeline.GetNodeTextStyle(patchedTitle.RootNode)!.FontWeight);

        patchedTitle.Italic = true;
        patchedTitle.Ellipsis = false;
        Assert.Equal(OverflowMode.Visible, LayoutStyleTable.GetStyle(arena, patchedTitle.RootNode).OverflowX);
        Assert.Equal(TextFontStyle.Italic, pipeline.GetNodeTextStyle(patchedTitle.RootNode)!.FontStyle);
        Assert.Equal(700, pipeline.GetNodeTextStyle(patchedTitle.RootNode)!.FontWeight);
        patchedTitle.Unmount(arena);

        // AntText semantic tones + Strong / Italic / Underline / Delete / Code / Disabled
        using var secondary = AntTypography.Text("Sec", AntTypographyType.Secondary);
        using var success = AntTypography.Text("Ok", AntTypographyType.Success);
        using var warning = AntTypography.Text("Warn", AntTypographyType.Warning);
        using var danger = AntTypography.Text("Err", AntTypographyType.Danger);
        using var styled = new AntText
        {
            Text = "Decorated",
            Strong = true,
            Italic = true,
            Underline = true,
            Delete = true,
            Code = true,
            Pipeline = pipeline
        };
        using var disabled = AntTypography.Text("Off", AntTypographyType.Danger, disabled: true);

        secondary.Mount(arena, root);
        success.Mount(arena, root);
        warning.Mount(arena, root);
        danger.Mount(arena, root);
        styled.Mount(arena, root);
        disabled.Mount(arena, root);

        secondary.ApplyTheme(arena, light);
        success.ApplyTheme(arena, light);
        warning.ApplyTheme(arena, light);
        danger.ApplyTheme(arena, light);
        styled.ApplyTheme(arena, light);
        disabled.ApplyTheme(arena, light);

        Assert.Equal(light.Theme.Value.Alias.ColorTextDescription.Packed, arena.GetVisualStyle(secondary.RootNode).TextColorRgba);
        Assert.Equal(light.Theme.Value.Alias.ColorSuccess.Packed, arena.GetVisualStyle(success.RootNode).TextColorRgba);
        Assert.Equal(light.Theme.Value.Alias.ColorWarning.Packed, arena.GetVisualStyle(warning.RootNode).TextColorRgba);
        Assert.Equal(light.Theme.Value.Alias.ColorError.Packed, arena.GetVisualStyle(danger.RootNode).TextColorRgba);
        Assert.Equal(light.Theme.Value.Alias.ColorTextDisabled.Packed, arena.GetVisualStyle(disabled.RootNode).TextColorRgba);

        var styledComputed = StyleResolver.GetComputedStyle(arena, styled.RootNode);
        Assert.Equal(600, styledComputed.FontWeight);
        Assert.Equal(light.Theme.Value.Alias.ColorFillTertiary.Packed, styledComputed.BackgroundRgba);
        Assert.Equal(light.Theme.Value.Alias.ColorBorderSecondary.Packed, styledComputed.BorderColorRgba);
        Assert.Equal(12f, styledComputed.FontSize);

        var richStyle = pipeline.GetNodeTextStyle(styled.RootNode);
        Assert.NotNull(richStyle);
        Assert.Equal(TextFontStyle.Italic, richStyle!.FontStyle);
        Assert.Equal(TextDecorations.Underline | TextDecorations.LineThrough, richStyle.Decorations);

        // AntParagraph Ellipsis + MaxLines
        using var para = new AntParagraph
        {
            Text = "Long paragraph content that overflows two lines and should clamp with ellipsis.",
            Ellipsis = true,
            MaxLines = 2u,
            Pipeline = pipeline
        };
        para.Mount(arena, root);
        para.ApplyTheme(arena, light);

        var paraStyle = pipeline.GetNodeTextStyle(para.RootNode);
        Assert.NotNull(paraStyle);
        Assert.Equal(2u, paraStyle!.MaxLines);
        Assert.Equal("...", paraStyle.Ellipsis);
        Assert.Equal(OverflowMode.Hidden, LayoutStyleTable.GetStyle(arena, para.RootNode).OverflowX);
        Assert.Equal(14f, arena.GetLayoutSpec(para.RootNode).Margin.Bottom);
    }

    // -------------------------------------------------------------------------
    // 5. AntSpace
    // -------------------------------------------------------------------------

    [Fact]
    public void AntSpace_AppliesDirectionPresetsCustomGapWrapAndAlign_AcrossThemes()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var light = new ConfigProvider(LightConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Horizontal Small=8 / Middle=16 / Large=24 / Custom=20
        using var space = new AntSpace
        {
            Direction = AntSpaceDirection.Horizontal,
            Size = AntSpaceSize.Middle,
            Align = AntSpaceAlign.Center
        };
        space.Mount(arena, root);
        space.ApplyTheme(arena, light);

        var a = CreateBox(arena, space.RootNode, 100f, 30f, "A");
        var b = CreateBox(arena, space.RootNode, 100f, 50f, "B");
        layout.ComputeLayout(arena, root, 600f, 400f);

        var boxA = arena.GetBoxModel(a).BorderBox;
        var boxB = arena.GetBoxModel(b).BorderBox;
        Assert.Equal(16f, boxB.X - boxA.Right, 2); // Middle = 16
        Assert.Equal(10f, boxA.Y - boxB.Y, 2);     // Align.Center vertically centers 30px box against 50px box

        // Switch to Small (8px), Large (24px), Custom (20px)
        space.Size = AntSpaceSize.Small;
        layout.ComputeLayout(arena, root, 600f, 400f);
        Assert.Equal(8f, arena.GetBoxModel(b).BorderBox.X - arena.GetBoxModel(a).BorderBox.Right, 2);

        space.Size = AntSpaceSize.Large;
        layout.ComputeLayout(arena, root, 600f, 400f);
        Assert.Equal(24f, arena.GetBoxModel(b).BorderBox.X - arena.GetBoxModel(a).BorderBox.Right, 2);

        // Compact theme scales Large -> 20px
        space.ApplyTheme(arena, compact);
        layout.ComputeLayout(arena, root, 600f, 400f);
        Assert.Equal(20f, arena.GetBoxModel(b).BorderBox.X - arena.GetBoxModel(a).BorderBox.Right, 2);

        // Custom px ignores compact preset scaling
        space.Size = 30f;
        layout.ComputeLayout(arena, root, 600f, 400f);
        Assert.Equal(30f, arena.GetBoxModel(b).BorderBox.X - arena.GetBoxModel(a).BorderBox.Right, 2);

        // Vertical direction stacks along Y
        space.Direction = AntSpaceDirection.Vertical;
        space.Size = AntSpaceSize.Small;
        space.ApplyTheme(arena, light);
        layout.ComputeLayout(arena, root, 600f, 400f);
        Assert.Equal(8f, arena.GetBoxModel(b).BorderBox.Y - arena.GetBoxModel(a).BorderBox.Bottom, 2);

        // Wrap onto second line when exceeding container width
        using var wrapSpace = new AntSpace
        {
            Direction = AntSpaceDirection.Horizontal,
            Size = AntSpaceSize.Middle,
            Wrap = true
        };
        wrapSpace.Mount(arena, root);
        wrapSpace.ApplyTheme(arena, light);
        var w1 = CreateBox(arena, wrapSpace.RootNode, 200f, 30f, "W1");
        var w2 = CreateBox(arena, wrapSpace.RootNode, 200f, 30f, "W2");
        var w3 = CreateBox(arena, wrapSpace.RootNode, 200f, 30f, "W3");
        layout.ComputeLayout(arena, root, 450f, 400f);
        Assert.Equal(arena.GetBoxModel(w1).BorderBox.Y, arena.GetBoxModel(w2).BorderBox.Y, 2);
        Assert.True(arena.GetBoxModel(w3).BorderBox.Y >= arena.GetBoxModel(w1).BorderBox.Bottom + 15.5f);
    }

    // -------------------------------------------------------------------------
    // 6. AntDivider
    // -------------------------------------------------------------------------

    [Fact]
    public void AntDivider_RendersHorizontalVerticalDashedAndOrientedText()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var light = new ConfigProvider(LightConfig());
        var dark = new ConfigProvider(DarkConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Plain horizontal divider
        using var hDiv = new AntDivider { Dashed = true };
        hDiv.Mount(arena, root);
        hDiv.ApplyTheme(arena, light);
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.Equal(400f, arena.GetBoxModel(hDiv.RootNode).BorderBox.Width, 2);
        Assert.Equal(1f, arena.GetBoxModel(hDiv.RootNode).BorderBox.Height, 2);
        Assert.Equal(24f, arena.GetLayoutSpec(hDiv.RootNode).Margin.Top);
        Assert.Equal(light.Theme.Value.Alias.ColorSplit.Packed, arena.GetVisualStyle(hDiv.RootNode).BackgroundRgba);
        Assert.Equal("dashed", StyleResolver.GetDataAttribute(arena, hDiv.RootNode, "data-border-style"));

        // Dark & Compact adaptation
        hDiv.ApplyTheme(arena, dark);
        Assert.Equal(dark.Theme.Value.Alias.ColorSplit.Packed, arena.GetVisualStyle(hDiv.RootNode).BackgroundRgba);
        hDiv.ApplyTheme(arena, compact);
        Assert.Equal(16f, arena.GetLayoutSpec(hDiv.RootNode).Margin.Top);

        // Horizontal with text: Center / Left / Right orientation geometry
        using var textDiv = new AntDivider { Text = "Section", Orientation = AntDividerOrientation.Center };
        textDiv.Mount(arena, root);
        textDiv.ApplyTheme(arena, light);
        layout.ComputeLayout(arena, root, 400f, 300f);

        var beforeCenterW = arena.GetBoxModel(textDiv.BeforeLineNode).BorderBox.Width;
        var afterCenterW = arena.GetBoxModel(textDiv.AfterLineNode).BorderBox.Width;
        Assert.InRange(MathF.Abs(beforeCenterW - afterCenterW), 0f, 0.5f);

        textDiv.Orientation = AntDividerOrientation.Left;
        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(20f, arena.GetBoxModel(textDiv.BeforeLineNode).BorderBox.Width, 2); // 5% of 400px
        Assert.True(arena.GetBoxModel(textDiv.AfterLineNode).BorderBox.Width > 100f);

        textDiv.Orientation = AntDividerOrientation.Right;
        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(20f, arena.GetBoxModel(textDiv.AfterLineNode).BorderBox.Width, 2); // 5% of 400px
        Assert.True(arena.GetBoxModel(textDiv.BeforeLineNode).BorderBox.Width > 100f);

        // Vertical divider
        using var vDiv = new AntDivider { Type = AntDividerType.Vertical };
        vDiv.Mount(arena, root);
        vDiv.ApplyTheme(arena, light);
        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(1f, arena.GetBoxModel(vDiv.RootNode).BorderBox.Width, 2);
        Assert.Equal(13f, arena.GetBoxModel(vDiv.RootNode).BorderBox.Height, 2);
        Assert.Equal(8f, arena.GetLayoutSpec(vDiv.RootNode).Margin.Left);
    }

    // -------------------------------------------------------------------------
    // 7. AntFlex
    // -------------------------------------------------------------------------

    [Fact]
    public void AntFlex_AppliesVerticalWrapJustifyAlignAndGap()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var light = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var flex = new AntFlex
        {
            Vertical = false,
            Justify = JustifyContent.SpaceBetween,
            Align = AlignItems.End,
            Gap = AntSpaceSize.Middle
        };
        flex.Mount(arena, root);
        flex.ApplyTheme(arena, light);

        var item1 = CreateBox(arena, flex.RootNode, 100f, 20f, "F1");
        var item2 = CreateBox(arena, flex.RootNode, 100f, 60f, "F2");
        layout.ComputeLayout(arena, root, 500f, 300f);

        var b1 = arena.GetBoxModel(item1).BorderBox;
        var b2 = arena.GetBoxModel(item2).BorderBox;
        Assert.Equal(0f, b1.X, 2);
        Assert.Equal(400f, b2.X, 2);       // SpaceBetween across 500px
        Assert.Equal(b2.Bottom, b1.Bottom, 2); // Align.End aligns bottom edges

        // Switch to Vertical with custom pixel gap and verify FlexGrow set & reset clears inline style
        flex.Vertical = true;
        flex.Justify = JustifyContent.Start;
        flex.Align = AlignItems.Start;
        flex.Gap = 12f;
        flex.FlexGrow = 2f;
        Assert.Equal(2f, arena.GetLayoutSpec(flex.RootNode).FlexGrow);
        flex.FlexGrow = 0f;
        Assert.Equal(0f, arena.GetLayoutSpec(flex.RootNode).FlexGrow);
        Assert.Null(StyleResolver.GetInlineStyle(arena, flex.RootNode));
        layout.ComputeLayout(arena, root, 500f, 300f);
        Assert.Equal(12f, arena.GetBoxModel(item2).BorderBox.Y - arena.GetBoxModel(item1).BorderBox.Bottom, 2);
    }

    // -------------------------------------------------------------------------
    // 8. AntRow & AntCol (24-Column Grid)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntGrid_24Columns_ComputesExactPercentageSpanOffsetOrderGutterAndWrap()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var light = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. Exact 24-column Span + Offset on 960px container (1 col = 40px)
        using var row1 = new AntRow();
        var c1 = new AntCol { Span = 6 };
        var c2 = new AntCol { Span = 8, Offset = 4 };
        var c3 = new AntCol { Span = 6 };
        row1.Children = [c1, c2, c3];
        row1.Mount(arena, root);
        row1.ApplyTheme(arena, light);

        _ = CreateBox(arena, c1.ContentNode, 50f, 40f, "C1Box");
        _ = CreateBox(arena, c2.ContentNode, 50f, 40f, "C2Box");
        _ = CreateBox(arena, c3.ContentNode, 50f, 40f, "C3Box");

        layout.ComputeLayout(arena, root, 960f, 600f);

        var c1Box = arena.GetBoxModel(c1.ContentNode).BorderBox;
        var c2Box = arena.GetBoxModel(c2.ContentNode).BorderBox;
        var c3Box = arena.GetBoxModel(c3.ContentNode).BorderBox;

        Assert.Equal(0f, c1Box.X, 1);
        Assert.Equal(240f, c1Box.Width, 1); // 6/24 * 960
        Assert.Equal(400f, c2Box.X, 1);     // (6 + 4)/24 * 960
        Assert.Equal(320f, c2Box.Width, 1); // 8/24 * 960
        Assert.Equal(720f, c3Box.X, 1);     // (6 + 4 + 8)/24 * 960
        Assert.Equal(240f, c3Box.Width, 1); // 6/24 * 960

        // 2. Order swaps visual column positions
        using var orderRow = new AntRow();
        var firstOrderedSecond = new AntCol { Span = 12, Order = 2 };
        var secondOrderedFirst = new AntCol { Span = 12, Order = 1 };
        orderRow.Children = [firstOrderedSecond, secondOrderedFirst];
        orderRow.Mount(arena, root);
        orderRow.ApplyTheme(arena, light);
        layout.ComputeLayout(arena, root, 960f, 600f);

        Assert.Equal(0f, arena.GetBoxModel(secondOrderedFirst.ContentNode).BorderBox.X, 1);
        Assert.Equal(480f, arena.GetBoxModel(firstOrderedSecond.ContentNode).BorderBox.X, 1);

        // 3. Horizontal + Vertical Gutter + Wrap (> 24 total span)
        using var gutterRow = new AntRow { Gutter = (16f, 20f), Wrap = true };
        gutterRow.Mount(arena, root);
        var g1 = gutterRow.MountCol(new AntCol { Span = 12 }, arena);
        var g2 = gutterRow.MountCol(new AntCol { Span = 12 }, arena);
        var g3 = new AntCol { Span = 12 };
        g3.Mount(arena, gutterRow.RootNode); // Verifies AntRowGutterRegistry auto-inheritance!
        gutterRow.ApplyTheme(arena, light);

        _ = CreateBox(arena, g1.ContentNode, 100f, 50f, "G1");
        _ = CreateBox(arena, g2.ContentNode, 100f, 50f, "G2");
        _ = CreateBox(arena, g3.ContentNode, 100f, 50f, "G3");

        layout.ComputeLayout(arena, root, 960f, 600f);

        var g1Content = arena.GetBoxModel(g1.ContentNode).ContentBox;
        var g2Content = arena.GetBoxModel(g2.ContentNode).ContentBox;
        var g3Content = arena.GetBoxModel(g3.ContentNode).ContentBox;

        Assert.Equal(0f, g1Content.X, 1);
        Assert.Equal(16f, g2Content.X - g1Content.Right, 1);  // Exact 16px horizontal gutter
        Assert.Equal(960f, g2Content.Right, 1);                // Aligns flush to 960px outer edge
        Assert.Equal(20f, g3Content.Y - g1Content.Bottom, 1);  // Exact 20px vertical gutter on wrapped row
        Assert.Equal(8f, arena.GetBoxModel(g3.ContentNode).Padding.Left, 1); // Auto-inherited half gutter!

        // 4. Push / Pull exact 24-column shifts anchored to AntRow width (960px -> 1 col = 40px)
        using var pushPullRow = new AntRow();
        var pushedCol = new AntCol { Span = 18, Push = 6 };
        var pulledCol = new AntCol { Span = 6, Pull = 18 };
        pushPullRow.Children = [pushedCol, pulledCol];
        pushPullRow.Mount(arena, root);
        pushPullRow.ApplyTheme(arena, light);
        _ = CreateBox(arena, pushedCol.ContentNode, 50f, 40f, "Pushed");
        _ = CreateBox(arena, pulledCol.ContentNode, 50f, 40f, "Pulled");
        layout.ComputeLayout(arena, root, 960f, 600f);

        Assert.Equal(240f, arena.GetBoxModel(pushedCol.ContentNode).BorderBox.X, 1);     // 6/24 * 960
        Assert.Equal(720f, arena.GetBoxModel(pushedCol.ContentNode).BorderBox.Width, 1); // 18/24 * 960
        Assert.Equal(0f, arena.GetBoxModel(pulledCol.ContentNode).BorderBox.X, 1);       // 720 - 18/24 * 960 = 0
        Assert.Equal(240f, arena.GetBoxModel(pulledCol.ContentNode).BorderBox.Width, 1); // 6/24 * 960

        g3.Unmount(arena);
        g3.Dispose();
    }
}
