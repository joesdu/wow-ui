using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.HotReload;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class HotReloadStyleTests
{
    private const string SampleComponentV1 = """
        @namespace Test.HotReload
        @using WowUI.Reactive

        <script>
        public Signal<int> Count { get; } = new(0);
        </script>

        <template>
          <div class="card">
            <text class="title">{Count.Value}</text>
            <button class="action-btn">Click</button>
          </div>
        </template>

        <style scoped token="AliasToken">
        .card {
          flex-direction: column;
          width: 360px;
          padding: {token.PaddingMD};
          background: {token.ColorBgContainer};
          border-radius: 12px;
          color: {token.ColorText};
        }

        .title {
          font-size: {token.FontSizeLG};
          font-weight: {token.FontWeightStrong};
        }

        .action-btn {
          height: {token.ControlHeight};
          background: {token.ColorPrimary};
          color: #FFFFFF;

          &:hover {
            background: {token.ColorPrimaryHover};
          }
        }
        </style>
        """;

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = new();
        private DateTimeOffset _utcNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _utcNow;
            }
        }

        public void Advance(TimeSpan delta)
        {
            List<ManualTimer> due = new();
            lock (_gate)
            {
                _utcNow += delta;
                for (var i = 0; i < _timers.Count; i++)
                {
                    if (_timers[i].TryCollectDue(_utcNow))
                    {
                        due.Add(_timers[i]);
                    }
                }
            }

            for (var i = 0; i < due.Count; i++)
            {
                due[i].Invoke();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, dueTime, period);
            lock (_gate)
            {
                _timers.Add(timer);
            }
            return timer;
        }

        private void RemoveTimer(ManualTimer timer)
        {
            lock (_gate)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset? _nextDue;
            private TimeSpan _period;
            private bool _disposed;

            public ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
                _period = period;
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    _nextDue = owner.GetUtcNow() + dueTime;
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_owner._gate)
                {
                    if (_disposed) return false;
                    _period = period;
                    _nextDue = dueTime == Timeout.InfiniteTimeSpan ? null : _owner._utcNow + dueTime;
                    return true;
                }
            }

            public bool TryCollectDue(DateTimeOffset now)
            {
                if (_disposed || _nextDue is null || _nextDue.Value > now) return false;
                _nextDue = _period == Timeout.InfiniteTimeSpan ? null : now + _period;
                return true;
            }

            public void Invoke() => _callback(_state);

            public void Dispose()
            {
                _disposed = true;
                _nextDue = null;
                _owner.RemoveTimer(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    [Fact]
    public void HotReloadStyleEvaluator_ClassifiesStyleOnlyStructuralUnchangedAndParseError()
    {
        Assert.Equal(
            WowUiChangeClassification.Unchanged,
            HotReloadStyleEvaluator.ClassifyChange(SampleComponentV1, SampleComponentV1));

        var styleEdited = SampleComponentV1.Replace("border-radius: 12px;", "border-radius: 20px;");
        Assert.Equal(
            WowUiChangeClassification.StyleOnly,
            HotReloadStyleEvaluator.ClassifyChange(SampleComponentV1, styleEdited));

        var templateEdited = SampleComponentV1.Replace(">Click<", ">Increment<");
        Assert.Equal(
            WowUiChangeClassification.Structural,
            HotReloadStyleEvaluator.ClassifyChange(SampleComponentV1, templateEdited));

        var scriptEdited = SampleComponentV1.Replace("new(0);", "new(1);");
        Assert.Equal(
            WowUiChangeClassification.Structural,
            HotReloadStyleEvaluator.ClassifyChange(SampleComponentV1, scriptEdited));

        var brokenTemplate = SampleComponentV1.Replace("</template>", "");
        Assert.Equal(
            WowUiChangeClassification.ParseError,
            HotReloadStyleEvaluator.ClassifyChange(SampleComponentV1, brokenTemplate));
    }

    [Fact]
    public void HotReloadStyleEvaluator_EvaluatesTokensHexRgbOrderIndependentBorderAndTypography()
    {
        var darkCompact = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        });

        const string src = """
            @namespace Test.HotReload
            <template><div class="panel"><text class="caption">Hi</text></div></template>
            <style scoped token="AliasToken">
            .panel {
              flex-direction: column;
              padding: {token.PaddingMD};
              border-color: {token.ColorPrimary};
              border-width: 2px;
              background: rgba(20, 30, 40, 0.5);
              border-radius: {token.BorderRadiusLG};
              color: #0F0;
              line-height: 1.75;
            }
            .caption {
              font-size: {token.FontSizeLG};
              font-weight: bold;
            }
            </style>
            """;

        var scopeId = CssAtomRegistry.Intern("scope:EvalTest");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("EvalTest.wowui", src, scopeId, in darkCompact);

        Assert.True(eval.Succeeded);
        Assert.Empty(eval.Diagnostics);
        Assert.NotNull(eval.StyleSheet);
        Assert.True(eval.ElapsedMs < 100d);

        var arena = new NodeArena();
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        var caption = arena.CreateNode(ElementTag.Text, "Caption");
        arena.AppendChild(panel, caption);
        arena.ToggleClass(panel, CssAtomRegistry.Intern("panel"), true);
        arena.ToggleClass(caption, CssAtomRegistry.Intern("caption"), true);
        StyleResolver.SetSubtreeScope(arena, panel, scopeId);

        HotReloadStyleApplier.ApplySubtree(arena, panel, eval.StyleSheet!);

        // Compact PaddingMD = 12px, border-color preserved even though written before border-width
        Assert.Equal(12f, arena.GetLayoutSpec(panel).Padding.Left);
        Assert.Equal(2f, arena.GetLayoutSpec(panel).Border.Top);
        Assert.Equal(darkCompact.Alias.ColorPrimary.Packed, arena.GetVisualStyle(panel).BorderColorRgba);
        Assert.Equal(new ColorRgba(20, 30, 40, 128).Packed, arena.GetVisualStyle(panel).BackgroundRgba);
        Assert.Equal(darkCompact.Alias.BorderRadiusLG, arena.GetVisualStyle(panel).BorderRadius);

        // Inherited color (#00FF00) & line-height (1.75) flow down to caption, while caption sets own font-weight=700
        Assert.Equal(new ColorRgba(0, 255, 0, 255).Packed, arena.GetVisualStyle(caption).TextColorRgba);
        var captionComputed = StyleResolver.GetComputedStyle(arena, caption);
        Assert.Equal(700, captionComputed.FontWeight);
        Assert.Equal(1.75f, captionComputed.LineHeight);

        // Subsequent parent-triggered ResolveTree keeps the hot-swapped scoped sheet authoritative
        Assert.Equal(StyleChangeImpact.None, StyleResolver.ResolveTree(arena, panel));
        Assert.Equal(new ColorRgba(20, 30, 40, 128).Packed, arena.GetVisualStyle(panel).BackgroundRgba);
    }

    [Fact]
    public void WowUiStyleWatcher_StyleOnlyEdit_UpdatesStylesWithZeroNodeRebuildAndPreservesStateAndInlineOverrides()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var time = new ManualTimeProvider();

        ConfigProvider configProvider;
        using (scheduler.EnterScope())
        {
            configProvider = new ConfigProvider(new ThemeConfig
            {
                Algorithms = [ThemeAlgorithm.Default],
                Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
            });
        }

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var handle = session.Mount(new HotReloadMountOptions<CounterCard>
        {
            Key = "CounterCard",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            TimeProvider = time,
            Factory = static () => new CounterCard { Heading = "State Preserved" },
            ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, configProvider.Theme.Value, cache)
        });

        // Mutate local state and set a Layer-2 inline transform before hot-swapping <style>
        handle.Component.Increment();
        handle.Component.Increment();
        handle.Component.Increment();
        scheduler.FlushFrame();

        var originalInstance = handle.Component;
        var originalNodes = CollectSubtreeNodes(arena, originalInstance.RootNode);
        StyleResolver.SetInlineTransform(arena, originalInstance.RootNode, translateX: 14f, translateY: -6f, opacity: 0.9f);

        const string initialCardSource = """
            @namespace WowUI.Demo.Shared
            @using WowUI.Reactive
            <template><div class="card"><text class="title">t</text><text class="counter">0</text><button class="action-btn">+1</button></div></template>
            <style scoped token="AliasToken">
            .card {
              flex-direction: column;
              width: 360px;
              gap: {token.MarginSM};
              padding: {token.PaddingMD};
              background: {token.ColorBgContainer};
              border-color: {token.ColorBorderSecondary};
              border-radius: {token.BorderRadiusLG};
            }
            .title {
              font-size: {token.FontSizeLG};
              color: {token.ColorText};
            }
            .counter {
              font-size: {token.FontSize};
              color: {token.ColorTextSecondary};
            }
            .action-btn {
              height: {token.ControlHeight};
              padding: {token.PaddingSM};
              background: {token.ColorPrimary};
              color: #FFFFFF;
              border-radius: {token.BorderRadius};
            }
            </style>
            """;

        HotReloadStyleSwapEvent? lastSwap = null;
        var wakeCount = 0;
        using var watcher = new WowUiStyleWatcher<CounterCard>(handle, new WowUiStyleWatcherOptions
        {
            FilePath = "CounterCard.wowui",
            ScopeId = CounterCard.StyleKey.ScopeId,
            ThemeProvider = () => configProvider.Theme.Value,
            TimeProvider = time,
            EnableFileSystemWatcher = false,
            InitialSource = initialCardSource,
            OnStyleSwapped = (_, swap) => { lastSwap = swap; Interlocked.Increment(ref wakeCount); }
        });

        // Apply color-only <style> edit (also removing border-radius to verify removed declarations reset cleanly!)
        var editedColorAndReset = initialCardSource
            .Replace("background: {token.ColorBgContainer};", "background: #162312;")
            .Replace("border-radius: {token.BorderRadiusLG};", "");

        var classification = watcher.ProcessSourceChange(editedColorAndReset);
        Assert.Equal(WowUiChangeClassification.StyleOnly, classification);

        scheduler.FlushFrame();

        Assert.NotNull(lastSwap);
        Assert.Equal(1, wakeCount);
        Assert.Equal(0, handle.ReloadGeneration);
        Assert.Equal(1, handle.StyleSwapGeneration);
        Assert.Same(originalInstance, handle.Component);
        Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));

        // 100% component signal state untouched
        Assert.Equal(3, handle.Component.ClickCount.Peek());
        Assert.True(handle.Component.IsHighlighted.Peek());

        // Updated background applied, removed border-radius reverted to 0, Layer-2 inline transform preserved!
        ref readonly var visual = ref arena.GetVisualStyle(originalInstance.RootNode);
        Assert.Equal(ColorRgba.FromHex("#162312").Packed, visual.BackgroundRgba);
        Assert.Equal(0f, visual.BorderRadius);
        Assert.Equal(14f, visual.TranslateX);
        Assert.Equal(-6f, visual.TranslateY);
        Assert.Equal(0.9f, visual.Opacity);

        // Color/border-radius edit did not trigger layout!
        Assert.Equal(StyleChangeImpact.PaintOnly, lastSwap!.Value.Impact);
        Assert.True(lastSwap.Value.TotalEndToEndMs < 100d);
    }

    [Fact]
    public void WowUiStyleWatcher_MalformedStyleOrParseError_ReportsDiagnosticsAndKeepsPreviousStyle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var time = new ManualTimeProvider();
        var theme = ThemeEngine.Resolve();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var handle = session.Mount(new HotReloadMountOptions<CounterCard>
        {
            Key = "ErrorSafe",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            TimeProvider = time,
            Factory = static () => new CounterCard(),
            ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, theme, cache)
        });

        IReadOnlyList<HotReloadStyleDiagnostic>? capturedDiagnostics = null;
        using var watcher = new WowUiStyleWatcher<CounterCard>(handle, new WowUiStyleWatcherOptions
        {
            FilePath = "ErrorSafe.wowui",
            ScopeId = CounterCard.StyleKey.ScopeId,
            ThemeProvider = () => theme,
            TimeProvider = time,
            EnableFileSystemWatcher = false,
            InitialSource = SampleComponentV1,
            OnDiagnostics = d => capturedDiagnostics = d
        });

        // First apply a valid edit (#223344)
        var validEdit = SampleComponentV1.Replace("background: {token.ColorBgContainer};", "background: #223344;");
        Assert.Equal(WowUiChangeClassification.StyleOnly, watcher.ProcessSourceChange(validEdit));
        scheduler.FlushFrame();
        Assert.Equal(ColorRgba.FromHex("#223344").Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);

        // Now save malformed CSS (unbalanced brace)
        var brokenCss = validEdit.Replace("background: #223344;", "background: #FF0000; {");
        watcher.ProcessSourceChange(brokenCss);
        scheduler.FlushFrame();

        Assert.NotNull(capturedDiagnostics);
        Assert.NotEmpty(capturedDiagnostics!);
        // Previous valid background (#223344) MUST remain intact!
        Assert.Equal(ColorRgba.FromHex("#223344").Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);
        Assert.Equal(1, handle.StyleSwapGeneration);
    }

    [Fact]
    public void WowUiStyleWatcher_DebouncesRapidFileNotificationsDeterministicallyWithFakeTimeProvider()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"wowui-hr02-{Guid.NewGuid():N}.wowui");
        try
        {
            File.WriteAllText(tempFile, SampleComponentV1);

            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new ManualTimeProvider();
            var theme = ThemeEngine.Resolve();
            var root = arena.CreateNode(ElementTag.Root, "Root");

            using var handle = session.Mount(new HotReloadMountOptions<CounterCard>
            {
                Key = "Debounce",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new CounterCard(),
                ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, theme, cache)
            });

            using var watcher = new WowUiStyleWatcher<CounterCard>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = tempFile,
                ScopeId = CounterCard.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                DebounceDelay = TimeSpan.FromMilliseconds(20),
                TimeProvider = time,
                EnableFileSystemWatcher = false
            });

            File.WriteAllText(tempFile, SampleComponentV1.Replace("background: {token.ColorBgContainer};", "background: #336699;"));

            // Simulate 5 duplicate OS notifications arriving 10ms apart (each resets 20ms debounce)
            for (var i = 0; i < 5; i++)
            {
                watcher.NotifyFileChanged();
                time.Advance(TimeSpan.FromMilliseconds(10));
            }

            scheduler.FlushFrame();
            Assert.Equal(0, watcher.SwapCount);

            // Advance final 15ms (total 25ms since last notification -> debounce fires once!)
            time.Advance(TimeSpan.FromMilliseconds(15));
            scheduler.FlushFrame();

            Assert.Equal(1, watcher.SwapCount);
            Assert.Equal(ColorRgba.FromHex("#336699").Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void WowUiStyleWatcher_ThemeSwitchReevaluatesHotEditedStyleAndDeduplicatesTrailingRemount()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var time = new ManualTimeProvider();

        var lightTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var currentTheme = lightTheme;

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var handle = session.Mount(new HotReloadMountOptions<CounterCard>
        {
            Key = "ThemeAndDedup",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            TimeProvider = time,
            Factory = static () => new CounterCard(),
            ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, currentTheme, cache)
        });

        var structuralDetected = false;
        using var watcher = new WowUiStyleWatcher<CounterCard>(handle, new WowUiStyleWatcherOptions
        {
            FilePath = "ThemeAndDedup.wowui",
            ScopeId = CounterCard.StyleKey.ScopeId,
            ThemeProvider = () => currentTheme,
            DuplicateRemountSuppressionWindow = TimeSpan.FromSeconds(2),
            TimeProvider = time,
            EnableFileSystemWatcher = false,
            InitialSource = SampleComponentV1,
            OnStructuralChangeDetected = _ => structuralDetected = true
        });

        // Hot-edit border-radius to 22px and background to {token.ColorPrimaryBg}
        var styleEdited = SampleComponentV1
            .Replace("border-radius: 12px;", "border-radius: 22px;")
            .Replace("background: {token.ColorBgContainer};", "background: {token.ColorPrimaryBg};");

        Assert.Equal(WowUiChangeClassification.StyleOnly, watcher.ProcessSourceChange(styleEdited));
        scheduler.FlushFrame();

        Assert.Equal(22f, arena.GetVisualStyle(handle.Component.RootNode).BorderRadius);
        Assert.Equal(lightTheme.Alias.ColorPrimaryBg.Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);

        // Trailing MetadataUpdateHandler within suppression window does NOT trigger redundant full remount
        session.NotifyUpdateApplication([typeof(CounterCard)]);
        scheduler.FlushFrame();
        Assert.Equal(0, handle.ReloadGeneration);

        // Switching AntD theme re-evaluates the hot-edited <style> against Dark AliasToken!
        currentTheme = darkTheme;
        Assert.True(watcher.ReapplyForTheme(in darkTheme));
        Assert.Equal(22f, arena.GetVisualStyle(handle.Component.RootNode).BorderRadius);
        Assert.Equal(darkTheme.Alias.ColorPrimaryBg.Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);

        // Structural edit clears suppression immediately so MetadataUpdateHandler remounts cleanly
        var structuralEdit = styleEdited.Replace(">Click<", ">Go<");
        Assert.Equal(WowUiChangeClassification.Structural, watcher.ProcessSourceChange(structuralEdit));
        Assert.True(structuralDetected);

        session.NotifyUpdateApplication([typeof(CounterCard)]);
        scheduler.FlushFrame();
        Assert.Equal(1, handle.ReloadGeneration);
        Assert.Null(handle.HotSwappedStyleSheet);
    }

    [Fact]
    public void WowUiStyleWatcher_LiveTemplatePatch_UpdatesButtonTextAndClassInPlacePreservingEventsAndState()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var time = new ManualTimeProvider();
        var theme = ThemeEngine.Resolve();
        var themeToggleClicks = 0;

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var handle = session.Mount(new HotReloadMountOptions<ShowcaseApp>
        {
            Key = "ShowcaseTemplatePatch",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            TimeProvider = time,
            Factory = static () => new ShowcaseApp(),
            ConfigureAndApplyTheme = (app, a, cache) =>
            {
                app.OnToggleTheme = () => themeToggleClicks++;
                app.ApplyTheme(a, theme, cache);
            }
        });

        handle.Component.HandleIncrement();
        handle.Component.HandleIncrement();
        scheduler.FlushFrame();

        var originalInstance = handle.Component;
        var originalNodes = CollectSubtreeNodes(arena, originalInstance.RootNode);

        // Locate the "Switch Theme (T)" button inside the mounted ShowcaseApp tree
        var themeBtn = FindFirstNodeByText(arena, originalInstance.RootNode, "Switch Theme (T)");
        Assert.False(themeBtn.IsNone);

        var showcasePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "samples", "WowUI.Demo.Shared", "ShowcaseApp.wowui"));
        Assert.True(File.Exists(showcasePath), $"Expected ShowcaseApp.wowui at {showcasePath}");
        var originalSource = File.ReadAllText(showcasePath);

        HotReloadTemplatePatchEvent? lastPatch = null;
        using var watcher = new WowUiStyleWatcher<ShowcaseApp>(handle, new WowUiStyleWatcherOptions
        {
            FilePath = showcasePath,
            ScopeId = ShowcaseApp.StyleKey.ScopeId,
            ThemeProvider = () => theme,
            TimeProvider = time,
            EnableFileSystemWatcher = false,
            InitialSource = originalSource,
            OnTemplatePatched = evt => lastPatch = evt
        });

        // 1. Edit static button text: "Switch Theme (T)" -> "Switch Theme (T) TEST"
        var editedText = originalSource.Replace(
            ">Switch Theme (T)</button>",
            ">Switch Theme (T) TEST</button>",
            StringComparison.Ordinal);
        Assert.NotEqual(originalSource, editedText);

        var cls1 = watcher.ProcessSourceChange(editedText);
        Assert.Equal(WowUiChangeClassification.Structural, cls1);
        scheduler.FlushFrame();

        Assert.NotNull(lastPatch);
        Assert.Equal(1, lastPatch!.Value.TextUpdatedNodes);
        Assert.Equal(0, lastPatch.Value.ClassUpdatedNodes);
        Assert.Equal(1, handle.TemplatePatchGeneration);
        Assert.Equal(0, handle.ReloadGeneration);
        Assert.Same(originalInstance, handle.Component);
        Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));
        Assert.Equal("Switch Theme (T) TEST", arena.GetText(themeBtn));
        Assert.Equal(2, handle.Component.ClickCount.Peek());

        // Compiled onClick={HandleToggleTheme} event handler MUST remain fully wired!
        _ = arena.DispatchEvent(themeBtn, EventKind.Click);
        Assert.Equal(1, themeToggleClicks);

        // 2. Edit static class + <style> simultaneously without destroying nodes
        var editedClassAndStyle = editedText
            .Replace("class=\"btn-default\" onClick={HandleToggleTheme}", "class=\"btn-primary\" onClick={HandleToggleTheme}", StringComparison.Ordinal)
            .Replace("height: 36px;", "height: 44px;", StringComparison.Ordinal);

        watcher.ProcessSourceChange(editedClassAndStyle);
        scheduler.FlushFrame();

        Assert.Equal(2, handle.TemplatePatchGeneration);
        Assert.True(lastPatch!.Value.AlsoSwappedStyles);
        Assert.Equal(1, lastPatch.Value.ClassUpdatedNodes);
        Assert.Contains(CssAtomRegistry.Intern("btn-primary"), arena.GetClassAtoms(themeBtn));
        Assert.DoesNotContain(CssAtomRegistry.Intern("btn-default"), arena.GetClassAtoms(themeBtn));
        Assert.Equal(44f, arena.GetLayoutSpec(themeBtn).Height, precision: 2);
        Assert.Equal(2, handle.Component.ClickCount.Peek());
    }

    private static NodeId FindFirstNodeByText(NodeArena arena, NodeId root, string expectedText)
    {
        var stack = new Stack<NodeId>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (string.Equals(arena.GetText(n), expectedText, StringComparison.Ordinal))
            {
                return n;
            }
            var child = arena.GetTopology(n).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        return NodeId.None;
    }

    private static List<NodeId> CollectSubtreeNodes(NodeArena arena, NodeId root)
    {
        var result = new List<NodeId>();
        var stack = new Stack<NodeId>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            result.Add(n);
            var child = arena.GetTopology(n).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        return result;
    }

    private sealed class StubCustomTokenResolver : IHotReloadTokenResolver
    {
        public bool SuppressFatalCustomTokenError => true;

        public bool TryResolveFloat(string expression, out float value)
        {
            if (string.Equals(expression, "token.PaddingInline", StringComparison.Ordinal))
            {
                value = 18f;
                return true;
            }
            value = 0f;
            return false;
        }

        public bool TryResolveColor(string expression, out ColorRgba color)
        {
            if (string.Equals(expression, "token.CustomPrimaryBg", StringComparison.Ordinal))
            {
                color = ColorRgba.FromHex("#1677FF");
                return true;
            }
            color = default;
            return false;
        }

        public bool TryResolveBoxShadow(string expression, out BoxShadowToken shadow)
        {
            shadow = BoxShadowToken.None;
            return false;
        }
    }

    [Fact]
    public void HotReloadStyleEvaluator_FullAliasTokens_BoxShadow_BorderNone_AndCustomTokenResolver()
    {
        var theme = ThemeEngine.Resolve();
        const string src = """
            @namespace Test.HotReload
            @component StyledBtn {
              return (<button class="btn">OK</button>);
            }
            <style scoped token="CustomBtnToken">
            .btn {
              padding: 0px {token.PaddingInline};
              margin: 4px auto;
              font-size: {token.FontSizeHeading3};
              line-height: {token.LineHeight};
              background: {token.CustomPrimaryBg};
              border: none;
              box-shadow: {token.BoxShadowTertiary};
              justify-content: space-evenly;
            }
            </style>
            """;

        var scopeId = CssAtomRegistry.Intern("scope:CustomBtnResolverTest");
        var doc = WowUI.Compiler.Core.WowUiParser.Parse("StyledBtn.wowui", src);

        // Without custom resolver, strict WOWHR04 contract still protects live runtime
        var strictEval = HotReloadStyleEvaluator.EvaluateDocument(doc, scopeId, in theme);
        Assert.False(strictEval.Succeeded);
        Assert.Contains(strictEval.Diagnostics, static d => d.Code == "WOWHR04");

        // With custom token resolver, full AliasToken + custom tokens + box-shadow + border:none evaluate cleanly
        var customEval = HotReloadStyleEvaluator.EvaluateDocument(doc, scopeId, in theme, new StubCustomTokenResolver());
        Assert.True(customEval.Succeeded);
        Assert.Empty(customEval.Diagnostics);
        Assert.NotNull(customEval.StyleSheet);

        var arena = new NodeArena();
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        arena.ToggleClass(btn, CssAtomRegistry.Intern("btn"), true);
        StyleResolver.SetNodeScope(arena, btn, scopeId);
        HotReloadStyleApplier.ApplySubtree(arena, btn, customEval.StyleSheet!);

        Assert.Equal(18f, arena.GetLayoutSpec(btn).Padding.Left);
        Assert.Equal(18f, arena.GetLayoutSpec(btn).Padding.Right);
        Assert.Equal(theme.Alias.FontSizeHeading3, arena.GetVisualStyle(btn).FontSize);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(0f, arena.GetLayoutSpec(btn).Border.Top);
        Assert.Equal(5, arena.GetLayoutSpec(btn).JustifyContent);
        Assert.True(StyleResolver.GetComputedStyle(arena, btn).BoxShadow.LayerCount > 0);
    }
}
