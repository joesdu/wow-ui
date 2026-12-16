using WowUI.Core;
using WowUI.HotReload;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class HotReloadResilienceTests
{
    private sealed class PartialCrashComponent(
        ReactiveScheduler scheduler,
        Signal<int> externalSignalA,
        Signal<string> externalSignalB,
        bool crashMidBuild) : WowComponent, IHotReloadState
    {
        public Signal<int> LocalValue { get; } = new(0, scheduler);
        public NodeId TextNode { get; private set; } = NodeId.None;

        public void CaptureHotReloadState(HotReloadStateBag state) => state.Set("local", LocalValue.Peek());

        public void RestoreHotReloadState(HotReloadStateBag state)
        {
            if (state.TryGet<int>("local", out var v)) LocalValue.Value = v;
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var outer = ctx.CreateElement(ElementTag.Div, "Outer");
            var header = ctx.CreateElement(ElementTag.Div, "Header");
            var label = ctx.CreateText(header, "initial", "Label");
            var stray = ctx.CreateElement(ElementTag.Button, "StrayUnattached");
            ctx.Arena.AppendChild(outer, header);

            var arena = ctx.Arena;
            disposables.Add(new ReactiveEffect(() =>
            {
                arena.SetText(label, $"{LocalValue.Value}:{externalSignalA.Value}:{externalSignalB.Value}");
            }, scheduler));
            disposables.Add(new ReactiveEffect(() =>
            {
                arena.SetText(stray, externalSignalB.Value);
            }, scheduler));

            if (crashMidBuild)
            {
                // Throw AFTER allocating 4 nodes (both attached and detached) and 2 live ReactiveEffects.
                throw new InvalidOperationException("Simulated mid-Build failure after partial allocations.");
            }

            ctx.Arena.AppendChild(outer, stray);
            TextNode = label;
            return outer;
        }
    }

    private sealed class ScopedContainerComponent(ushort scopeId, string boxClass, string titleClass) : WowComponent
    {
        public NodeId BoxNode { get; private set; } = NodeId.None;
        public NodeId TitleNode { get; private set; } = NodeId.None;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var box = ctx.CreateElement(ElementTag.Div, $"Box-{scopeId}");
            var title = ctx.CreateText(box, "Text", $"Title-{scopeId}");
            ctx.Arena.ToggleClass(box, CssAtomRegistry.Intern(boxClass), true);
            ctx.Arena.ToggleClass(title, CssAtomRegistry.Intern(titleClass), true);
            StyleResolver.SetSubtreeScope(ctx.Arena, box, scopeId);
            BoxNode = box;
            TitleNode = title;
            return box;
        }
    }

    [Fact]
    public void HotReloadStyleEvaluator_FullM2_03Selectors_CombinatorsAttributesMultiPseudoAndSpecificity()
    {
        const string source = """
            @namespace Test.M203
            <template><div class="card"></div></template>
            <style scoped token="AliasToken">
            .badge, .pill {
              border-radius: 99px;
            }
            .card > .header > .title {
              font-size: 22px;
              color: #52C41A;
            }
            .card .nested-tag {
              background: #722ED1;
            }
            .btn {
              background: #111111;
            }
            .card > button.btn[data-variant="danger"] {
              background: #FF4D4F;
            }
            .btn[data-tags~="featured"]:hover:focus-visible {
              border-color: #FAAD14;
              border-width: 3px;
            }
            </style>
            """;

        var theme = ThemeEngine.Resolve();
        var scopeId = CssAtomRegistry.Intern("scope:M203Parity");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("M203Parity.wowui", source, scopeId, in theme);

        Assert.True(eval.Succeeded);
        Assert.Empty(eval.Diagnostics);
        Assert.NotNull(eval.StyleSheet);
        Assert.True(eval.StyleSheet!.HasCombinatorRules);

        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var header = arena.CreateNode(ElementTag.Div, "Header");
        var title = arena.CreateNode(ElementTag.Text, "Title");
        var deepWrap = arena.CreateNode(ElementTag.Div, "DeepWrap");
        var deepTag = arena.CreateNode(ElementTag.Span, "DeepTag");
        var pill = arena.CreateNode(ElementTag.Span, "Pill");
        var dangerBtn = arena.CreateNode(ElementTag.Button, "DangerBtn");

        arena.AppendChild(card, header);
        arena.AppendChild(header, title);
        arena.AppendChild(card, deepWrap);
        arena.AppendChild(deepWrap, deepTag);
        arena.AppendChild(card, pill);
        arena.AppendChild(card, dangerBtn);

        arena.ToggleClass(card, CssAtomRegistry.Intern("card"), true);
        arena.ToggleClass(header, CssAtomRegistry.Intern("header"), true);
        arena.ToggleClass(title, CssAtomRegistry.Intern("title"), true);
        arena.ToggleClass(deepTag, CssAtomRegistry.Intern("nested-tag"), true);
        arena.ToggleClass(pill, CssAtomRegistry.Intern("pill"), true);
        arena.ToggleClass(dangerBtn, CssAtomRegistry.Intern("btn"), true);
        StyleResolver.SetDataAttribute(arena, dangerBtn, "data-variant", "danger");
        StyleResolver.SetDataAttribute(arena, dangerBtn, "data-tags", "hero featured primary");
        arena.SetStateFlag(dangerBtn, ElementStateFlags.Hover | ElementStateFlags.FocusVisible, true);
        StyleResolver.SetSubtreeScope(arena, card, scopeId);

        HotReloadStyleApplier.ApplySubtree(arena, card, eval.StyleSheet!);

        // Comma selector list (.badge, .pill)
        Assert.Equal(99f, arena.GetVisualStyle(pill).BorderRadius);
        // Child combinator chain (.card > .header > .title)
        Assert.Equal(22f, arena.GetVisualStyle(title).FontSize);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(title).TextColorRgba);
        // Descendant combinator (.card .nested-tag)
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, arena.GetVisualStyle(deepTag).BackgroundRgba);
        // Specificity + tag + child combinator + [data-variant="danger"] overrides plain .btn
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, arena.GetVisualStyle(dangerBtn).BackgroundRgba);
        // Multi pseudo-class + word-match attribute selector
        Assert.Equal(ColorRgba.FromHex("#FAAD14").Packed, arena.GetVisualStyle(dangerBtn).BorderColorRgba);
        Assert.Equal(3f, arena.GetLayoutSpec(dangerBtn).Border.Top);
    }

    [Fact]
    public void HotReloadStyleApplier_ScopedHotSwap_IsolatesNestedComponentsWithIdenticalClasses()
    {
        var arena = new NodeArena();
        var theme = ThemeEngine.Resolve();
        var parentScope = CssAtomRegistry.Intern("scope:ParentCardHR03");
        var childScope = CssAtomRegistry.Intern("scope:ChildBadgeHR03");

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var parent = new ScopedContainerComponent(parentScope, "box", "title");
        using var child = new ScopedContainerComponent(childScope, "box", "title");

        parent.Mount(arena, root);
        // Nest child inside parent's root box
        child.Mount(arena, parent.BoxNode);

        const string parentCssV1 = """
            @namespace Test.Scope
            <template><div class="box"><text class="title">P</text></div></template>
            <style scoped token="AliasToken">
            .box { background: #112233; padding: 16px; color: #AABBCC; }
            .title { font-size: 18px; }
            </style>
            """;

        const string childCssV1 = """
            @namespace Test.Scope
            <template><div class="box"><text class="title">C</text></div></template>
            <style scoped token="AliasToken">
            .box { background: #445566; padding: 6px; }
            </style>
            """;

        var parentEval1 = HotReloadStyleEvaluator.EvaluateStyle("Parent.wowui", parentCssV1, parentScope, in theme);
        var childEval1 = HotReloadStyleEvaluator.EvaluateStyle("Child.wowui", childCssV1, childScope, in theme);
        Assert.True(parentEval1.Succeeded);
        Assert.True(childEval1.Succeeded);

        HotReloadStyleApplier.ApplySubtree(arena, parent.BoxNode, parentEval1.StyleSheet!);
        HotReloadStyleApplier.ApplySubtree(arena, child.BoxNode, childEval1.StyleSheet!);

        Assert.Equal(ColorRgba.FromHex("#112233").Packed, arena.GetVisualStyle(parent.BoxNode).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#445566").Packed, arena.GetVisualStyle(child.BoxNode).BackgroundRgba);
        Assert.Equal(16f, arena.GetLayoutSpec(parent.BoxNode).Padding.Left);
        Assert.Equal(6f, arena.GetLayoutSpec(child.BoxNode).Padding.Left);

        // Hot-swap ONLY parent's <style scoped> — child .box background/padding MUST NOT bleed,
        // while parent's inherited text color (#FF8800) still flows to child's unstyled .title text!
        var parentCssV2 = parentCssV1
            .Replace("background: #112233;", "background: #990000;")
            .Replace("padding: 16px;", "padding: 28px;")
            .Replace("color: #AABBCC;", "color: #FF8800;");

        var parentEval2 = HotReloadStyleEvaluator.EvaluateStyle("Parent.wowui", parentCssV2, parentScope, in theme);
        Assert.True(parentEval2.Succeeded);
        HotReloadStyleApplier.ApplySubtree(arena, parent.BoxNode, parentEval2.StyleSheet!);

        Assert.Equal(ColorRgba.FromHex("#990000").Packed, arena.GetVisualStyle(parent.BoxNode).BackgroundRgba);
        Assert.Equal(28f, arena.GetLayoutSpec(parent.BoxNode).Padding.Left);

        // Zero cross-component style bleed into child .box!
        Assert.Equal(ColorRgba.FromHex("#445566").Packed, arena.GetVisualStyle(child.BoxNode).BackgroundRgba);
        Assert.Equal(6f, arena.GetLayoutSpec(child.BoxNode).Padding.Left);

        // Cross-scope CSS inheritance (color) still propagates to child text without explicit color override!
        Assert.Equal(ColorRgba.FromHex("#FF8800").Packed, arena.GetVisualStyle(child.TitleNode).TextColorRgba);
    }

    [Fact]
    public void HotReloadMountHandle_MidBuildPartialNodesAndEffectsThrow_RollsBackZeroOrphanNodesAndZeroLeakedEffects()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var sigA = new Signal<int>(10, scheduler);
        var sigB = new Signal<string>("ok", scheduler);
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var shouldCrash = false;
        Exception? lastError = null;
        using var handle = session.Mount(new HotReloadMountOptions<PartialCrashComponent>
        {
            Key = "RollbackProof",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new PartialCrashComponent(scheduler, sigA, sigB, shouldCrash),
            OnError = ex => lastError = ex
        });

        handle.Component.LocalValue.Value = 99;
        scheduler.FlushFrame();

        var stableComp = handle.Component;
        var stableRoot = stableComp.RootNode;
        var baselineNodes = arena.ActiveCount;
        var baselineEffects = scheduler.ActiveEffectsCount;

        Assert.Equal("99:10:ok", arena.GetText(stableComp.TextNode));
        Assert.Equal(1, sigA.SubscriberCount);
        Assert.Equal(2, sigB.SubscriberCount);

        // Trigger a remount that creates 4 nodes + 2 ReactiveEffects and then throws mid-Build
        shouldCrash = true;
        var failed = handle.RemountNow();

        Assert.False(failed.Succeeded);
        Assert.NotNull(lastError);
        Assert.Same(stableComp, handle.Component);
        Assert.True(arena.IsAlive(stableRoot));

        // ZERO orphaned nodes in NodeArena and ZERO leaked ReactiveEffects!
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);
        Assert.Equal(1, sigA.SubscriberCount);
        Assert.Equal(2, sigB.SubscriberCount);
        Assert.Equal("99:10:ok", arena.GetText(stableComp.TextNode));

        // Subsequent fixed edit recovers cleanly with preserved state
        shouldCrash = false;
        var recovered = handle.RemountNow();
        Assert.True(recovered.Succeeded);
        Assert.NotSame(stableComp, handle.Component);
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);
        Assert.Equal("99:10:ok", arena.GetText(handle.Component.TextNode));
    }

    [Fact]
    public void HotReloadMountHandle_UnscopedGlobalStyleSwap_ReplacesPreviousGlobalSheetCleanly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var theme = ThemeEngine.Resolve();
        var scopeId = CssAtomRegistry.Intern("scope:GlobalHostHR03");
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var handle = session.Mount(new HotReloadMountOptions<ScopedContainerComponent>
        {
            Key = "GlobalSwap",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new ScopedContainerComponent(scopeId, "box", "title")
        });

        const string globalV1 = """
            @namespace Test.Global
            <template><div class="box"></div></template>
            <style token="AliasToken">
            .box { background: #123456; border-radius: 14px; }
            </style>
            """;

        const string globalV2 = """
            @namespace Test.Global
            <template><div class="box"></div></template>
            <style token="AliasToken">
            .box { background: #654321; }
            </style>
            """;

        var eval1 = HotReloadStyleEvaluator.EvaluateStyle("Global.wowui", globalV1, scopeId, in theme);
        Assert.True(eval1.Succeeded);
        Assert.False(eval1.StyleSheet!.IsScoped);

        handle.ApplyHotSwappedStyleSheet(eval1.StyleSheet!);
        Assert.Equal(ColorRgba.FromHex("#123456").Packed, arena.GetVisualStyle(handle.Component.BoxNode).BackgroundRgba);
        Assert.Equal(14f, arena.GetVisualStyle(handle.Component.BoxNode).BorderRadius);

        // Second unscoped swap removes border-radius: previous global sheet MUST be removed so 14px does NOT linger!
        var eval2 = HotReloadStyleEvaluator.EvaluateStyle("Global.wowui", globalV2, scopeId, in theme);
        Assert.True(eval2.Succeeded);
        handle.ApplyHotSwappedStyleSheet(eval2.StyleSheet!);

        Assert.Equal(ColorRgba.FromHex("#654321").Packed, arena.GetVisualStyle(handle.Component.BoxNode).BackgroundRgba);
        Assert.Equal(0f, arena.GetVisualStyle(handle.Component.BoxNode).BorderRadius);
    }

    [Fact]
    public void HotReloadStyleEvaluator_InvalidSelectorRejectsWithWow009AndInvalidValueEmitsWowhr03()
    {
        var theme = ThemeEngine.Resolve();
        var scopeId = CssAtomRegistry.Intern("scope:DiagSelector");

        const string invalidSelectorSource = """
            @namespace Test.Diag
            <template><div class="good"></div></template>
            <style scoped token="AliasToken">
            .broken > {
              background: #FF0000;
            }
            .good {
              background: #1677FF;
            }
            </style>
            """;

        var rejected = HotReloadStyleEvaluator.EvaluateStyle("Diag.wowui", invalidSelectorSource, scopeId, in theme);
        Assert.False(rejected.Succeeded);
        Assert.Null(rejected.StyleSheet);
        Assert.Contains(rejected.Diagnostics, d => d.Code == "WOW009");

        const string invalidValueSource = """
            @namespace Test.Diag
            <template><div class="good"></div></template>
            <style scoped token="AliasToken">
            .good {
              background: not-a-valid-color;
              padding: 12px;
            }
            </style>
            """;

        var partial = HotReloadStyleEvaluator.EvaluateStyle("Diag.wowui", invalidValueSource, scopeId, in theme);
        Assert.True(partial.Succeeded);
        Assert.Contains(partial.Diagnostics, d => d.Code == "WOWHR03");
        Assert.NotNull(partial.StyleSheet);
        Assert.Single(partial.StyleSheet!.Rules);
    }

    [Fact]
    public void HotReloadHost_AttachStyleWatcher_RespectsFeatureSwitchAcrossBuildConfigurations()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var theme = ThemeEngine.Resolve();
        var scopeId = CssAtomRegistry.Intern("scope:FeatureGate");
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var handle = HotReloadHost.Mount(new HotReloadMountOptions<ScopedContainerComponent>
        {
            Key = "FeatureGateMount",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new ScopedContainerComponent(scopeId, "box", "title")
        });

        using var subscription = HotReloadHost.AttachStyleWatcher(handle, new WowUiStyleWatcherOptions
        {
            FilePath = "NonExistent.wowui",
            ScopeId = scopeId,
            ThemeProvider = () => theme,
            EnableFileSystemWatcher = false,
            InitialSource = "<template><div class=\"box\"></div></template><style scoped>.box { padding: 4px; }</style>"
        });

#if DEBUG
        Assert.True(HotReloadFeature.IsSupported);
        Assert.NotNull(subscription);
#else
        Assert.False(HotReloadFeature.IsSupported);
        Assert.Null(subscription);
#endif
    }
}
