using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Application-wide Ant Design defaults applied by <see cref="AntDesignHostingExtensions.UseAntDesign"/>.</summary>
public sealed class AntDesignOptions
{
    /// <summary>Initial theme (algorithms + seed token overrides). Change it at runtime through <see cref="ConfigProvider.UpdateTheme(ThemeConfig, ButtonTokenPatch)"/>.</summary>
    public ThemeConfig Theme { get; set; } = new() { Algorithms = [ThemeAlgorithm.Default] };

    public AntLocale Locale { get; set; } = AntLocale.EnUS;
    public AntControlSize ComponentSize { get; set; } = AntControlSize.Middle;
    public AntDirection Direction { get; set; } = AntDirection.Ltr;

    /// <summary>
    /// When <see langword="true"/>, eagerly compiles and registers all Ant Design component stylesheets on startup
    /// and theme switches. Defaults to <see langword="false"/> so only stylesheets for scopes actually used in the
    /// arena are materialized on demand.
    /// </summary>
    public bool EagerRegisterAllStyleSheets { get; set; }
}

/// <summary>Registers Ant Design as the design system of a WowUI application.</summary>
public static class AntDesignHostingExtensions
{
    /// <summary>
    /// Adds Ant Design: a singleton <see cref="ConfigProvider"/> (inject it to switch themes at runtime), the ambient
    /// <see cref="AntConfigContext"/> for every component in the window, all component stylesheets and automatic theme
    /// re-application when the provider's theme changes.
    /// </summary>
    public static TBuilder UseAntDesign<TBuilder>(this TBuilder builder, Action<AntDesignOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new AntDesignOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        // Created lazily on the UI thread (when the window resolves its design systems) so its theme signal binds to the UI scheduler.
        builder.Services.TryAddSingleton(static sp => new ConfigProvider(sp.GetRequiredService<AntDesignOptions>().Theme));
        return builder.UseDesignSystem<TBuilder, AntDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Ant Design.</summary>
public sealed class AntDesignSystem : IWowUIDesignSystem
{
    private readonly AntDesignOptions _options;

    public AntDesignSystem(ConfigProvider provider, AntDesignOptions options)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        Provider = provider;
        _options = options;
    }

    public string Name => "Ant Design";

    /// <summary>Theme provider shared by every Ant Design component in the application.</summary>
    public ConfigProvider Provider { get; }

    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var ambient = new AntConfigContext(Provider, _options.ComponentSize, componentDisabled: false, _options.Direction, _options.Locale);
        // Push serves components resolving config while mounting; the subtree scope serves lookups after attachment.
        var mountScope = AntConfigContext.Push(context.Arena, ambient);
        var subtreeScope = AntConfigContext.RegisterSubtreeScope(context.Arena, context.Root, ambient);
        Func<ushort, ResolvedStyleSheet?> lazyResolver = ResolveLazyScopedSheet;
        StyleResolver.RegisterLazyScopedSheetResolver(context.Arena, lazyResolver);

        var themeScheduler = (Provider.Theme as Signal<ResolvedTheme>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        var themeEffect = new ReactiveEffect(() =>
        {
            _ = Provider.Theme.Value;
            if (initialized) context.InvalidateTheme();
            initialized = true;
        }, themeScheduler);

        return new ActionDisposable(() =>
        {
            StyleResolver.UnregisterLazyScopedSheetResolver(context.Arena, lazyResolver);
            themeEffect.Dispose();
            subtreeScope.Dispose();
            mountScope.Dispose();
        });
    }

    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = ReactiveScheduler.RunUntracked(() => Provider.Theme.Value);
        context.ActiveTheme = theme;
        context.ActiveStyleCache = Provider.StyleCache;
        context.Animations.ApplyThemeMotion(in theme);
        context.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        context.Background = theme.Alias.ColorBgLayout;
        context.Foreground = theme.Alias.ColorText;

        if (_options.EagerRegisterAllStyleSheets)
        {
            AntdFullThemeRegistry.RegisterAllSheets(context.Arena, in theme, Provider.StyleCache, Provider);
        }
        else
        {
            StyleResolver.RefreshLazyScopedStyleSheets(context.Arena);
            var mounted = context.Arena.MountedComponents;
            for (var i = 0; i < mounted.Count; i++)
            {
                var comp = mounted[i];
                if (ReferenceEquals(comp, rootComponent) || comp.RootNode.IsNone || !context.Arena.IsAlive(comp.RootNode))
                {
                    continue;
                }
                var compCfg = (comp as AntComponentBase)?.Config
                    ?? AntConfigContext.TryGetForNode(context.Arena, comp.RootNode)?.Provider;
                if (compCfg is not null && !ReferenceEquals(compCfg, Provider))
                {
                    continue;
                }
                if (comp is IAntdCascadeThemedComponent cascade)
                {
                    cascade.RegisterThemeCascade(context.Arena, in theme, Provider.StyleCache, Provider);
                }
                else if (comp is IAntdThemedComponent themed)
                {
                    themed.ApplyTheme(context.Arena, Provider);
                }
            }
            AntdFullThemeRegistry.NotifyArenaThemeApplied(context.Arena, in theme);
        }
        if (rootComponent is IAntdThemedComponent antd)
        {
            antd.ApplyTheme(context.Arena, Provider);
        }
        ThemeAmbient.Publish(context.Arena, in theme, Provider.StyleCache);
        if (rootComponent is not IAntdThemedComponent and not IThemeableComponent && context.Arena.IsAlive(context.Root))
        {
            StyleResolver.ResolveTree(context.Arena, context.Root);
        }
    }

    private delegate StyleSheetHandle AntScopeSheetFactory(
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in AntdComponentTokenPatches patches);

    private static Dictionary<ushort, AntScopeSheetFactory>? s_scopeFactories;

    private ResolvedStyleSheet? ResolveLazyScopedSheet(ushort scopeId)
    {
        var factories = Volatile.Read(ref s_scopeFactories) ?? InitializeScopeFactories();
        if (!factories.TryGetValue(scopeId, out var factory))
        {
            return null;
        }

        var theme = ReactiveScheduler.RunUntracked(() => Provider.Theme.Value);
        var patches = Provider.ComponentOverrides;
        patches.Button = Provider.ButtonOverride;
        var handle = factory(in theme, Provider.StyleCache, in patches);
        return Provider.StyleCache.TryGetSheet(handle, out var sheet) ? sheet : null;
    }

    private static Dictionary<ushort, AntScopeSheetFactory> InitializeScopeFactories()
    {
        var map = new Dictionary<ushort, AntScopeSheetFactory>(100);

        static void AddAlias(Dictionary<ushort, AntScopeSheetFactory> m, ComponentStyleKey key, TokenStyleFactory<AliasToken> gen)
            => m[key.ScopeId] = (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches _) =>
            {
                var alias = t.Alias;
                return c.GetOrCreate(in t, key, in alias, 0u, gen);
            };

        static void AddToken<TToken>(Dictionary<ushort, AntScopeSheetFactory> m, ComponentStyleKey key, TokenStyleFactory<TToken> gen)
            where TToken : struct, IComponentToken<TToken>
            => m[key.ScopeId] = (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches _) =>
            {
                var alias = t.Alias;
                var tok = TToken.FromAlias(in alias);
                return c.GetOrCreate(in t, key, in tok, 0u, gen);
            };

        // Basic (6)
        map[ButtonStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = ButtonToken.FromAlias(t.Alias, in p.Button);
            return c.GetOrCreate(in t, ButtonStyles.StyleKey, in tok, p.Button.GetHash(), ButtonStyles.Generate);
        };
        map[AntTypographyStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = TypographyToken.FromAlias(t.Alias, in p.Typography);
            return c.GetOrCreate(in t, AntTypographyStyles.StyleKey, in tok, p.Typography.GetHash(), AntTypographyStyles.Generate);
        };
        map[AntDividerStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = DividerToken.FromAlias(t.Alias, in p.Divider);
            return c.GetOrCreate(in t, AntDividerStyles.StyleKey, in tok, p.Divider.GetHash(), AntDividerStyles.Generate);
        };
        map[AntSpaceStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = SpaceToken.FromAlias(t.Alias, in p.Space);
            return c.GetOrCreate(in t, AntSpaceStyles.StyleKey, in tok, p.Space.GetHash(), AntSpaceStyles.Generate);
        };
        map[AntFlexStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = SpaceToken.FromAlias(t.Alias, in p.Space);
            return c.GetOrCreate(in t, AntFlexStyles.StyleKey, in tok, p.Space.GetHash(), AntFlexStyles.Generate);
        };
        AddAlias(map, AntGridStyles.StyleKey, AntGridStyles.Generate);

        // Form (7)
        map[AntInputStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntInputStyles.StyleKey, in tok, p.Input.GetHash(), AntInputStyles.Generate);
        };
        map[AntInputNumberStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntInputNumberStyles.StyleKey, in tok, p.Input.GetHash(), AntInputNumberStyles.Generate);
        };
        map[AntCheckboxStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = CheckboxToken.FromAlias(t.Alias, in p.Checkbox);
            return c.GetOrCreate(in t, AntCheckboxStyles.StyleKey, in tok, p.Checkbox.GetHash(), AntCheckboxStyles.Generate);
        };
        map[AntRadioStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = RadioToken.FromAlias(t.Alias, in p.Radio);
            return c.GetOrCreate(in t, AntRadioStyles.StyleKey, in tok, p.Radio.GetHash(), AntRadioStyles.Generate);
        };
        map[AntSwitchStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = SwitchToken.FromAlias(t.Alias, in p.Switch);
            return c.GetOrCreate(in t, AntSwitchStyles.StyleKey, in tok, p.Switch.GetHash(), AntSwitchStyles.Generate);
        };
        map[AntSelectStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = SelectToken.FromAlias(t.Alias, in p.Select);
            return c.GetOrCreate(in t, AntSelectStyles.StyleKey, in tok, p.Select.GetHash(), AntSelectStyles.Generate);
        };
        map[AntFormStyles.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = FormToken.FromAlias(t.Alias, in p.Form);
            return c.GetOrCreate(in t, AntFormStyles.StyleKey, in tok, p.Form.GetHash(), AntFormStyles.Generate);
        };

        // Data Display foundation (6)
        AddToken<CardToken>(map, CardStyles.StyleKey, CardStyles.Generate);
        AddToken<TagToken>(map, TagStyles.StyleKey, TagStyles.Generate);
        AddToken<BadgeToken>(map, BadgeStyles.StyleKey, BadgeStyles.Generate);
        AddToken<TabsToken>(map, TabsStyles.StyleKey, TabsStyles.Generate);
        AddToken<ListToken>(map, ListStyles.StyleKey, ListStyles.Generate);
        AddToken<TableToken>(map, TableStyles.StyleKey, TableStyles.Generate);

        // Feedback foundation (6)
        AddToken<ModalToken>(map, ModalStyles.StyleKey, ModalStyles.Generate);
        AddToken<MessageToken>(map, MessageStyles.StyleKey, MessageStyles.Generate);
        AddToken<NotificationToken>(map, NotificationStyles.StyleKey, NotificationStyles.Generate);
        AddToken<TooltipToken>(map, TooltipStyles.StyleKey, TooltipStyles.Generate);
        AddToken<PopoverToken>(map, PopoverStyles.StyleKey, PopoverStyles.Generate);
        AddToken<SpinToken>(map, SpinStyles.StyleKey, SpinStyles.Generate);

        // General & Other (9)
        AddAlias(map, AntIcon.StyleKey, AntIcon.GenerateStyles);
        AddToken<FloatButtonToken>(map, AntFloatButton.StyleKey, AntFloatButton.GenerateStyles);
        AddToken<FloatButtonToken>(map, AntFloatButtonGroup.StyleKey, AntFloatButtonGroup.GenerateStyles);
        AddToken<FloatButtonToken>(map, AntBackTop.StyleKey, AntBackTop.GenerateStyles);
        AddAlias(map, AntAffix.StyleKey, AntAffix.GenerateStyles);
        AddAlias(map, AntConfigProvider.StyleKey, AntConfigProvider.GenerateStyles);
        AddAlias(map, AntApp.StyleKey, AntApp.GenerateStyles);
        map[AntLink.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = TypographyToken.FromAlias(t.Alias, in p.Typography);
            return c.GetOrCreate(in t, AntLink.StyleKey, in tok, p.Typography.GetHash(), AntLink.GenerateStyles);
        };
        map[AntSpaceCompact.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = SpaceToken.FromAlias(t.Alias, in p.Space);
            return c.GetOrCreate(in t, AntSpaceCompact.StyleKey, in tok, p.Space.GetHash(), AntSpaceCompact.GenerateStyles);
        };

        // Layout (9)
        AddToken<LayoutToken>(map, AntLayout.StyleKey, AntLayout.GenerateStyles);
        AddToken<LayoutToken>(map, AntLayoutHeader.StyleKey, AntLayoutHeader.GenerateStyles);
        AddToken<LayoutToken>(map, AntLayoutSider.StyleKey, AntLayoutSider.GenerateStyles);
        AddToken<LayoutToken>(map, AntLayoutContent.StyleKey, AntLayoutContent.GenerateStyles);
        AddToken<LayoutToken>(map, AntLayoutFooter.StyleKey, AntLayoutFooter.GenerateStyles);
        AddToken<SplitterToken>(map, AntSplitter.StyleKey, AntSplitter.GenerateStyles);
        AddToken<SplitterToken>(map, AntSplitterPanel.StyleKey, AntSplitterPanel.GenerateStyles);
        AddAlias(map, AntMasonryStyles.StyleKey, AntMasonryStyles.GenerateStyles);
        AddToken<WindowTitleBarToken>(map, AntWindowTitleBar.StyleKey, AntWindowTitleBar.GenerateStyles);

        // Navigation (7)
        AddToken<AnchorToken>(map, AntAnchor.StyleKey, AntAnchor.GenerateStyles);
        AddToken<BreadcrumbToken>(map, AntBreadcrumb.StyleKey, AntBreadcrumb.GenerateStyles);
        AddToken<DropdownToken>(map, AntDropdown.StyleKey, AntDropdown.GenerateStyles);
        AddToken<DropdownToken>(map, AntDropdownButton.StyleKey, AntDropdownButton.GenerateStyles);
        AddToken<MenuToken>(map, AntMenu.StyleKey, AntMenu.GenerateStyles);
        AddToken<PaginationToken>(map, AntPagination.StyleKey, AntPagination.GenerateStyles);
        AddToken<StepsToken>(map, AntSteps.StyleKey, AntSteps.GenerateStyles);

        // Feedback extended (7)
        AddToken<AlertToken>(map, AntAlert.StyleKey, AntAlert.GenerateStyles);
        AddToken<DrawerToken>(map, AntDrawer.StyleKey, AntDrawer.GenerateStyles);
        AddToken<PopconfirmToken>(map, AntPopconfirm.StyleKey, AntPopconfirm.GenerateStyles);
        AddToken<ProgressToken>(map, AntProgress.StyleKey, AntProgress.GenerateStyles);
        AddToken<ResultToken>(map, AntResult.StyleKey, AntResult.GenerateStyles);
        AddToken<SkeletonToken>(map, AntSkeleton.StyleKey, AntSkeleton.GenerateStyles);
        AddAlias(map, AntWatermark.StyleKey, AntWatermark.GenerateStyles);

        // Data Display extended + subcomponents (20)
        AddToken<AvatarToken>(map, AntAvatar.StyleKey, AntAvatar.GenerateStyles);
        AddToken<AvatarToken>(map, AntAvatarGroup.StyleKey, AntAvatarGroup.GenerateStyles);
        AddAlias(map, AntEmpty.StyleKey, AntEmpty.GenerateStyles);
        AddToken<DescriptionsToken>(map, AntDescriptions.StyleKey, AntDescriptions.GenerateStyles);
        AddToken<StatisticToken>(map, AntStatistic.StyleKey, AntStatistic.GenerateStyles);
        AddToken<StatisticToken>(map, AntStatisticCountdown.StyleKey, AntStatisticCountdown.GenerateStyles);
        AddToken<SegmentedToken>(map, AntSegmented.StyleKey, AntSegmented.GenerateStyles);
        AddToken<TimelineToken>(map, AntTimeline.StyleKey, AntTimeline.GenerateStyles);
        AddToken<CollapseToken>(map, AntCollapse.StyleKey, AntCollapse.GenerateStyles);
        AddToken<CarouselToken>(map, AntCarousel.StyleKey, AntCarousel.GenerateStyles);
        AddToken<QRCodeToken>(map, AntQRCode.StyleKey, AntQRCode.GenerateStyles);
        AddToken<QRCodeToken>(map, AntBarcode.StyleKey, AntBarcode.GenerateStyles);
        AddToken<ImageToken>(map, AntImage.StyleKey, AntImage.GenerateStyles);
        AddToken<ImageToken>(map, AntImagePreviewGroup.StyleKey, AntImagePreviewGroup.GenerateStyles);
        AddToken<CalendarToken>(map, AntCalendar.StyleKey, AntCalendar.GenerateStyles);
        AddToken<TreeToken>(map, AntTree.StyleKey, AntTree.GenerateStyles);
        AddToken<TreeToken>(map, AntDirectoryTree.StyleKey, AntDirectoryTree.GenerateStyles);
        AddToken<TourToken>(map, AntTour.StyleKey, AntTour.GenerateStyles);
        AddToken<BadgeToken>(map, AntBadgeRibbon.StyleKey, AntBadgeRibbon.GenerateStyles);
        AddToken<CardToken>(map, AntCardMeta.StyleKey, AntCardMeta.GenerateStyles);
        AddToken<CardToken>(map, AntCardGrid.StyleKey, AntCardGrid.GenerateStyles);

        // Data Entry extended + subcomponents (18)
        AddToken<RateToken>(map, AntRate.StyleKey, AntRate.GenerateStyles);
        AddToken<SliderToken>(map, AntSlider.StyleKey, AntSlider.GenerateStyles);
        map[AntAutoComplete.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntAutoComplete.StyleKey, in tok, p.Input.GetHash(), AntAutoComplete.GenerateStyles);
        };
        map[AntMentions.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntMentions.StyleKey, in tok, p.Input.GetHash(), AntMentions.GenerateStyles);
        };
        AddToken<ColorPickerToken>(map, AntColorPicker.StyleKey, AntColorPicker.GenerateStyles);
        AddToken<UploadToken>(map, AntUpload.StyleKey, AntUpload.GenerateStyles);
        AddToken<UploadToken>(map, AntUploadDragger.StyleKey, AntUploadDragger.GenerateStyles);
        AddToken<DatePickerToken>(map, AntTimePicker.StyleKey, AntTimePicker.GenerateStyles);
        AddToken<DatePickerToken>(map, AntTimeRangePicker.StyleKey, AntTimeRangePicker.GenerateStyles);
        AddToken<DatePickerToken>(map, AntDatePicker.StyleKey, AntDatePicker.GenerateStyles);
        AddToken<DatePickerToken>(map, AntRangePicker.StyleKey, AntRangePicker.GenerateStyles);
        AddToken<CascaderToken>(map, AntCascader.StyleKey, AntCascader.GenerateStyles);
        AddToken<CascaderToken>(map, AntTreeSelect.StyleKey, AntTreeSelect.GenerateStyles);
        AddToken<TransferToken>(map, AntTransfer.StyleKey, AntTransfer.GenerateStyles);
        map[AntTextArea.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntTextArea.StyleKey, in tok, p.Input.GetHash(), AntTextArea.GenerateStyles);
        };
        map[AntInputPassword.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntInputPassword.StyleKey, in tok, p.Input.GetHash(), AntInputPassword.GenerateStyles);
        };
        map[AntInputSearch.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntInputSearch.StyleKey, in tok, p.Input.GetHash(), AntInputSearch.GenerateStyles);
        };
        map[AntInputOtp.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntInputOtp.StyleKey, in tok, p.Input.GetHash(), AntInputOtp.GenerateStyles);
        };
        map[AntBarcodeScannerInput.StyleKey.ScopeId] = static (in ResolvedTheme t, StyleSheetCache c, in AntdComponentTokenPatches p) =>
        {
            var tok = InputToken.FromAlias(t.Alias, in p.Input);
            return c.GetOrCreate(in t, AntBarcodeScannerInput.StyleKey, in tok, p.Input.GetHash(), AntBarcodeScannerInput.GenerateStyles);
        };

        Interlocked.CompareExchange(ref s_scopeFactories, map, null);
        return s_scopeFactories;
    }

    public CursorKind? ResolveCursor(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var name = arena.GetDebugName(cur);
            if (string.Equals(name, "ant-splitter-bar", StringComparison.Ordinal))
            {
                var parent = arena.GetTopology(cur).Parent;
                var isVertical = !parent.IsNone && arena.IsAlive(parent) &&
                    arena.HasClassAtom(parent, CssAtomRegistry.Intern("ant-splitter-vertical"));
                return isVertical ? CursorKind.ResizeNS : CursorKind.ResizeEW;
            }
            if (name is not null && name.Contains("ant-otp", StringComparison.Ordinal) && arena.IsFocusable(cur)) return CursorKind.Text;
            cur = arena.GetTopology(cur).Parent;
        }
        return null;
    }
}
