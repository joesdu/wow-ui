using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Demo.ArcGallery;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for <see cref="WowUI.ArcDesign"/> covering:
/// OKLCH color math, 8 Arc accent presets, AntD-calibrated crisp border radii, Default vs Compact density,
/// spring physics, 222 GPU Lucide icons, <see cref="ArcThemeProvider"/> / <see cref="ArcFullThemeRegistry"/>,
/// full 160-component mount/theme/layout/unmount zero-leak smoke, and interactive &amp; GPU vector behaviors.
/// </summary>
public sealed class ArcDesignTests
{
    [Fact]
    public void ArcOklchAndPalette_ResolveAll8PresetsCustomSeedAndChartSeries()
    {
        // Round-trip OKLCH conversion within 1 sRGB step
        var violet = ColorRgba.FromHex("#7747FF");
        var (l, c, h) = ArcOklch.FromColor(violet);
        var roundTrip = ArcOklch.ToColor(l, c, h);
        Assert.InRange(Math.Abs(violet.R - roundTrip.R), 0, 2);
        Assert.InRange(Math.Abs(violet.G - roundTrip.G), 0, 2);
        Assert.InRange(Math.Abs(violet.B - roundTrip.B), 0, 2);

        // Perceptual OKLab mix & WCAG contrast
        var white = new ColorRgba(255, 255, 255);
        var black = new ColorRgba(0, 0, 0);
        Assert.True(ArcOklch.Contrast(white, black) >= 20.0);
        var mid = ArcOklch.MixOklab(black, white, 0.5);
        Assert.InRange(mid.R, 80, 140);

        // Neutral ramp has 12 monotonic steps from #FFFFFF to #0B0B0B
        var ramp = ArcPalette.NeutralRamp;
        Assert.Equal(12, ramp.Length);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF"), ramp[0]);
        Assert.Equal(ColorRgba.FromHex("#0B0B0B"), ramp[11]);

        // All 8 curated presets resolve distinct light & dark accents + 4 series colors
        foreach (var preset in Enum.GetValues<ArcAccentPreset>())
        {
            var light = ArcPalette.Resolve(preset, isDark: false);
            var dark = ArcPalette.Resolve(preset, isDark: true);
            Assert.NotEqual(light.Accent, dark.Accent);
            Assert.False(string.IsNullOrWhiteSpace(light.PresetName));
            Assert.Equal(255, light.Series1.A);
            Assert.Equal(255, dark.Series4.A);
        }

        // Arbitrary custom seed derives in OKLCH
        var custom = ArcPalette.Resolve(ColorRgba.FromHex("#13C2C2"), isDark: false);
        Assert.Equal("custom", custom.PresetName);
        Assert.Equal(ColorRgba.FromHex("#13C2C2"), custom.Accent);
        var customDark = ArcPalette.Resolve(ColorRgba.FromHex("#13C2C2"), isDark: true);
        Assert.Equal("custom", customDark.PresetName);
        Assert.NotEqual(custom.Accent, customDark.Accent);
    }

    [Fact]
    public void ArcCornerStyle_DefaultsToAntDCrispRadiiAndSupportsCompactSquareAndOriginal()
    {
        // Default theme uses AntD-calibrated crisp corners (6/8/10px), NOT TKCode.Arc's giant 18/26/34px
        var lightToken = ArcThemeConfig.LightDefault.ResolveArcToken();
        Assert.Equal(2f, lightToken.RadiusXS);
        Assert.Equal(4f, lightToken.RadiusSM);
        Assert.Equal(6f, lightToken.RadiusControl);
        Assert.Equal(8f, lightToken.RadiusPanel);
        Assert.Equal(10f, lightToken.RadiusSurface);
        Assert.Equal(4f, lightToken.RadiusOuter);
        Assert.Equal(9999f, lightToken.RadiusPill);

        // Compact mode tightens crisp corners to 2/4/4/6/8px
        var compactToken = ArcThemeConfig.LightCompact.ResolveArcToken();
        Assert.True(compactToken.IsCompact);
        Assert.Equal(2f, compactToken.RadiusXS);
        Assert.Equal(4f, compactToken.RadiusSM);
        Assert.Equal(4f, compactToken.RadiusControl);
        Assert.Equal(6f, compactToken.RadiusPanel);
        Assert.Equal(8f, compactToken.RadiusSurface);
        Assert.Equal(9999f, compactToken.RadiusPill);

        // Square preset zeroes all corners including pills
        var squareToken = (new ArcThemeConfig { CornerStyle = ArcCornerStyle.Square }).ResolveArcToken();
        Assert.Equal(0f, squareToken.RadiusXS);
        Assert.Equal(0f, squareToken.RadiusControl);
        Assert.Equal(0f, squareToken.RadiusPanel);
        Assert.Equal(0f, squareToken.RadiusSurface);
        Assert.Equal(0f, squareToken.RadiusPill);

        // Optional ArcOriginal compatibility preset preserves 18/26/34px if explicitly requested
        var originalToken = (new ArcThemeConfig { CornerStyle = ArcCornerStyle.ArcOriginal }).ResolveArcToken();
        Assert.Equal(18f, originalToken.RadiusControl);
        Assert.Equal(26f, originalToken.RadiusPanel);
        Assert.Equal(34f, originalToken.RadiusSurface);

        // Custom scaling preset scales AntD base cleanly
        var halfToken = (new ArcThemeConfig { CornerStyle = ArcCornerStyle.Scale(0.5f) }).ResolveArcToken();
        Assert.Equal(3f, halfToken.RadiusControl);
        Assert.Equal(5f, halfToken.RadiusPanel);
    }

    [Fact]
    public void ArcCompactMode_TightensControlHeightsSpacingTypographyAndTableMetrics()
    {
        var def = ArcThemeConfig.LightDefault.ResolveArcToken();
        var cmp = ArcThemeConfig.LightCompact.ResolveArcToken();

        Assert.False(def.IsCompact);
        Assert.True(cmp.IsCompact);

        // Default desktop heights vs Compact AntD-aligned desktop heights
        Assert.Equal(28f, def.ControlSizeSM);
        Assert.Equal(36f, def.ControlSizeMD);
        Assert.Equal(42f, def.ControlSizeLG);

        Assert.Equal(22f, cmp.ControlSizeSM);
        Assert.Equal(28f, cmp.ControlSizeMD);
        Assert.Equal(34f, cmp.ControlSizeLG);

        // Tighter spacing, typography, cards, forms, and tables
        Assert.True(cmp.Space2 < def.Space2);
        Assert.True(cmp.Space4 < def.Space4);
        Assert.True(cmp.TypeBase < def.TypeBase);
        Assert.Equal(42f, def.TableRowHeight);
        Assert.Equal(32f, cmp.TableRowHeight);
        Assert.Equal(16f, def.CardPadding);
        Assert.Equal(12f, cmp.CardPadding);
        Assert.Equal(14f, def.FormItemGap);
        Assert.Equal(8f, cmp.FormItemGap);

        // Dark + Compact preserves dark neutral palette + compact metrics
        var darkCmp = ArcThemeConfig.DarkCompact.ResolveArcToken();
        Assert.True(darkCmp.IsDark);
        Assert.True(darkCmp.IsCompact);
        Assert.Equal(ColorRgba.FromHex("#141414"), darkCmp.Background);
        Assert.Equal(28f, darkCmp.ControlSizeMD);
        Assert.Equal(4f, darkCmp.RadiusControl);
    }

    [Fact]
    public void ArcSpringPhysics_EvaluatesAllSevenPresetsAndMotionLevels()
    {
        foreach (var preset in Enum.GetValues<ArcSpring>())
        {
            var spec = ArcMotionPresets.Get(preset);
            Assert.True(spec.Stiffness > 0.0);
            Assert.True(spec.Damping > 0.0);
            Assert.True(spec.EstimateSettleMs() > 0);

            var p0 = ArcSpringSolver.EvaluateProgress(in spec, 0.0);
            var pLate = ArcSpringSolver.EvaluateProgress(in spec, 3.0);
            Assert.Equal(0.0, p0, precision: 6);
            Assert.InRange(pLate, 0.99, 1.01);
        }

        // Underdamped Morph spring (bounce=0.16, zeta=0.84) mathematically overshoots to ~1.0077 before settling
        var morphPeak = 0.0;
        for (var i = 1; i <= 120; i++)
        {
            morphPeak = Math.Max(morphPeak, ArcSpringSolver.EvaluateProgress(in ArcMotionPresets.Morph, i * 0.01));
        }
        Assert.True(morphPeak > 1.005, $"Expected underdamped Morph spring overshoot > 1.005, got {morphPeak}.");

        // Motion level scaling
        Assert.Equal(240, ArcMotionPresets.ScaleDuration(240, ArcMotionLevel.Full));
        Assert.Equal(96, ArcMotionPresets.ScaleDuration(240, ArcMotionLevel.Reduced));
        Assert.Equal(0, ArcMotionPresets.ScaleDuration(240, ArcMotionLevel.Off));

        var motionOff = (new ArcThemeConfig { MotionLevel = ArcMotionLevel.Off }).ResolveArcToken();
        Assert.Equal(0, motionOff.DurationStandardMs);
        Assert.Equal(0, motionOff.DurationSpringMs);
    }

    [Fact]
    public void ArcIconCatalog_ParsesAllBuiltInLucideIconsAndSlugs()
    {
        Assert.True(ArcIconCatalog.BuiltInCount >= 180);

        foreach (var name in Enum.GetValues<ArcIconName>())
        {
            if (name == ArcIconName.None)
            {
                Assert.Equal(0, ArcIconCatalog.GetPath(name).VerbCount);
                continue;
            }
            var path = ArcIconCatalog.GetPath(name);
            Assert.True(path.VerbCount > 0, $"Expected non-empty VectorPath for built-in icon {name}.");
        }

        Assert.True(ArcIconCatalog.TryParseSlug("check", out var check));
        Assert.Equal(ArcIconName.Check, check);
        Assert.True(ArcIconCatalog.TryParseSlug("chevron-down", out var chev));
        Assert.Equal(ArcIconName.ChevronDown, chev);
        Assert.False(ArcIconCatalog.TryParseSlug("non-existent-icon", out _));

        var custom = ArcIconCatalog.GetOrParseCustomSvg("M2 12 L22 12");
        Assert.True(custom.VerbCount >= 2);
    }

    [Fact]
    public void ArcThemeProviderAndFullRegistry_SwitchLightDarkCompactAccentWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "TestRoot");

        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var coordinator = new ThemeSwitchCoordinator();
        ArcFullThemeRegistry.RegisterAllComponents(coordinator);

        var button = new ArcButton { Text = "Save", Variant = ArcButtonVariant.Primary };
        var card = new ArcCard { Title = "Card", Subtitle = "Crisp AntD corners" };
        var provider = new ArcThemeProvider
        {
            Config = config,
            Children = [button, card]
        };

        provider.Mount(arena, root);
        ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);

        // Light default: AntD-calibrated 6px button radius and 8px card radius
        Assert.Equal(6f, arena.GetVisualStyle(button.RootNode).BorderRadius);
        Assert.Equal(8f, arena.GetVisualStyle(card.RootNode).BorderRadius);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(provider.RootNode).BackgroundRgba);

        // Switch live to Dark + Compact + Violet
        config.UpdateTheme(new ArcThemeConfig
        {
            Appearance = ArcAppearance.Dark,
            Density = ArcDensity.Compact,
            Accent = ArcAccentPreset.Violet
        });
        scheduler.FlushFrame();
        ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);

        Assert.Equal(4f, arena.GetVisualStyle(button.RootNode).BorderRadius);
        Assert.Equal(6f, arena.GetVisualStyle(card.RootNode).BorderRadius);
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(provider.RootNode).BackgroundRgba);

        // Switch to Square corners
        config.SetCornerStyle(ArcCornerStyle.Square);
        scheduler.FlushFrame();
        ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);
        Assert.Equal(0f, arena.GetVisualStyle(button.RootNode).BorderRadius);
        Assert.Equal(0f, arena.GetVisualStyle(card.RootNode).BorderRadius);

        provider.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void All160ArcComponents_MountThemeLayoutAndUnmountWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "SmokeRoot");
        var layout = new FlexLayoutEngine();
        var cache = new StyleSheetCache();
        var light = ArcThemeConfig.LightDefault.Resolve();
        var dark = ArcThemeConfig.DarkDefault.Resolve();
        var compact = ArcThemeConfig.DarkCompact.Resolve();

        ArcComponentBase[] allComponents =
        [
            // Theme & Icons (2)
            new ArcThemeProvider(),
            new ArcIcon { Name = ArcIconName.Sparkles },

            // Buttons (11)
            new ArcButton { Text = "Action", Variant = ArcButtonVariant.Primary },
            new ArcActionButton { Icon = ArcIconName.Plus, Label = "Add" },
            new ArcActionSwap { PrimaryIcon = ArcIconName.Play, AlternateIcon = ArcIconName.Pause },
            new ArcButtonGroup(),
            new ArcConfirmMorph { PromptText = "Delete" },
            new ArcCopyButton { TextToCopy = "wowui-arc" },
            new ArcExpandingButtonGroup(),
            new ArcFloatingButtonGroup(),
            new ArcIconMorph { FromIcon = ArcIconName.Menu, ToIcon = ArcIconName.X },
            new ArcSplitButton { Text = "Deploy" },
            new ArcThemeSwitcher(),

            // Toggles (9)
            new ArcCheckbox { Label = "Accept" },
            new ArcSwitch { Label = "Dark mode" },
            new ArcRadioGroup<string> { Options = [new("a", "Alpha"), new("b", "Beta")], Value = "a" },
            new ArcRadioCards<string> { Options = [new("s", "Standard", "Default"), new("c", "Compact", "Dense")], Value = "s" },
            new ArcSegmentedControl { Options = [new("d", "Day"), new("w", "Week")] },
            new ArcToggleGroup(),
            new ArcBillingToggle(),
            new ArcEnumSelector<ArcDensity> { Value = ArcDensity.Default },
            new ArcRating { Value = 4f },

            // TextFields (9)
            new ArcInput { Placeholder = "Enter name" },
            new ArcTextarea { Placeholder = "Notes" },
            new ArcPasswordField { Placeholder = "Secret" },
            new ArcPasswordStrength { Password = "ArcDesign#2026" },
            new ArcSearchBox { Placeholder = "Search" },
            new ArcSearchField { Placeholder = "Search docs" },
            new ArcExpandingSearch(),
            new ArcInlineEdit { Value = "Editable title" },
            new ArcLazyValueField { Value = "Deferred" },

            // SpecialInputs (9)
            new ArcNumberField { Value = 42m },
            new ArcMoneyInput { Amount = 199.95m },
            new ArcPhoneInput { Number = "555-0100" },
            new ArcScrubInput { Label = "Radius", Value = 6.0 },
            new ArcTagInput { Tags = ["wowui", "arc"] },
            new ArcMentionInput { Value = "Hi @" },
            new ArcShortcutRecorder { Shortcut = "Ctrl+K" },
            new ArcTokenTextEditor { Text = "Hello world" },
            new ArcOnScreenKeyboard(),

            // Forms (5)
            new ArcForm(),
            new ArcFormItem<string> { Label = "Email", Name = "email" },
            new ArcFormSchemaRenderer(),
            new ArcFormDesigner(),
            new ArcRecordEditor(),

            // Selects (10)
            new ArcSelect<string> { Options = [new("1", "One"), new("2", "Two")], Value = "1" },
            new ArcSelectItem { Label = "Item" },
            new ArcMultiSelect<string> { Options = [new("1", "One"), new("2", "Two")] },
            new ArcCombobox(),
            new ArcMorphSelect(),
            new ArcCascader(),
            new ArcTreeSelect(),
            new ArcChipGroup(),
            new ArcTransferBox(),
            new ArcLookup { Items = [new("1", "SUP-01", "Acme Corp")] },

            // Sliders (5)
            new ArcSlider { Value = 50.0 },
            new ArcElasticSlider { Value = 30.0 },
            new ArcLensRange { Start = 20.0, End = 80.0 },
            new ArcRangeHistogramSlider { Buckets = [4, 10, 18, 12, 6], Start = 20.0, End = 75.0 },
            new ArcRulerSlider { Value = 24.0 },

            // Pickers (6)
            new ArcCalendar { SelectedDate = new DateOnly(2026, 12, 18) },
            new ArcDatePicker { Value = new DateOnly(2026, 12, 18) },
            new ArcDateRangePicker(),
            new ArcTimePicker { Value = new TimeOnly(14, 30) },
            new ArcDateTimePicker { Value = new DateTime(2026, 12, 18, 14, 30, 0) },
            new ArcColorPicker { Value = ColorRgba.FromHex("#7747FF") },

            // Overlays (7)
            new ArcDialog { Title = "Confirm" },
            new ArcDrawer { Title = "Inspector" },
            new ArcBottomSheet { Title = "Options" },
            new ArcPopover { Title = "Info", Content = "Details" },
            new ArcTooltip { Text = "Helpful tip" },
            new ArcHoverCard { Title = "ArcDesign" },
            new ArcSplashScreen { Title = "Loading" },

            // Menus (4)
            new ArcContextMenu(),
            new ArcDropdownMenu { TriggerLabel = "Actions" },
            new ArcRadialMenu(),
            new ArcUserMenu { UserName = "Alex" },

            // Messages (5)
            new ArcAlert { Title = "Notice", Description = "Crisp AntD corners enabled." },
            new ArcAnnouncementBar { Text = "ArcDesign v1 ready" },
            new ArcCookieConsent(),
            new ArcToast { Title = "Saved" },
            new ArcToastStack(),

            // Navigation (4)
            new ArcBreadcrumb(),
            new ArcTabs(),
            new ArcFluidTabControl(),
            new ArcPagination { TotalItems = 120, PageSize = 10 },

            // Cards (4)
            new ArcCard { Title = "Overview" },
            new ArcEmptyState { Title = "Nothing here" },
            new ArcMetricCard { Label = "Requests", Value = "12.4k", Delta = "+8.2%" },
            new ArcMetricTicker(),

            // Avatars (4)
            new ArcAvatar { Name = "Ada Lovelace" },
            new ArcAvatarGroup(),
            new ArcBadge { Text = "Beta", Status = ArcStatus.Info },
            new ArcPresenceStack(),

            // Activity (2)
            new ArcCommentThread(),
            new ArcTimeline(),

            // Progress (7)
            new ArcProgress { Value = 64f, ShowLabel = true },
            new ArcProgressRing { Value = 78f },
            new ArcSkeleton { Lines = 3 },
            new ArcStepper(),
            new ArcCountdown { Remaining = TimeSpan.FromMinutes(5) },
            new ArcOnboardingChecklist { Title = "Setup" },
            new ArcUsageMeter { Label = "Storage", Used = 76, Limit = 100, Unit = "GB" },

            // Gestures (3)
            new ArcHoldToConfirm(),
            new ArcReactions(),
            new ArcSwipeActions(),

            // Tables (9)
            new ArcTable<string, string>(),
            new ArcTreeTable(),
            new ArcTreeView(),
            new ArcReorderableList(),
            new ArcFilterToolbar(),
            new ArcTextFilterBox(),
            new ArcNumberFilterBox(),
            new ArcCodeBlock { Code = "var x = 42;", Language = "csharp" },
            new ArcJsonViewer { Json = "{\"framework\":\"WowUI\",\"radius\":6}" },

            // Editors (4)
            new ArcAvatarUpload { Initials = "WD" },
            new ArcFileDropzone(),
            new ArcPropertyGrid(),
            new ArcSignaturePad(),

            // Expand (5)
            new ArcAccordion(),
            new ArcExpandableCard { Title = "Details" },
            new ArcExpandableText { Text = "Long text body demonstrating collapse and expand." },
            new ArcResizablePanels(),
            new ArcScrollArea(),

            // Content (4)
            new ArcWindow { Title = "Arc Studio" },
            new ArcMarkdown { Content = "# Heading\n\nParagraph with `code`." },
            new ArcChatThread(),
            new ArcChatComposer(),

            // Layout (7)
            new ArcBackToTop { CurrentScrollY = 300f },
            new ArcCyclicPanel { Items = ["A", "B", "C"] },
            new ArcFullScreenPanel { Title = "Canvas" },
            new ArcSticky { CurrentScrollY = 120f },
            new ArcTilePanel { Columns = 3 },
            new ArcVirtualizingUniformWrapPanel { TotalCount = 1000 },
            new ArcWaterfallPanel(),

            // Media (4)
            new ArcCardStack(),
            new ArcCarousel(),
            new ArcImageCompare(),
            new ArcPageViewer { TotalPages = 4 },

            // TextEffects (6)
            new ArcInViewTitle { Text = "Welcome" },
            new ArcSlotText { Text = "1024" },
            new ArcTextMorph { Texts = ["Fast", "Native", "AOT"] },
            new ArcTextReveal { Text = "ArcDesign" },
            new ArcTextShimmer { Text = "Thinking..." },
            new ArcWaveText { Text = "WowUI" },

            // QrCode (1)
            new ArcQrCode { Value = "https://docs.tkcode.si/components" },
            new ArcBarcode { Value = "WOWUI-128" },
            new ArcBarcodeScannerInput(),

            // Charts (14)
            new ArcBarChart { Title = "Bars", Points = [new("Q1", 40), new("Q2", 75), new("Q3", 60)] },
            new ArcLineChart { Title = "Lines", Series = [new("CPU", [20, 45, 38, 72])] },
            new ArcDonutChart { Title = "Share", Slices = [new("Desktop", 60), new("Mobile", 40)] },
            new ArcGauge { Value = 72, Label = "Load", Unit = "%" },
            new ArcSparkline { Values = [10, 14, 12, 22, 19, 28] },
            new ArcActivityHeatmap { Cells = [0, 1, 2, 4, 3, 2, 1, 0], Columns = 4, Rows = 2 },
            new ArcAnimatedCounter { Value = 4096 },
            new ArcBrushChart { Values = [12, 18, 25, 19, 32, 28] },
            new ArcRidgeline { Series = [new("A", [1, 4, 7, 3]), new("B", [2, 6, 5, 2])] },
            new ArcSlopeChart { Items = [new("Web", 30, 55), new("Native", 45, 78)] },
            new ArcSplitBar { Segments = [new("Pass", 85), new("Warn", 10), new("Fail", 5)] },
            new ArcStreamgraph { Series = [new("S1", [10, 20, 15]), new("S2", [8, 12, 18])] },
            new ArcTreemap { Items = [new("Core", 50), new("Style", 30), new("Layout", 20)] },
            new ArcWaffleChart { Items = [new("Active", 68), new("Idle", 32)] },

            // Illustrations (4)
            new ArcDataFlow { Title = "Pipeline" },
            new ArcMultiRegionFailover(),
            new ArcPaymentFlow(),
            new ArcVectorSearch { QueryLabel = "arc-design" }
        ];

        Assert.Equal(166, allComponents.Length);
        Assert.Equal(284, ArcFullThemeRegistry.TotalComponentCount);

        foreach (var component in allComponents)
        {
            component.Mount(arena, root);
            Assert.False(component.RootNode.IsNone, $"{component.GetType().Name} did not produce a RootNode.");
            component.ApplyTheme(arena, in light, cache);
            component.ApplyTheme(arena, in dark, cache);
            component.ApplyTheme(arena, in compact, cache);
            layout.ComputeLayout(arena, root, 1280f, 720f);
            component.Unmount(arena);
            scheduler.FlushFrame();
            Assert.Equal(1, arena.ActiveCount);
        }
    }

    [Fact]
    public void ArcInteractiveComponents_ButtonsInputsFormsSelectsChartsQrCodeAndVirtualizationWorkCorrectly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "InteractiveRoot");
        var cache = new StyleSheetCache();
        var light = ArcThemeConfig.LightDefault.Resolve();

        // 1. ArcButton click & disabled guard
        var clicks = 0;
        var btn = new ArcButton { Text = "Run", OnClick = () => clicks++ };
        btn.Mount(arena, root);
        btn.ApplyTheme(arena, in light, cache);
        arena.DispatchEvent(btn.RootNode, EventKind.Click);
        Assert.Equal(1, clicks);
        btn.Disabled = true;
        arena.DispatchEvent(btn.RootNode, EventKind.Click);
        Assert.Equal(1, clicks);
        btn.Unmount(arena);

        // 2. ArcEnumSelector<ArcAccentPreset> zero-reflection enum options
        ArcAccentPreset pickedAccent = ArcAccentPreset.Neutral;
        var enumSel = new ArcEnumSelector<ArcAccentPreset>
        {
            Value = ArcAccentPreset.Neutral,
            OnChange = v => pickedAccent = v
        };
        enumSel.Mount(arena, root);
        enumSel.ApplyTheme(arena, in light, cache);
        enumSel.Select(ArcAccentPreset.Violet);
        Assert.Equal(ArcAccentPreset.Violet, pickedAccent);
        enumSel.Unmount(arena);

        // 3. ArcPasswordStrength deterministic scoring
        var pw = new ArcPasswordStrength { Password = "abc" };
        pw.Mount(arena, root);
        Assert.True(pw.Score <= 1);
        pw.Password = "ArcDesign#2026!";
        Assert.Equal(4, pw.Score);
        pw.Unmount(arena);

        // 4. ArcForm + ArcFormItem<string> zero-reflection validation
        var controller = new ArcFormController();
        var formItem = new ArcFormItem<string>
        {
            Label = "Username",
            Name = "username",
            Required = true,
            Rules = [ArcFormRules.Required<string>("Required!"), ArcFormRules.MinLength(3, "Too short")]
        };
        formItem.ValueGetter = () => "ab";
        var form = new ArcForm(controller) { Children = [formItem] };
        form.Mount(arena, root);
        Assert.False(form.Validate());
        Assert.Equal(ArcStatus.Danger, formItem.Status);
        formItem.ValueGetter = () => "alice";
        Assert.True(form.Validate());
        form.Unmount(arena);

        // 5. ArcVirtualizingUniformWrapPanel bounds active nodes for 10,000 items
        var vwrap = new ArcVirtualizingUniformWrapPanel
        {
            TotalCount = 10_000,
            ItemWidth = 120f,
            ItemHeight = 80f,
            ViewportWidth = 480f,
            ViewportHeight = 320f
        };
        vwrap.Mount(arena, root);
        vwrap.ApplyTheme(arena, in light, cache);
        Assert.True(arena.ActiveCount < 120, $"Virtual wrap panel should stay bounded, got {arena.ActiveCount} nodes.");
        vwrap.Unmount(arena);

        // 6. ArcQrCode + ArcBarChart + ArcProgressRing emit real GPU VectorPath layers and clean up on unmount
        var qr = new ArcQrCode { Value = "https://docs.tkcode.si/components", SizePx = 160f };
        var bar = new ArcBarChart { Title = "Sales", Points = [new("Jan", 30), new("Feb", 65), new("Mar", 50)] };
        var ring = new ArcProgressRing { Value = 80f, SizePx = 72f };
        qr.Mount(arena, root);
        bar.Mount(arena, root);
        ring.Mount(arena, root);
        ArcFullThemeRegistry.ApplyFullTheme(arena, root, in light, cache);

        var vecTable = VectorPathTable.TryGetFor(arena);
        Assert.NotNull(vecTable);
        Assert.True(vecTable!.Count >= 3, $"Expected >= 3 GPU vector layers (QR + BarChart + ProgressRing), found {vecTable.Count}.");

        qr.Unmount(arena);
        bar.Unmount(arena);
        ring.Unmount(arena);
        Assert.Equal(0, vecTable.Count);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void ArcDeepGroupBehaviors_ConfirmCopyToastTableJsonMarkdownChartsAndIllustrations()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "DeepRoot");
        var cache = new StyleSheetCache();
        var light = ArcThemeConfig.LightDefault.Resolve();
        var dark = ArcThemeConfig.DarkDefault.Resolve();

        // 1. ArcButton with ICommand CanExecute synchronization
        var cmdRuns = 0;
        var canRun = false;
        var testCmd = new DelegateTestCommand(() => cmdRuns++, () => canRun);
        var cmdBtn = new ArcButton { Text = "RunCmd", Command = testCmd };
        cmdBtn.Mount(arena, root);
        Assert.True((arena.GetState(cmdBtn.RootNode) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(cmdBtn.RootNode, EventKind.Click);
        Assert.Equal(0, cmdRuns);
        canRun = true;
        testCmd.RaiseCanExecuteChanged();
        scheduler.FlushFrame();
        Assert.True((arena.GetState(cmdBtn.RootNode) & ElementStateFlags.Disabled) == 0);
        arena.DispatchEvent(cmdBtn.RootNode, EventKind.Click);
        Assert.Equal(1, cmdRuns);
        cmdBtn.Unmount(arena);

        // 2. ArcConfirmMorph two-step confirm flow
        var confirmed = 0;
        var confirm = new ArcConfirmMorph { PromptText = "Delete", OnConfirm = () => confirmed++ };
        confirm.Mount(arena, root);
        Assert.False(confirm.Confirming);
        confirm.BeginConfirm();
        Assert.True(confirm.Confirming);
        confirm.Confirm();
        Assert.Equal(1, confirmed);
        Assert.False(confirm.Confirming);
        confirm.Unmount(arena);

        // 3. ArcNumberField exact decimal stepping & clamping
        decimal lastNum = 0m;
        var numField = new ArcNumberField { Value = 9m, Min = 0m, Max = 10m, Step = 2m, OnChange = v => lastNum = v };
        numField.Mount(arena, root);
        numField.StepUp();
        Assert.Equal(10m, numField.Value);
        Assert.Equal(10m, lastNum);
        numField.StepDown();
        Assert.Equal(8m, numField.Value);
        numField.Unmount(arena);

        // 4. ArcToastStack queue + dismiss
        var toasts = new ArcToastStack { MaxCount = 3 };
        toasts.Mount(arena, root);
        var h1 = toasts.Show("Saved", "Changes persisted", ArcStatus.Success);
        _ = toasts.Show("Warning", "Near quota", ArcStatus.Warning);
        Assert.Equal(2, toasts.ActiveCount);
        h1.Dismiss();
        Assert.Equal(1, toasts.ActiveCount);
        toasts.Clear();
        Assert.Equal(0, toasts.ActiveCount);
        toasts.Unmount(arena);

        // 5. ArcBadge overflow formatting & ArcUsageMeter threshold escalation
        var badge = new ArcBadge { Count = 142, OverflowCount = 99 };
        badge.Mount(arena, root);
        Assert.Equal("99+", badge.DisplayLabel);
        badge.Unmount(arena);

        var meter = new ArcUsageMeter { Label = "Disk", Used = 95, Limit = 100, WarningRatio = 0.75, DangerRatio = 0.9 };
        meter.Mount(arena, root);
        Assert.Equal(ArcStatus.Danger, meter.EffectiveStatus);
        meter.Used = 80;
        Assert.Equal(ArcStatus.Warning, meter.EffectiveStatus);
        meter.Unmount(arena);

        // 6. ArcJsonViewer valid & malformed JSON without reflection
        var jsonViewer = new ArcJsonViewer { Json = "{\"name\":\"WowUI.ArcDesign\",\"radius\":6,\"compact\":true}" };
        jsonViewer.Mount(arena, root);
        Assert.Null(jsonViewer.ParseError);
        jsonViewer.Json = "{ invalid json";
        Assert.False(string.IsNullOrEmpty(jsonViewer.ParseError));
        jsonViewer.Unmount(arena);

        // 7. ArcMarkdown streaming parser
        var md = new ArcMarkdown { Content = "# Title\n\n- Item A\n- Item B\n\n```csharp\nvar r = 6;\n```", Streaming = true };
        md.Mount(arena, root);
        Assert.True(md.Blocks.Count >= 3);
        md.Unmount(arena);

        // 8. ArcTable sorting & row selection
        var rows = new[]
        {
            new SampleRow(1, "Charlie", 30),
            new SampleRow(2, "Alice", 10),
            new SampleRow(3, "Bob", 20)
        };
        var table = new ArcTable<SampleRow, int>
        {
            Columns =
            [
                new ArcTableColumn<SampleRow>
                {
                    Key = "name",
                    Title = "Name",
                    ValueSelector = static r => r.Name,
                    Comparer = Comparer<SampleRow>.Create(static (a, b) => string.CompareOrdinal(a.Name, b.Name))
                },
                new ArcTableColumn<SampleRow>
                {
                    Key = "score",
                    Title = "Score",
                    ValueSelector = static r => r.Score.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Comparer = Comparer<SampleRow>.Create(static (a, b) => a.Score.CompareTo(b.Score))
                }
            ],
            Rows = rows,
            KeySelector = static r => r.Id
        };
        table.Mount(arena, root);
        table.ApplyTheme(arena, in light, cache);
        table.ToggleSort("name");
        scheduler.FlushFrame();
        Assert.Equal("Alice", table.ProcessedRows[0].Name);
        table.ToggleSort("name");
        scheduler.FlushFrame();
        Assert.Equal("Charlie", table.ProcessedRows[0].Name);
        table.Unmount(arena);

        // 9. All 13 vector Charts + 4 Illustrations emit real GPU VectorPath layers and clean up on unmount
        ArcComponentBase[] vectorComponents =
        [
            new ArcBarChart { Points = [new("A", 10), new("B", 20)] },
            new ArcLineChart { Series = [new("S", [1, 4, 2, 5])] },
            new ArcDonutChart { Slices = [new("X", 60), new("Y", 40)] },
            new ArcGauge { Value = 75 },
            new ArcSparkline { Values = [2, 5, 3, 8] },
            new ArcActivityHeatmap { Cells = [1, 2, 3, 4], Columns = 2, Rows = 2 },
            new ArcBrushChart { Values = [3, 6, 4, 9] },
            new ArcRidgeline { Series = [new("R1", [1, 3, 2]), new("R2", [2, 5, 1])] },
            new ArcSlopeChart { Items = [new("Metric", 20, 50)] },
            new ArcSplitBar { Segments = [new("A", 70), new("B", 30)] },
            new ArcStreamgraph { Series = [new("S1", [4, 7, 5]), new("S2", [2, 5, 6])] },
            new ArcTreemap { Items = [new("A", 60), new("B", 40)] },
            new ArcWaffleChart { Items = [new("Done", 65), new("Todo", 35)] },
            new ArcDataFlow(),
            new ArcMultiRegionFailover(),
            new ArcPaymentFlow(),
            new ArcVectorSearch()
        ];

        var vecTable = VectorPathTable.For(arena);
        foreach (var vc in vectorComponents)
        {
            vc.Mount(arena, root);
            vc.ApplyTheme(arena, in light, cache);
            Assert.True(vecTable.Count > 0, $"{vc.GetType().Name} did not emit any GPU VectorPath layers.");
            vc.ApplyTheme(arena, in dark, cache);
            Assert.True(vecTable.Count > 0, $"{vc.GetType().Name} lost GPU VectorPath layers on dark theme switch.");
            vc.Unmount(arena);
            Assert.Equal(0, vecTable.Count);
        }

        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void ArcGalleryShowcase_RendersCrispLightDarkAndCompactSnapshots()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "SnapshotRoot");
        var layout = new FlexLayoutEngine();
        using var backend = new SkiaWasmRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var showcase = new ArcGalleryShowcase
        {
            Config = config,
            TelemetryText = "ArcDesign Gallery | 160 C+D Components | AntD Corners | Compact Ready"
        };
        showcase.Mount(arena, root);

        var dirInfo = new DirectoryInfo(AppContext.BaseDirectory);
        while (dirInfo is not null && !File.Exists(Path.Combine(dirInfo.FullName, "WowUI.slnx")))
        {
            dirInfo = dirInfo.Parent;
        }
        var outDir = Path.Combine(dirInfo!.FullName, "artifacts", "verify", "arcdesign");
        Directory.CreateDirectory(outDir);

        void RenderAndVerify(ArcThemeConfig cfg, string fileName, ColorRgba expectedBg)
        {
            config.UpdateTheme(cfg);
            scheduler.FlushFrame();

            var theme = config.Theme.Value;
            var alias = theme.Alias;
            var arcToken = ArcGlobalToken.FromAlias(in alias);
            pipeline.ClearColorRgba = arcToken.Background.Packed;
            ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
            showcase.ApplyTheme(arena, config);
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 1280f, Height = 820f, Background = arcToken.Background });
            StyleResolver.SetInlineStyle(arena, showcase.RootNode, new StyleDeclaration { Width = 1280f, Height = 820f });
            StyleResolver.ResolveTree(arena, root);
            arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);

            _ = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);
            StyleResolver.ResolveTree(arena, root);
            arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
            var metrics = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);
            Assert.True(metrics.DrawCommands > 100, $"Expected rich draw list (>100 cmds), got {metrics.DrawCommands}.");

            var corner = backend.SamplePixelRgba(4, 4);
            Assert.Equal(expectedBg.R, corner.R);
            Assert.Equal(expectedBg.G, corner.G);
            Assert.Equal(expectedBg.B, corner.B);

            var distinct = new HashSet<uint>();
            for (var y = 0; y < 760; y += 8)
            {
                for (var x = 0; x < 1280; x += 8)
                {
                    var p = backend.SamplePixelRgba(x, y);
                    distinct.Add(((uint)p.R << 16) | ((uint)p.G << 8) | p.B);
                }
            }
            Assert.True(distinct.Count >= 25, $"Expected rich rendered frame (>=25 distinct RGB samples), got {distinct.Count}.");

            var path = Path.Combine(outDir, fileName);
            Assert.True(backend.SaveSnapshotPng(path), $"Failed to save snapshot to {path}.");
        }

        RenderAndVerify(ArcThemeConfig.LightDefault, "arc-light-antd.png", ColorRgba.FromHex("#FFFFFF"));
        RenderAndVerify(ArcThemeConfig.DarkDefault with { Accent = ArcAccentPreset.Violet }, "arc-dark-violet.png", ColorRgba.FromHex("#141414"));
        RenderAndVerify(ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Blue }, "arc-dark-compact.png", ColorRgba.FromHex("#141414"));

        showcase.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    private sealed record SampleRow(int Id, string Name, int Score);

    private sealed class DelegateTestCommand(Action execute, Func<bool> canExecute) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute();
        public void Execute(object? parameter) => execute();
        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
