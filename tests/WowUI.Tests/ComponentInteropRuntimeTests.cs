extern alias WowUiCompiler;

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Demo.Shared.Interop.Controls;
using WowUI.Demo.Shared.Interop.Localization;
using WowUI.Demo.Shared.Interop.Pages.Owner;
using WowUI.Demo.Shared.Interop.Services;
using WowUI.DevTools;
using WowUI.DevTools.Protocol;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Runtime end-to-end tests verifying C+D (<c>@component</c>), pure C# (<see cref="DeclarativeComponent"/>),
/// bidirectional <c>C# -&gt; .wowui -&gt; C#</c> interop, all 8 style × logic combinations, multi-source CSS cascade
/// and DevTools origin metadata, async re-entrancy/unmount cancellation safety, and <see cref="AntConfigProvider"/> isolation.
/// </summary>
public sealed class ComponentInteropRuntimeTests
{
    private static readonly string[] MatrixVariants =
    [
        "inline-here",
        "inline-back",
        "less-here",
        "less-back",
        "css-here",
        "css-back",
        "mix-here",
        "mix-back"
    ];

    // =========================================================================
    // 1. C+D mix-back OwnerPage (index.wowui + index.wowui.cs + fields.css + index.less)
    // =========================================================================

    [Fact]
    public void OwnerPage_MixBack_CascadesMultiSourceStylesTracksDevToolsOriginsPreventsDoubleSaveAndCancelsOnUnmount()
    {
        // Exported type comes from `@component OwnerPage(...)`, NOT filename `index`
        Assert.Equal("OwnerPage", typeof(OwnerPage).Name);
        Assert.Equal("WowUI.Demo.Shared.Interop.Pages.Owner.OwnerPage", typeof(OwnerPage).FullName);

        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        using var syncScope = UiAsyncRuntime.InstallSynchronizationContext(scheduler.CreateDispatcher());

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var styleCache = new StyleSheetCache();
        var lightTheme = ThemeEngine.Resolve();
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var activeTheme = lightTheme;

        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, RenderExecutionMode.SingleThreaded);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, styleCache, () => activeTheme);

        var gate = new DeterministicSaveGate();
        var unhandled = new List<Exception>();
        void OnUnhandled(Exception ex) => unhandled.Add(ex);
        UiAsyncRuntime.UnhandledException += OnUnhandled;

        try
        {
            using var page = new OwnerPage
            {
                T = OwnerText.ZhCN,
                SaveHandler = gate.HandleSaveAsync
            };
            page.Mount(arena, root);
            page.ApplyTheme(arena, in lightTheme, styleCache);

            // Inspect topology: PageShell (div.page) -> [div.toolbar(text, button), WowCard(header, body(input.note), footer)]
            var pageChildren = GetDirectChildren(arena, page.RootNode);
            Assert.Equal(2, pageChildren.Count);

            var toolbarChildren = GetDirectChildren(arena, pageChildren[0]);
            Assert.Equal(2, toolbarChildren.Count);
            var headerTextNode = toolbarChildren[0];
            var saveButtonNode = toolbarChildren[1];
            Assert.Equal(ElementTag.Text, arena.GetTag(headerTextNode));
            Assert.Equal(ElementTag.Button, arena.GetTag(saveButtonNode));

            var cardSections = GetDirectChildren(arena, pageChildren[1]);
            Assert.Equal(3, cardSections.Count);
            var descriptionTextNode = Assert.Single(GetDirectChildren(arena, cardSections[0]));
            var inputNode = Assert.Single(GetDirectChildren(arena, cardSections[1]));
            Assert.Equal(ElementTag.Input, arena.GetTag(inputNode));

            // Initial Chinese copy rendered through PageShell, button slot="extra", and WowCard
            Assert.Equal(OwnerText.ZhCN.MyPlugins, arena.GetText(headerTextNode));
            Assert.Equal(OwnerText.ZhCN.Description, arena.GetText(descriptionTextNode));
            Assert.Equal(OwnerText.ZhCN.Save, arena.GetText(saveButtonNode));
            Assert.Equal(ElementStateFlags.None, arena.GetState(saveButtonNode) & ElementStateFlags.Disabled);

            // 1. Multi-source CSS cascade on .note (fields.css -> index.less -> inline <style>)
            Assert.NotEqual(6f, lightTheme.Alias.BorderRadiusLG);
            var noteStyleLight = StyleResolver.GetComputedStyle(arena, inputNode);
            Assert.Equal(40f, noteStyleLight.Height);
            Assert.Equal(EdgeInsets.All(lightTheme.Alias.PaddingSM), noteStyleLight.Padding);
            Assert.Equal(lightTheme.Alias.ColorText.Packed, noteStyleLight.TextColorRgba);
            Assert.Equal(lightTheme.Alias.ColorBgContainer.Packed, noteStyleLight.BackgroundRgba);
            Assert.Equal(lightTheme.Alias.BorderRadiusLG, noteStyleLight.BorderRadius);
            Assert.Equal(OwnerPage.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, inputNode));

            // 2. StyleResolver.CollectMatchedRules + DevToolsAgent.CaptureFullSnapshot expose exact origins & overrides
            var matchedRules = new List<StyleRuleMatch>(4);
            StyleResolver.CollectMatchedRules(arena, inputNode, matchedRules);
            Assert.Equal(3, matchedRules.Count);
            Assert.Equal("fields.css", Path.GetFileName(matchedRules[0].Rule.SourceFile));
            Assert.Equal(1, matchedRules[0].Rule.SourceLine);
            Assert.True(matchedRules[0].IsScoped);
            Assert.Equal("index.less", Path.GetFileName(matchedRules[1].Rule.SourceFile));
            Assert.Equal(2, matchedRules[1].Rule.SourceLine);
            Assert.True(matchedRules[1].IsScoped);
            Assert.Equal("index.wowui", Path.GetFileName(matchedRules[2].Rule.SourceFile));
            Assert.Equal(23, matchedRules[2].Rule.SourceLine);
            Assert.True(matchedRules[2].IsScoped);

            var snapshot = devTools.CaptureFullSnapshot(root);
            var inputDto = FindElementDto(snapshot.RootElement, inputNode.RawValue);
            Assert.NotNull(inputDto);
            Assert.NotNull(inputDto!.MatchedRules);
            Assert.Equal(3, inputDto.MatchedRules!.Length);

            var fieldsRuleDto = inputDto.MatchedRules[0];
            var lessRuleDto = inputDto.MatchedRules[1];
            var inlineRuleDto = inputDto.MatchedRules[2];

            Assert.Equal("fields.css", Path.GetFileName(fieldsRuleDto.SourceFile));
            Assert.Equal(1, fieldsRuleDto.SourceLine);
            Assert.NotNull(fieldsRuleDto.OverriddenProperties);
            Assert.Contains("border-radius", fieldsRuleDto.OverriddenProperties!);

            Assert.Equal("index.less", Path.GetFileName(lessRuleDto.SourceFile));
            Assert.Equal(2, lessRuleDto.SourceLine);
            Assert.Null(lessRuleDto.OverriddenProperties);

            Assert.Equal("index.wowui", Path.GetFileName(inlineRuleDto.SourceFile));
            Assert.Equal(23, inlineRuleDto.SourceLine);
            Assert.Null(inlineRuleDto.OverriddenProperties);

            // 3. Type draft via EventKind.TextInput (bind:value={Txt.Value})
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputNode) { Text = "插件说明草稿 v1" });
            DrainScheduler(scheduler);
            Assert.Equal("插件说明草稿 v1", page.Txt.Value);
            Assert.Equal("插件说明草稿 v1", arena.GetText(inputNode));

            // 4. Click Save -> Saving=true, button disabled, label switches to Saving; duplicate click ignored!
            arena.DispatchEvent(saveButtonNode, EventKind.Click);
            DrainScheduler(scheduler);

            Assert.True(page.Saving.Value);
            Assert.True((arena.GetState(saveButtonNode) & ElementStateFlags.Disabled) != 0);
            Assert.Equal(OwnerText.ZhCN.Saving, arena.GetText(saveButtonNode));
            Assert.Equal(1, gate.CallCount);
            Assert.Equal("插件说明草稿 v1", gate.SubmittedTexts[0]);

            // Second click while save is in flight MUST NOT trigger a second save
            arena.DispatchEvent(saveButtonNode, EventKind.Click);
            DrainScheduler(scheduler);
            Assert.Equal(1, gate.CallCount);

            // 5. Switch language (ZhCN -> EnUS) AND theme (Light -> Dark) while draft text is entered
            page.T = OwnerText.EnUS;
            activeTheme = darkTheme;
            page.ApplyTheme(arena, in darkTheme, styleCache);
            DrainScheduler(scheduler);

            Assert.Equal(OwnerText.EnUS.MyPlugins, arena.GetText(headerTextNode));
            Assert.Equal(OwnerText.EnUS.Description, arena.GetText(descriptionTextNode));
            Assert.Equal(OwnerText.EnUS.Saving, arena.GetText(saveButtonNode));

            var noteStyleDark = StyleResolver.GetComputedStyle(arena, inputNode);
            Assert.Equal(darkTheme.Alias.ColorText.Packed, noteStyleDark.TextColorRgba);
            Assert.Equal(darkTheme.Alias.ColorBgContainer.Packed, noteStyleDark.BackgroundRgba);
            Assert.Equal(darkTheme.Alias.BorderRadiusLG, noteStyleDark.BorderRadius);
            Assert.Equal(40f, noteStyleDark.Height);

            // Input NodeId and draft text MUST remain intact without remounting!
            var inputAfterSwitch = Assert.Single(GetDirectChildren(arena, cardSections[1]));
            Assert.Equal(inputNode, inputAfterSwitch);
            Assert.True(arena.IsAlive(inputNode));
            Assert.Equal("插件说明草稿 v1", page.Txt.Value);
            Assert.Equal("插件说明草稿 v1", arena.GetText(inputNode));

            // 6. Complete save #1 -> Saving resets to false, button re-enables with English "Save"
            gate.Complete(0);
            DrainScheduler(scheduler);

            Assert.False(page.Saving.Value);
            Assert.Equal(ElementStateFlags.None, arena.GetState(saveButtonNode) & ElementStateFlags.Disabled);
            Assert.Equal(OwnerText.EnUS.Save, arena.GetText(saveButtonNode));

            // 7. Start save #2 and Unmount(arena) while in flight -> UnmountToken canceled, Saving NOT written back, 0 leaks
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputNode) { Text = "Draft v2 before unmount" });
            DrainScheduler(scheduler);

            arena.DispatchEvent(saveButtonNode, EventKind.Click);
            DrainScheduler(scheduler);
            Assert.Equal(2, gate.CallCount);
            Assert.Equal("Draft v2 before unmount", gate.SubmittedTexts[1]);
            Assert.True(page.Saving.Value);
            var inFlightToken = gate.LastToken;
            Assert.False(inFlightToken.IsCancellationRequested);

            page.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.True(inFlightToken.IsCancellationRequested);
            Assert.True(page.Saving.Value); // finally guarded by !ct.IsCancellationRequested -> no post-unmount writeback
            Assert.Empty(unhandled);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
            Assert.Equal(0, page.Txt.SubscriberCount);
            Assert.Equal(0, page.Saving.SubscriberCount);
        }
        finally
        {
            UiAsyncRuntime.UnhandledException -= OnUnhandled;
            gate.DisposeRegistrations();
        }
    }

    // =========================================================================
    // 2. Pure C# PureOwnerPage (Proposal §4)
    // =========================================================================

    [Fact]
    public void PureOwnerPage_EditSavePreventDoubleSubmitSwitchLocaleAndThemeAndCancelOnUnmount_LeavesZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        using var syncScope = UiAsyncRuntime.InstallSynchronizationContext(scheduler.CreateDispatcher());

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var styleCache = new StyleSheetCache();
        var lightTheme = ThemeEngine.Resolve();
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });

        var gate = new DeterministicSaveGate();
        var unhandled = new List<Exception>();
        void OnUnhandled(Exception ex) => unhandled.Add(ex);
        UiAsyncRuntime.UnhandledException += OnUnhandled;

        try
        {
            using var page = new PureOwnerPage
            {
                T = OwnerText.ZhCN,
                SaveHandler = gate.HandleSaveAsync
            };
            page.Mount(arena, root);
            page.ApplyTheme(arena, in lightTheme, styleCache);

            // Topology: div.page -> [div.toolbar(text, button), div.card(text, input.note)]
            var pageChildren = GetDirectChildren(arena, page.RootNode);
            Assert.Equal(2, pageChildren.Count);

            var toolbarChildren = GetDirectChildren(arena, pageChildren[0]);
            var headerTextNode = toolbarChildren[0];
            var saveButtonNode = toolbarChildren[1];

            var cardChildren = GetDirectChildren(arena, pageChildren[1]);
            var descriptionTextNode = cardChildren[0];
            var inputNode = cardChildren[1];

            Assert.Equal(ElementTag.Input, arena.GetTag(inputNode));
            Assert.Equal(OwnerText.ZhCN.MyPlugins, arena.GetText(headerTextNode));
            Assert.Equal(OwnerText.ZhCN.Description, arena.GetText(descriptionTextNode));
            Assert.Equal(OwnerText.ZhCN.Save, arena.GetText(saveButtonNode));

            // Verify pure C# BuildStyles matches AliasToken on .note and .card
            var noteStyleLight = StyleResolver.GetComputedStyle(arena, inputNode);
            Assert.Equal(40f, noteStyleLight.Height);
            Assert.Equal(EdgeInsets.All(lightTheme.Alias.PaddingSM), noteStyleLight.Padding);
            Assert.Equal(lightTheme.Alias.ColorText.Packed, noteStyleLight.TextColorRgba);
            Assert.Equal(lightTheme.Alias.ColorBgContainer.Packed, noteStyleLight.BackgroundRgba);
            Assert.Equal(lightTheme.Alias.BorderRadiusLG, noteStyleLight.BorderRadius);

            // Type draft text
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputNode) { Text = "Pure C# draft" });
            DrainScheduler(scheduler);
            Assert.Equal("Pure C# draft", page.Txt.Value);
            Assert.Equal("Pure C# draft", arena.GetText(inputNode));

            // Click Save -> disabled + Saving label; duplicate click ignored
            arena.DispatchEvent(saveButtonNode, EventKind.Click);
            DrainScheduler(scheduler);

            Assert.True(page.Saving.Value);
            Assert.True((arena.GetState(saveButtonNode) & ElementStateFlags.Disabled) != 0);
            Assert.Equal(OwnerText.ZhCN.Saving, arena.GetText(saveButtonNode));
            Assert.Equal(1, gate.CallCount);

            arena.DispatchEvent(saveButtonNode, EventKind.Click);
            DrainScheduler(scheduler);
            Assert.Equal(1, gate.CallCount);

            // Switch locale + theme while preserving input NodeId & draft text
            page.T = OwnerText.EnUS;
            page.ApplyTheme(arena, in darkTheme, styleCache);
            DrainScheduler(scheduler);

            Assert.Equal(OwnerText.EnUS.MyPlugins, arena.GetText(headerTextNode));
            Assert.Equal(OwnerText.EnUS.Description, arena.GetText(descriptionTextNode));
            Assert.Equal(OwnerText.EnUS.Saving, arena.GetText(saveButtonNode));

            var noteStyleDark = StyleResolver.GetComputedStyle(arena, inputNode);
            Assert.Equal(darkTheme.Alias.ColorText.Packed, noteStyleDark.TextColorRgba);
            Assert.Equal(darkTheme.Alias.ColorBgContainer.Packed, noteStyleDark.BackgroundRgba);
            Assert.Equal(inputNode, GetDirectChildren(arena, pageChildren[1])[1]);
            Assert.Equal("Pure C# draft", page.Txt.Value);
            Assert.Equal("Pure C# draft", arena.GetText(inputNode));

            // Complete save #1 -> re-enables button
            gate.Complete(0);
            DrainScheduler(scheduler);

            Assert.False(page.Saving.Value);
            Assert.Equal(ElementStateFlags.None, arena.GetState(saveButtonNode) & ElementStateFlags.Disabled);
            Assert.Equal(OwnerText.EnUS.Save, arena.GetText(saveButtonNode));

            // Start save #2 and unmount while in flight -> cancels UnmountToken, no writeback, zero leaks
            arena.DispatchEvent(saveButtonNode, EventKind.Click);
            DrainScheduler(scheduler);
            Assert.Equal(2, gate.CallCount);
            var inFlightToken = gate.LastToken;
            Assert.True(page.Saving.Value);

            page.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.True(inFlightToken.IsCancellationRequested);
            Assert.True(page.Saving.Value);
            Assert.Empty(unhandled);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
            Assert.Equal(0, page.Txt.SubscriberCount);
            Assert.Equal(0, page.Saving.SubscriberCount);
            Assert.Equal(0, page.CopySubscriberCount);
        }
        finally
        {
            UiAsyncRuntime.UnhandledException -= OnUnhandled;
            gate.DisposeRegistrations();
        }
    }

    // =========================================================================
    // 3. Bidirectional MixedOwnerPage: C# -> EditorCard.wowui -> SaveButton.cs (Proposal §5)
    // =========================================================================

    [Fact]
    public void MixedOwnerPage_BidirectionalInterop_PreservesScopesSlotsAsyncSaveReentrancyLocaleAndZeroLeakUnmount()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        using var syncScope = UiAsyncRuntime.InstallSynchronizationContext(scheduler.CreateDispatcher());

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var styleCache = new StyleSheetCache();
        var lightTheme = ThemeEngine.Resolve();
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });

        var gate = new DeterministicSaveGate();
        var unhandled = new List<Exception>();
        void OnUnhandled(Exception ex) => unhandled.Add(ex);
        UiAsyncRuntime.UnhandledException += OnUnhandled;

        try
        {
            using var page = new MixedOwnerPage
            {
                T = OwnerText.ZhCN,
                SaveHandler = gate.HandleSaveAsync
            };
            page.Mount(arena, root);
            page.ApplyTheme(arena, in lightTheme, styleCache);

            var editorCard = page.EditorCardRef;
            Assert.NotNull(editorCard);
            var saveButton = Assert.IsType<SaveButton>(Assert.Single(editorCard!.MountedChildren));

            // Topology: EditorCard(div.page) -> [div.toolbar(slot title -> text, SaveButton(text)), div.card(slot -> text, input.note)]
            var pageChildren = GetDirectChildren(arena, page.RootNode);
            Assert.Equal(2, pageChildren.Count);

            var toolbarNode = pageChildren[0];
            var cardNode = pageChildren[1];

            var toolbarChildren = GetDirectChildren(arena, toolbarNode);
            Assert.Equal(2, toolbarChildren.Count);
            var titleSlotTextNode = toolbarChildren[0];
            Assert.Equal(saveButton.RootNode, toolbarChildren[1]);

            var saveButtonTextNode = Assert.Single(GetDirectChildren(arena, saveButton.RootNode));

            var cardChildren = GetDirectChildren(arena, cardNode);
            Assert.Equal(2, cardChildren.Count);
            var descriptionTextNode = cardChildren[0];
            var inputNode = cardChildren[1];
            Assert.Equal(ElementTag.Input, arena.GetTag(inputNode));

            // 1. Verify lexical style scope isolation across C# -> .wowui boundary
            Assert.NotEqual(page.StyleKey.ScopeId, EditorCard.StyleKey.ScopeId);
            Assert.Equal(page.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, inputNode));
            Assert.Equal(EditorCard.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, cardNode));
            Assert.Equal(EditorCard.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, toolbarNode));
            Assert.Equal(EditorCard.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, page.RootNode));

            var cardStyleLight = StyleResolver.GetComputedStyle(arena, cardNode);
            Assert.Equal(EdgeInsets.All(lightTheme.Alias.PaddingMD), cardStyleLight.Padding);
            Assert.Equal(lightTheme.Alias.ColorBgContainer.Packed, cardStyleLight.BackgroundRgba);
            Assert.Equal(lightTheme.Alias.BorderRadiusLG, cardStyleLight.BorderRadius);

            var noteStyleLight = StyleResolver.GetComputedStyle(arena, inputNode);
            Assert.Equal(40f, noteStyleLight.Height);
            Assert.Equal(EdgeInsets.All(lightTheme.Alias.PaddingSM), noteStyleLight.Padding);
            Assert.Equal(lightTheme.Alias.ColorText.Packed, noteStyleLight.TextColorRgba);
            Assert.Equal(lightTheme.Alias.ColorBgContainer.Packed, noteStyleLight.BackgroundRgba);
            Assert.Equal(lightTheme.Alias.BorderRadiusLG, noteStyleLight.BorderRadius);

            // 2. Verify named slot="title", default slot, and SaveButton's Ui.Slot() projection
            Assert.Equal(OwnerText.ZhCN.MyPlugins, arena.GetText(titleSlotTextNode));
            Assert.Equal(OwnerText.ZhCN.Description, arena.GetText(descriptionTextNode));
            Assert.Equal(OwnerText.ZhCN.Save, arena.GetText(saveButtonTextNode));
            Assert.False(saveButton.Busy);
            Assert.Equal(ElementStateFlags.None, arena.GetState(saveButton.RootNode) & ElementStateFlags.Disabled);

            // 3. Type draft text via EventKind.TextInput
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputNode) { Text = "双向互操作草稿" });
            DrainScheduler(scheduler);
            Assert.Equal("双向互操作草稿", page.Txt.Value);
            Assert.Equal("双向互操作草稿", arena.GetText(inputNode));

            // 4. Click SaveButton -> flows SaveButton.Click -> EditorCard.OnSave -> MixedOwnerPage.SaveTxtAsync
            arena.DispatchEvent(saveButton.RootNode, EventKind.Click);
            DrainScheduler(scheduler);

            Assert.Equal(1, gate.CallCount);
            Assert.Equal("双向互操作草稿", gate.SubmittedTexts[0]);
            Assert.True(page.Saving.Value);
            Assert.True(saveButton.Busy);
            Assert.True((arena.GetState(saveButton.RootNode) & ElementStateFlags.Disabled) != 0);
            Assert.Equal(OwnerText.ZhCN.Saving, arena.GetText(saveButtonTextNode));

            // Duplicate click while busy MUST be ignored
            arena.DispatchEvent(saveButton.RootNode, EventKind.Click);
            DrainScheduler(scheduler);
            Assert.Equal(1, gate.CallCount);

            // 5. Switch locale ZhCN -> EnUS and theme Light -> Dark -> input NodeId & text preserved!
            page.T = OwnerText.EnUS;
            page.ApplyTheme(arena, in darkTheme, styleCache);
            DrainScheduler(scheduler);

            Assert.Equal(OwnerText.EnUS.MyPlugins, arena.GetText(titleSlotTextNode));
            Assert.Equal(OwnerText.EnUS.Description, arena.GetText(descriptionTextNode));
            Assert.Equal(OwnerText.EnUS.Saving, arena.GetText(saveButtonTextNode));

            Assert.Equal(darkTheme.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(arena, cardNode).BackgroundRgba);
            Assert.Equal(darkTheme.Alias.ColorText.Packed, StyleResolver.GetComputedStyle(arena, inputNode).TextColorRgba);
            Assert.Equal(inputNode, GetDirectChildren(arena, cardNode)[1]);
            Assert.Equal("双向互操作草稿", page.Txt.Value);
            Assert.Equal("双向互操作草稿", arena.GetText(inputNode));

            // 6. Complete save #1 -> Saving=false, SaveButton.Busy=false, button re-enabled
            gate.Complete(0);
            DrainScheduler(scheduler);

            Assert.False(page.Saving.Value);
            Assert.False(saveButton.Busy);
            Assert.Equal(ElementStateFlags.None, arena.GetState(saveButton.RootNode) & ElementStateFlags.Disabled);
            Assert.Equal(OwnerText.EnUS.Save, arena.GetText(saveButtonTextNode));

            // 7. Start save #2 and Unmount(arena) during save -> cancels UnmountToken and cleans up 100%
            arena.DispatchEvent(saveButton.RootNode, EventKind.Click);
            DrainScheduler(scheduler);
            Assert.Equal(2, gate.CallCount);
            var inFlightToken = gate.LastToken;
            Assert.True(page.Saving.Value);
            Assert.True(saveButton.Busy);

            page.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.True(inFlightToken.IsCancellationRequested);
            Assert.True(page.Saving.Value);
            Assert.Null(page.EditorCardRef);
            Assert.Equal(NodeId.None, editorCard.RootNode);
            Assert.Equal(NodeId.None, saveButton.RootNode);
            Assert.Empty(unhandled);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
            Assert.Equal(0, page.Txt.SubscriberCount);
            Assert.Equal(0, page.Saving.SubscriberCount);
            Assert.Equal(0, page.CopySubscriberCount);
            Assert.Equal(0, saveButton.BusySubscriberCount);
        }
        finally
        {
            UiAsyncRuntime.UnhandledException -= OnUnhandled;
            gate.DisposeRegistrations();
        }
    }

    // =========================================================================
    // 4. All 8 C+D Style x Logic Combinations (Proposal §3)
    // =========================================================================

    [Fact]
    public void AllEightStyleByLogicCombinations_CompileZeroWarningsEmitIdenticalPublicContractAndCascadeIdenticalStyles()
    {
        var metadataRefs = GetCoreMetadataReferences();
        var lightTheme = ThemeEngine.Resolve();
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var optionsProvider = new DictionaryAnalyzerConfigOptionsProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.ProjectDir"] = "/MatrixProject"
        });

        string? baselineContract = null;

        for (var i = 0; i < MatrixVariants.Length; i++)
        {
            var variant = MatrixVariants[i];
            var (styleKind, isCodeBehind) = SplitVariant(variant);
            var variantNs = $"InteropMatrix.V{i}_{variant.Replace("-", "_", StringComparison.Ordinal)}";
            var pageShellPath = "/MatrixProject/Pages/Owner/Components/PageShell.wowui";
            var indexPath = "/MatrixProject/Pages/Owner/index.wowui";
            var fieldsCssPath = "/MatrixProject/Styles/fields.css";
            var indexLessPath = "/MatrixProject/Pages/Owner/index.less";
            var indexCssPath = "/MatrixProject/Pages/Owner/index.css";

            var pageShellSource =
                $"@namespace {variantNs}.Components;\n\n" +
                "@component PageShell(string Title = \"\") {\n" +
                "  return (\n" +
                "    <div class=\"page\">\n" +
                "      <div class=\"toolbar\">\n" +
                "        <text>{Title}</text>\n" +
                "        <slot name=\"extra\" />\n" +
                "      </div>\n" +
                "      <slot />\n" +
                "    </div>\n" +
                "  );\n" +
                "}\n";

            var indexSource = BuildMatrixIndexWowui(variantNs, styleKind, isCodeBehind);

            var additionalFiles = new List<AdditionalText>(4)
            {
                new InMemoryAdditionalText(pageShellPath, pageShellSource),
                new InMemoryAdditionalText(indexPath, indexSource)
            };
            var resolverEntries = new List<(string Path, string Text)>(4)
            {
                (pageShellPath, pageShellSource),
                (indexPath, indexSource)
            };

            if (string.Equals(styleKind, "css", StringComparison.Ordinal))
            {
                const string fullCss =
                    ".note {\n" +
                    "  height: 40px;\n" +
                    "  padding: {token.PaddingSM};\n" +
                    "  color: {token.ColorText};\n" +
                    "  background: {token.ColorBgContainer};\n" +
                    "  border-radius: {token.BorderRadiusLG};\n" +
                    "}\n";
                additionalFiles.Add(new InMemoryAdditionalText(indexCssPath, fullCss));
                resolverEntries.Add((indexCssPath, fullCss));
            }
            else if (string.Equals(styleKind, "less", StringComparison.Ordinal))
            {
                const string fullLess =
                    "@pad: {token.PaddingSM};\n" +
                    ".note {\n" +
                    "  height: 40px;\n" +
                    "  padding: @pad;\n" +
                    "  color: {token.ColorText};\n" +
                    "  background: {token.ColorBgContainer};\n" +
                    "  border-radius: {token.BorderRadiusLG};\n" +
                    "}\n";
                additionalFiles.Add(new InMemoryAdditionalText(indexLessPath, fullLess));
                resolverEntries.Add((indexLessPath, fullLess));
            }
            else if (string.Equals(styleKind, "mix", StringComparison.Ordinal))
            {
                const string sharedCss =
                    ".note {\n" +
                    "  height: 40px;\n" +
                    "  border-radius: 6px;\n" +
                    "}\n";
                const string pageLess =
                    "@pad: {token.PaddingSM};\n" +
                    ".note {\n" +
                    "  padding: @pad;\n" +
                    "  color: {token.ColorText};\n" +
                    "  background: {token.ColorBgContainer};\n" +
                    "}\n";
                additionalFiles.Add(new InMemoryAdditionalText(fieldsCssPath, sharedCss));
                additionalFiles.Add(new InMemoryAdditionalText(indexLessPath, pageLess));
                resolverEntries.Add((fieldsCssPath, sharedCss));
                resolverEntries.Add((indexLessPath, pageLess));
            }

            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            var syntaxTrees = new List<SyntaxTree>(1);
            if (isCodeBehind)
            {
                var codeBehindSource =
                    "using System;\n" +
                    "using System.Threading.Tasks;\n" +
                    "using WowUI.Demo.Shared.Interop.Services;\n" +
                    "using WowUI.Reactive;\n\n" +
                    $"namespace {variantNs};\n\n" +
                    "public partial class OwnerPage\n" +
                    "{\n" +
                    "    public Signal<string> Txt { get; } = new(\"\");\n" +
                    "    public Signal<bool> Saving { get; } = new(false);\n\n" +
                    "    private async Task SaveTxtAsync()\n" +
                    "    {\n" +
                    "        if (Saving.Value) return;\n" +
                    "        var ct = UnmountToken;\n" +
                    "        Saving.Value = true;\n" +
                    "        try { await Drafts.SaveAsync(Txt.Value, ct); }\n" +
                    "        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }\n" +
                    "        finally { if (!ct.IsCancellationRequested) Saving.Value = false; }\n" +
                    "    }\n" +
                    "}\n";
                syntaxTrees.Add(CSharpSyntaxTree.ParseText(codeBehindSource, parseOpts, path: "/MatrixProject/Pages/Owner/index.wowui.cs"));
            }

            var compilation = CSharpCompilation.Create(
                assemblyName: $"InteropMatrix_{i}",
                syntaxTrees: syntaxTrees,
                references: metadataRefs,
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable));

            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                generators: [new WowUiSourceGenerator().AsSourceGenerator()],
                additionalTexts: additionalFiles,
                parseOptions: parseOpts,
                optionsProvider: optionsProvider);

            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out var genDiags);
            Assert.True(
                genDiags.Length == 0,
                $"Variant '{variant}' produced generator diagnostics:\n{string.Join("\n", genDiags.Select(static d => d.ToString()))}");

            using var peStream = new MemoryStream();
            var emitResult = updatedCompilation.Emit(peStream);
            var warningsOrErrors = emitResult.Diagnostics
                .Where(static d => d.Severity >= DiagnosticSeverity.Warning)
                .Select(static d => d.ToString())
                .ToArray();
            Assert.True(
                emitResult.Success && warningsOrErrors.Length == 0,
                $"Variant '{variant}' failed compilation or produced warnings:\n{string.Join("\n", warningsOrErrors)}");

            // 1. Verify exported type is OwnerPage (NOT index) with identical public contract across all 8 variants
            Assert.Null(updatedCompilation.GetTypeByMetadataName($"{variantNs}.index"));
            var ownerSymbol = updatedCompilation.GetTypeByMetadataName($"{variantNs}.OwnerPage");
            Assert.NotNull(ownerSymbol);

            var contract = FormatPublicContract(ownerSymbol!);
            Assert.Contains("class OwnerPage : WowUI.Core.WowComponent", contract, StringComparison.Ordinal);
            Assert.Contains("prop WowUI.Demo.Shared.Interop.Localization.OwnerText T {get;set;}", contract, StringComparison.Ordinal);
            Assert.Contains("field static readonly WowUI.Style.ComponentStyleKey StyleKey", contract, StringComparison.Ordinal);
            Assert.Contains("method static WowUI.Style.ResolvedStyleSheet GenerateStyles(in WowUI.Style.AliasToken token)", contract, StringComparison.Ordinal);
            Assert.Contains("method void ApplyTheme(WowUI.Core.NodeArena arena, in WowUI.Style.ResolvedTheme theme, WowUI.Style.StyleSheetCache cache)", contract, StringComparison.Ordinal);
            if (baselineContract is null)
            {
                baselineContract = contract;
            }
            else
            {
                Assert.Equal(baselineContract, contract);
            }

            // 2. Verify emitted GenerateStyles source contains every expected cascaded rule
            var runResult = driver.GetRunResult().Results[0];
            var ownerGenerated = runResult.GeneratedSources
                .Single(s => s.HintName.Contains(".OwnerPage_", StringComparison.Ordinal))
                .SourceText.ToString();

            var normalizedGenerated = string.Join(
                " ",
                ownerGenerated
                    .Split('\n')
                    .Where(static line => !line.TrimStart().StartsWith("#line", StringComparison.Ordinal))
                    .Select(static line => line.Trim()));

            Assert.Contains(".Height(40f)", normalizedGenerated, StringComparison.Ordinal);
            Assert.Contains(".Padding( token.PaddingSM )", normalizedGenerated, StringComparison.Ordinal);
            Assert.Contains(".Color( token.ColorText )", normalizedGenerated, StringComparison.Ordinal);
            Assert.Contains(".Background( token.ColorBgContainer )", normalizedGenerated, StringComparison.Ordinal);
            Assert.Contains(".BorderRadius( token.BorderRadiusLG )", normalizedGenerated, StringComparison.Ordinal);
            if (string.Equals(styleKind, "mix", StringComparison.Ordinal))
            {
                Assert.Contains("fields.css", ownerGenerated, StringComparison.Ordinal);
                Assert.Contains("index.less", ownerGenerated, StringComparison.Ordinal);
                Assert.Contains("index.wowui", ownerGenerated, StringComparison.Ordinal);
            }

            // 3. Evaluate merged stylesheet rules at runtime (reflection-free) and verify exact ComputedStyle cascade
            var resolver = new InMemoryExternalFileResolver("/MatrixProject", resolverEntries.ToArray());
            var scopeId = ComponentStyleKey.Register($"{variantNs}.OwnerPage").ScopeId;

            AssertEvaluatedNoteStyle(indexPath, indexSource, scopeId, in lightTheme, resolver, variant);
            AssertEvaluatedNoteStyle(indexPath, indexSource, scopeId, in darkTheme, resolver, variant);
        }
    }

    // =========================================================================
    // 5. AntConfigProvider + C+D OwnerPage Locale/Direction/Theme Isolation
    // =========================================================================

    [Fact]
    public void AntConfigProvider_WithOwnerPage_UpdatesThemeLocaleAndDirectionPreservingDraftAndIsolatesSiblingProviders()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var lightConfig = new ThemeConfig();
        var darkConfig = new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        };
        var siblingLightConfig = new ThemeConfig
        {
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#13C2C2") }
        };

        var ownerA = new OwnerPage { T = OwnerText.ZhCN };
        using var providerA = new AntConfigProvider
        {
            Theme = lightConfig,
            Locale = AntLocale.ZhCN,
            Direction = AntDirection.Ltr,
            ComponentSize = AntControlSize.Middle,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
            {
                ctx.MountChild(ownerA, parent, ref disposables, insertBefore);
            }
        };
        providerA.Mount(arena, root);

        var initialThemeA = providerA.ActiveProvider.Theme.Value;
        ownerA.ApplyTheme(arena, in initialThemeA, providerA.ActiveProvider.StyleCache);
        DrainScheduler(scheduler);

        var inputA = FindFirstDescendant(arena, ownerA.RootNode, ElementTag.Input, "note");
        var headerTextA = GetDirectChildren(arena, GetDirectChildren(arena, ownerA.RootNode)[0])[0];
        Assert.False(inputA.IsNone);

        // Enter draft text before switching theme / locale / direction
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputA) { Text = "RTL & Dark draft A" });
        DrainScheduler(scheduler);

        Assert.Equal("ltr", StyleResolver.GetDataAttribute(arena, providerA.RootNode, "data-dir"));
        Assert.Equal(AntLocale.ZhCN, AntConfigContext.GetLocale(arena, inputA));
        Assert.Equal(AntDirection.Ltr, AntConfigContext.TryGetForNode(arena, inputA)!.Direction);
        Assert.Equal(initialThemeA.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(arena, inputA).BackgroundRgba);

        // Switch providerA Theme (Light -> Dark), Locale (ZhCN -> EnUS), Direction (Ltr -> Rtl)
        providerA.UpdateTheme(darkConfig);
        providerA.Locale = AntLocale.EnUS;
        providerA.Direction = AntDirection.Rtl;
        ownerA.T = OwnerText.EnUS;
        var darkThemeA = providerA.ActiveProvider.Theme.Value;
        ownerA.ApplyTheme(arena, in darkThemeA, providerA.ActiveProvider.StyleCache);
        DrainScheduler(scheduler);

        Assert.Equal("rtl", StyleResolver.GetDataAttribute(arena, providerA.RootNode, "data-dir"));
        var ctxA = AntConfigContext.TryGetForNode(arena, inputA);
        Assert.NotNull(ctxA);
        Assert.Equal(AntDirection.Rtl, ctxA!.Direction);
        Assert.Equal(AntLocale.EnUS, ctxA.Locale);
        Assert.True(ctxA.Provider.Theme.Value.Alias.Map.IsDark);

        // Input NodeId and draft text MUST survive Theme + Locale + Direction switch untouched!
        Assert.Equal(inputA, FindFirstDescendant(arena, ownerA.RootNode, ElementTag.Input, "note"));
        Assert.True(arena.IsAlive(inputA));
        Assert.Equal("RTL & Dark draft A", ownerA.Txt.Value);
        Assert.Equal("RTL & Dark draft A", arena.GetText(inputA));
        Assert.Equal(OwnerText.EnUS.MyPlugins, arena.GetText(headerTextA));
        Assert.Equal(darkThemeA.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(arena, inputA).BackgroundRgba);
        Assert.Equal(darkThemeA.Alias.ColorText.Packed, StyleResolver.GetComputedStyle(arena, inputA).TextColorRgba);

        // Mount a second sibling AntConfigProvider with Light theme + ZhCN + Ltr -> MUST NOT pollute providerA!
        var ownerB = new OwnerPage { T = OwnerText.ZhCN };
        using var providerB = new AntConfigProvider
        {
            Theme = siblingLightConfig,
            Locale = AntLocale.ZhCN,
            Direction = AntDirection.Ltr,
            ComponentSize = AntControlSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
            {
                ctx.MountChild(ownerB, parent, ref disposables, insertBefore);
            }
        };
        providerB.Mount(arena, root);
        var themeB = providerB.ActiveProvider.Theme.Value;
        ownerB.ApplyTheme(arena, in themeB, providerB.ActiveProvider.StyleCache);
        DrainScheduler(scheduler);

        var inputB = FindFirstDescendant(arena, ownerB.RootNode, ElementTag.Input, "note");
        Assert.False(inputB.IsNone);
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputB) { Text = "Sibling draft B" });
        DrainScheduler(scheduler);

        // Mutate sibling providerB further and verify providerA remains completely isolated
        providerB.ComponentSize = AntControlSize.Large;
        providerB.UpdateTheme(new ThemeConfig { Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#52C41A") } });
        DrainScheduler(scheduler);

        var ctxAAfter = AntConfigContext.TryGetForNode(arena, inputA);
        var ctxBAfter = AntConfigContext.TryGetForNode(arena, inputB);
        Assert.NotNull(ctxAAfter);
        Assert.NotNull(ctxBAfter);
        Assert.NotSame(ctxAAfter, ctxBAfter);

        Assert.Equal("rtl", StyleResolver.GetDataAttribute(arena, providerA.RootNode, "data-dir"));
        Assert.Equal(AntDirection.Rtl, ctxAAfter!.Direction);
        Assert.Equal(AntLocale.EnUS, ctxAAfter.Locale);
        Assert.Equal(AntControlSize.Middle, ctxAAfter.ComponentSize);
        Assert.True(ctxAAfter.Provider.Theme.Value.Alias.Map.IsDark);
        Assert.Equal("RTL & Dark draft A", ownerA.Txt.Value);
        Assert.Equal(OwnerText.EnUS.MyPlugins, arena.GetText(headerTextA));

        Assert.Equal("ltr", StyleResolver.GetDataAttribute(arena, providerB.RootNode, "data-dir"));
        Assert.Equal(AntDirection.Ltr, ctxBAfter!.Direction);
        Assert.Equal(AntLocale.ZhCN, ctxBAfter.Locale);
        Assert.Equal(AntControlSize.Large, ctxBAfter.ComponentSize);
        Assert.False(ctxBAfter.Provider.Theme.Value.Alias.Map.IsDark);
        Assert.Equal("Sibling draft B", ownerB.Txt.Value);

        // Clean teardown of both providers leaves zero leaks
        providerB.Unmount(arena);
        providerA.Unmount(arena);
        DrainScheduler(scheduler);

        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, ownerA.Txt.SubscriberCount);
        Assert.Equal(0, ownerA.Saving.SubscriberCount);
        Assert.Equal(0, ownerB.Txt.SubscriberCount);
        Assert.Equal(0, ownerB.Saving.SubscriberCount);
        Assert.Null(AntConfigContext.TryGetCurrent(arena));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static List<NodeId> GetDirectChildren(NodeArena arena, NodeId parent)
    {
        var list = new List<NodeId>(4);
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            list.Add(child);
            child = arena.GetTopology(child).NextSibling;
        }
        return list;
    }

    private static NodeId FindFirstDescendant(NodeArena arena, NodeId root, ElementTag tag, string? requiredClass = null)
    {
        if (root.IsNone || !arena.IsAlive(root))
        {
            return NodeId.None;
        }

        var requiredAtom = string.IsNullOrEmpty(requiredClass) ? (ushort)0 : CssAtomRegistry.Intern(requiredClass);
        return FindFirstDescendantCore(arena, root, tag, requiredAtom);
    }

    private static NodeId FindFirstDescendantCore(NodeArena arena, NodeId current, ElementTag tag, ushort requiredAtom)
    {
        if (arena.GetTag(current) == tag &&
            (requiredAtom == 0 || arena.GetClassAtoms(current).Contains(requiredAtom)))
        {
            return current;
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstDescendantCore(arena, child, tag, requiredAtom);
            if (!found.IsNone)
            {
                return found;
            }
            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }

    private static ElementNodeDto? FindElementDto(ElementNodeDto? node, uint nodeId)
    {
        if (node is null)
        {
            return null;
        }

        if (node.NodeId == nodeId)
        {
            return node;
        }

        for (var i = 0; i < node.Children.Length; i++)
        {
            var found = FindElementDto(node.Children[i], nodeId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static void DrainScheduler(ReactiveScheduler scheduler)
    {
        for (var i = 0; i < 16; i++)
        {
            scheduler.FlushFrame();
            if (!scheduler.HasPendingFrameActions)
            {
                break;
            }
        }
    }

    private static (string StyleKind, bool IsCodeBehind) SplitVariant(string variant)
    {
        var dash = variant.IndexOf('-', StringComparison.Ordinal);
        var styleKind = variant.Substring(0, dash);
        var logicKind = variant.Substring(dash + 1);
        return (styleKind, string.Equals(logicKind, "back", StringComparison.Ordinal));
    }

    private static string BuildMatrixIndexWowui(string variantNs, string styleKind, bool isCodeBehind)
    {
        var sb = new StringBuilder(1024);
        sb.Append("@namespace ").Append(variantNs).Append(";\n");
        if (!isCodeBehind)
        {
            sb.Append("@using System.Threading.Tasks;\n");
        }
        sb.Append("@using WowUI.Demo.Shared;\n");
        sb.Append("@using WowUI.Demo.Shared.Interop.Localization;\n");
        if (!isCodeBehind)
        {
            sb.Append("@using WowUI.Demo.Shared.Interop.Services;\n");
        }
        sb.Append("@import \"./Components/PageShell.wowui\";\n");

        if (string.Equals(styleKind, "css", StringComparison.Ordinal))
        {
            sb.Append("@import \"./index.css\";\n");
        }
        else if (string.Equals(styleKind, "less", StringComparison.Ordinal))
        {
            sb.Append("@import \"./index.less\";\n");
        }
        else if (string.Equals(styleKind, "mix", StringComparison.Ordinal))
        {
            sb.Append("@import \"../../Styles/fields.css\";\n");
            sb.Append("@import \"./index.less\";\n");
        }

        sb.Append('\n');
        sb.Append("@component OwnerPage(OwnerText T = OwnerText.ZhCN) {\n");
        if (!isCodeBehind)
        {
            sb.Append("  public Signal<string> Txt { get; } = new(\"\");\n");
            sb.Append("  public Signal<bool> Saving { get; } = new(false);\n\n");
            sb.Append("  private async Task SaveTxtAsync() {\n");
            sb.Append("    if (Saving.Value) return;\n");
            sb.Append("    var ct = UnmountToken;\n");
            sb.Append("    Saving.Value = true;\n");
            sb.Append("    try { await Drafts.SaveAsync(Txt.Value, ct); }\n");
            sb.Append("    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }\n");
            sb.Append("    finally { if (!ct.IsCancellationRequested) Saving.Value = false; }\n");
            sb.Append("  }\n\n");
        }

        sb.Append("  return (\n");
        sb.Append("    <PageShell Title={T.MyPlugins}>\n");
        sb.Append("      <button slot=\"extra\" onClick={SaveTxtAsync}\n");
        sb.Append("              state:disabled={Saving.Value}>\n");
        sb.Append("        {Saving.Value ? T.Saving : T.Save}\n");
        sb.Append("      </button>\n");
        sb.Append("      <WowCard Title={T.Description}>\n");
        sb.Append("        <input class=\"note\" bind:value={Txt.Value} />\n");
        sb.Append("      </WowCard>\n");
        sb.Append("    </PageShell>\n");
        sb.Append("  );\n");
        sb.Append("}\n");

        if (string.Equals(styleKind, "inline", StringComparison.Ordinal))
        {
            sb.Append('\n');
            sb.Append("<style scoped lang=\"css\" token=\"AliasToken\">\n");
            sb.Append(".note {\n");
            sb.Append("  height: 40px;\n");
            sb.Append("  padding: {token.PaddingSM};\n");
            sb.Append("  color: {token.ColorText};\n");
            sb.Append("  background: {token.ColorBgContainer};\n");
            sb.Append("  border-radius: {token.BorderRadiusLG};\n");
            sb.Append("}\n");
            sb.Append("</style>\n");
        }
        else if (string.Equals(styleKind, "mix", StringComparison.Ordinal))
        {
            sb.Append('\n');
            sb.Append("<style scoped lang=\"css\" token=\"AliasToken\">\n");
            sb.Append(".note { border-radius: {token.BorderRadiusLG}; }\n");
            sb.Append("</style>\n");
        }

        return sb.ToString();
    }

    private static string FormatPublicContract(INamedTypeSymbol typeSymbol)
    {
        var members = new List<string>(8)
        {
            $"class {typeSymbol.Name} : {typeSymbol.BaseType?.ToDisplayString()}"
        };

        var publicMembers = typeSymbol.GetMembers();
        for (var i = 0; i < publicMembers.Length; i++)
        {
            var m = publicMembers[i];
            if (m.DeclaredAccessibility != Accessibility.Public || m.IsImplicitlyDeclared)
            {
                continue;
            }

            if (m is IPropertySymbol prop)
            {
                var getPart = prop.GetMethod?.DeclaredAccessibility == Accessibility.Public ? "get;" : string.Empty;
                var setPart = prop.SetMethod?.DeclaredAccessibility == Accessibility.Public ? "set;" : string.Empty;
                members.Add($"prop {(prop.IsStatic ? "static " : string.Empty)}{prop.Type.ToDisplayString()} {prop.Name} {{{getPart}{setPart}}}");
            }
            else if (m is IFieldSymbol field)
            {
                members.Add($"field {(field.IsStatic ? "static " : string.Empty)}{(field.IsReadOnly ? "readonly " : string.Empty)}{field.Type.ToDisplayString()} {field.Name}");
            }
            else if (m is IMethodSymbol method && method.MethodKind == MethodKind.Ordinary)
            {
                var paramSig = string.Join(", ", method.Parameters.Select(static p =>
                    $"{(p.RefKind == RefKind.In ? "in " : string.Empty)}{p.Type.ToDisplayString()} {p.Name}"));
                members.Add($"method {(method.IsStatic ? "static " : string.Empty)}{method.ReturnType.ToDisplayString()} {method.Name}({paramSig})");
            }
        }

        members.Sort(StringComparer.Ordinal);
        return string.Join("\n", members);
    }

    private static void AssertEvaluatedNoteStyle(
        string filePath,
        string source,
        ushort scopeId,
        in ResolvedTheme theme,
        InMemoryExternalFileResolver resolver,
        string variant)
    {
        var eval = HotReloadStyleEvaluator.EvaluateStyle(filePath, source, scopeId, in theme, resolver);
        Assert.True(
            eval.Succeeded && eval.StyleSheet is not null && eval.Diagnostics.Count == 0,
            $"Variant '{variant}' style evaluation failed: {string.Join("; ", eval.Diagnostics.Select(static d => $"{d.Code}:{d.Message}"))}");

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var note = arena.CreateNode(ElementTag.Input, "input");
        arena.AppendChild(root, note);
        arena.ToggleClass(note, CssAtomRegistry.Intern("note"), true);
        StyleResolver.SetNodeScope(arena, note, scopeId);
        StyleResolver.RegisterScopedStyleSheet(arena, eval.StyleSheet!);
        StyleResolver.ResolveTree(arena, root);

        var computed = StyleResolver.GetComputedStyle(arena, note);
        Assert.Equal(40f, computed.Height);
        Assert.Equal(EdgeInsets.All(theme.Alias.PaddingSM), computed.Padding);
        Assert.Equal(theme.Alias.ColorText.Packed, computed.TextColorRgba);
        Assert.Equal(theme.Alias.ColorBgContainer.Packed, computed.BackgroundRgba);
        Assert.Equal(theme.Alias.BorderRadiusLG, computed.BorderRadius);
    }

    private static MetadataReference[] GetCoreMetadataReferences()
    {
        var trustedAssemblies = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var refs = new List<MetadataReference>(trustedAssemblies.Length + 8);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in trustedAssemblies)
        {
            if (seen.Add(path) && File.Exists(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        Type[] anchorTypes =
        [
            typeof(NodeArena),
            typeof(ReactiveScheduler),
            typeof(AliasToken),
            typeof(LayoutStyleTable),
            typeof(Ui),
            typeof(ButtonToken),
            typeof(WowCard),
            typeof(Drafts)
        ];

        for (var i = 0; i < anchorTypes.Length; i++)
        {
            var loc = anchorTypes[i].Assembly.Location;
            if (!string.IsNullOrEmpty(loc) && seen.Add(loc) && File.Exists(loc))
            {
                refs.Add(MetadataReference.CreateFromFile(loc));
            }
        }

        return refs.ToArray();
    }

    private sealed class DeterministicSaveGate
    {
        private readonly List<TaskCompletionSource> _pending = [];
        private readonly List<CancellationTokenRegistration> _registrations = [];
        private readonly List<string> _submittedTexts = [];
        private readonly List<CancellationToken> _tokens = [];

        public int CallCount => _submittedTexts.Count;
        public List<string> SubmittedTexts => _submittedTexts;
        public CancellationToken LastToken => _tokens[^1];

        public Task HandleSaveAsync(string text, CancellationToken ct)
        {
            _submittedTexts.Add(text);
            _tokens.Add(ct);

            var tcs = new TaskCompletionSource();
            var reg = ct.Register(static state =>
            {
                var pair = ((TaskCompletionSource Tcs, CancellationToken Token))state!;
                pair.Tcs.TrySetCanceled(pair.Token);
            }, (tcs, ct));

            _pending.Add(tcs);
            _registrations.Add(reg);
            return tcs.Task;
        }

        public void Complete(int index)
        {
            _registrations[index].Dispose();
            _pending[index].TrySetResult();
        }

        public void DisposeRegistrations()
        {
            for (var i = 0; i < _registrations.Count; i++)
            {
                _registrations[i].Dispose();
            }
            _registrations.Clear();
        }
    }

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _sourceText = SourceText.From(text, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => _sourceText;
    }

    private sealed class DictionaryAnalyzerConfigOptionsProvider(Dictionary<string, string> globalProps)
        : AnalyzerConfigOptionsProvider
    {
        private readonly DictionaryAnalyzerConfigOptions _global = new(globalProps);
        private readonly DictionaryAnalyzerConfigOptions _empty = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _empty;
    }

    private sealed class DictionaryAnalyzerConfigOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            => values.TryGetValue(key, out value);
    }

    private sealed class InMemoryExternalFileResolver : IWowUiExternalFileResolver
    {
        private readonly Dictionary<string, string> _filesByNormalizedPath = new(StringComparer.Ordinal);
        private readonly List<string> _knownPaths = [];

        public InMemoryExternalFileResolver(string? projectRoot, params (string Path, string Text)[] files)
        {
            ProjectRoot = projectRoot;
            for (var i = 0; i < files.Length; i++)
            {
                var (path, text) = files[i];
                _knownPaths.Add(path);
                _filesByNormalizedPath[WowUiPathResolver.NormalizePath(path)] = text;
            }
        }

        public string? ProjectRoot { get; }

        public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
            => WowUiPathResolver.ResolveAgainstKnownFiles(importingFilePath, relativeImportPath, ProjectRoot, _knownPaths);

        public bool TryGetFileText(string normalizedPath, out string text)
        {
            if (_filesByNormalizedPath.TryGetValue(normalizedPath, out var found))
            {
                text = found;
                return true;
            }

            text = string.Empty;
            return false;
        }
    }
}
