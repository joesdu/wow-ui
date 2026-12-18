using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Deterministic tests verifying multi-source external <c>.css</c>/<c>.less</c> Hot Reload watching,
/// cross-directory dependency tracking, strict dependency isolation, atomic-save &amp; error rollback/recovery,
/// <c>WOW022</c>/<c>WOW023</c> diagnostics, and C+D <c>@component</c> in-place template + external style patching.
/// </summary>
public sealed class HotReloadMultiSourceTests
{
    private const string FieldsCssInitial = """
        .note {
            height: 40px;
            border-radius: 6px;
        }
        """;

    private const string IndexLessInitial = """
        @pad: {token.PaddingSM};
        .note {
            padding: @pad;
            color: {token.ColorText};
            background: #102030;
        }
        """;

    private const string OwnerComponentSource = """
        @namespace HotReloadTest.MultiSource;
        @import "../../styles/fields.css";
        @import "./index.less";

        @component OwnerEditor(string Title = "Owner") {
            private int _draftRevision = 1;

            return (
                <div class="page">
                    <text class="title">Owner Draft</text>
                    <input class="note" />
                    <button class="save-btn">Save</button>
                </div>
            );
        }

        <style scoped token="AliasToken">
        .note {
            border-radius: 14px;
        }
        </style>
        """;

    private sealed class FakeTimeProvider : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<FakeTimer> _timers = [];
        private DateTimeOffset _utcNow = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _utcNow;
            }
        }

        public void Advance(TimeSpan delta)
        {
            List<FakeTimer> due = [];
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
            var timer = new FakeTimer(this, callback, state, dueTime, period);
            lock (_gate)
            {
                _timers.Add(timer);
            }
            return timer;
        }

        private void RemoveTimer(FakeTimer timer)
        {
            lock (_gate)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class FakeTimer : ITimer
        {
            private readonly FakeTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset? _nextDue;
            private TimeSpan _period;
            private bool _disposed;

            public FakeTimer(FakeTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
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

    private sealed class InMemoryExternalResolver(
        string? projectRoot,
        Dictionary<string, string> files) : IWowUiExternalFileResolver
    {
        public string? ProjectRoot { get; } = projectRoot;

        public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
            => WowUiPathResolver.ResolveAgainstKnownFiles(importingFilePath, relativeImportPath, ProjectRoot, files.Keys);

        public bool TryGetFileText(string normalizedPath, out string text)
        {
            foreach (var kv in files)
            {
                if (string.Equals(WowUiPathResolver.NormalizePath(kv.Key), normalizedPath, StringComparison.Ordinal))
                {
                    text = kv.Value;
                    return true;
                }
            }

            text = string.Empty;
            return false;
        }
    }

    private sealed class OwnerEditorFixtureComponent : WowComponent
    {
        public static readonly ComponentStyleKey StyleKey =
            ComponentStyleKey.Register("HotReloadTest.MultiSource.OwnerEditor");

        public NodeId TitleNode { get; private set; } = NodeId.None;
        public NodeId InputNode { get; private set; } = NodeId.None;
        public NodeId SaveButtonNode { get; private set; } = NodeId.None;
        public int SaveClickCount { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var arena = ctx.Arena;
            var root = ctx.CreateElement(ElementTag.Div, "div");
            StyleResolver.SetNodeScope(arena, root, StyleKey.ScopeId);
            arena.ToggleClass(root, CssAtomRegistry.Intern("page"), true);

            var title = ctx.CreateElement(ElementTag.Text, "text");
            StyleResolver.SetNodeScope(arena, title, StyleKey.ScopeId);
            arena.AppendChild(root, title);
            arena.ToggleClass(title, CssAtomRegistry.Intern("title"), true);
            arena.SetText(title, "Owner Draft");
            TitleNode = title;

            var input = ctx.CreateElement(ElementTag.Input, "input");
            StyleResolver.SetNodeScope(arena, input, StyleKey.ScopeId);
            arena.AppendChild(root, input);
            arena.ToggleClass(input, CssAtomRegistry.Intern("note"), true);
            InputNode = input;

            var button = ctx.CreateElement(ElementTag.Button, "button");
            StyleResolver.SetNodeScope(arena, button, StyleKey.ScopeId);
            arena.AppendChild(root, button);
            arena.ToggleClass(button, CssAtomRegistry.Intern("save-btn"), true);
            arena.SetText(button, "Save");
            SaveButtonNode = button;

            Action<RoutedEvent> onClick = _ => SaveClickCount++;
            arena.AddEventListener(button, EventKind.Click, onClick);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(button))
                {
                    arena.RemoveEventListener(button, EventKind.Click, onClick);
                }
            }));

            return root;
        }
    }

    private readonly record struct TempMultiSourceProject(
        string RootDir,
        string StylesDir,
        string OwnerDir,
        string FieldsCssPath,
        string IndexLessPath,
        string OwnerWowuiPath);

    private static TempMultiSourceProject CreateTempProject()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"wowui-hrms-{Guid.NewGuid():N}");
        var stylesDir = Path.Combine(rootDir, "styles");
        var ownerDir = Path.Combine(rootDir, "pages", "owner");
        Directory.CreateDirectory(stylesDir);
        Directory.CreateDirectory(ownerDir);

        var fieldsCssPath = Path.Combine(stylesDir, "fields.css");
        var indexLessPath = Path.Combine(ownerDir, "index.less");
        var ownerWowuiPath = Path.Combine(ownerDir, "index.wowui");

        File.WriteAllText(fieldsCssPath, FieldsCssInitial);
        File.WriteAllText(indexLessPath, IndexLessInitial);
        File.WriteAllText(ownerWowuiPath, OwnerComponentSource);

        return new TempMultiSourceProject(rootDir, stylesDir, ownerDir, fieldsCssPath, indexLessPath, ownerWowuiPath);
    }

    private static void CleanupTempDirectory(string rootDir)
    {
        if (Directory.Exists(rootDir))
        {
            Directory.Delete(rootDir, recursive: true);
        }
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

    private static bool PathListContains(IReadOnlyCollection<string> paths, string expectedFullPath)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var expected = Path.GetFullPath(expectedFullPath);
        foreach (var p in paths)
        {
            if (string.Equals(Path.GetFullPath(p), expected, comparison))
            {
                return true;
            }
        }
        return false;
    }

    // =========================================================================
    // 1. C+D @component HotReloadStyleEvaluator.ClassifyChange
    // =========================================================================

    [Fact]
    public void HotReloadStyleEvaluator_ComponentDeclaration_ClassifiesInlineExternalStructuralAndParseErrors()
    {
        const string ownerPath = "C:/proj/pages/owner/index.wowui";
        const string fieldsPath = "C:/proj/styles/fields.css";
        const string indexLessPath = "C:/proj/pages/owner/index.less";
        const string altLessPath = "C:/proj/pages/owner/alt.less";

        var baseFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [fieldsPath] = FieldsCssInitial,
            [indexLessPath] = IndexLessInitial,
            [altLessPath] = ".note { background: #445566; }"
        };
        var baseResolver = new InMemoryExternalResolver("C:/proj", baseFiles);
        var baseDoc = WowUiParser.Parse(ownerPath, OwnerComponentSource, baseResolver);
        Assert.Empty(baseDoc.Diagnostics);

        // 1. Identical documents -> Unchanged
        var sameDoc = WowUiParser.Parse(ownerPath, OwnerComponentSource, baseResolver);
        Assert.Equal(WowUiChangeClassification.Unchanged, HotReloadStyleEvaluator.ClassifyChange(baseDoc, sameDoc));

        // 2. Inline <style> edit -> StyleOnly
        var inlineEdited = OwnerComponentSource.Replace("border-radius: 14px;", "border-radius: 20px;", StringComparison.Ordinal);
        Assert.Equal(
            WowUiChangeClassification.StyleOnly,
            HotReloadStyleEvaluator.ClassifyChange(OwnerComponentSource, inlineEdited, ownerPath, baseResolver));

        // 3. External .less edit (same .wowui text) -> StyleOnly
        var editedLessFiles = new Dictionary<string, string>(baseFiles, StringComparer.Ordinal)
        {
            [indexLessPath] = IndexLessInitial.Replace("#102030", "#334455", StringComparison.Ordinal)
        };
        var nextLessDoc = WowUiParser.Parse(ownerPath, OwnerComponentSource, new InMemoryExternalResolver("C:/proj", editedLessFiles));
        Assert.Equal(WowUiChangeClassification.StyleOnly, HotReloadStyleEvaluator.ClassifyChange(baseDoc, nextLessDoc));

        // 4. External .css edit (same .wowui text) -> StyleOnly
        var editedCssFiles = new Dictionary<string, string>(baseFiles, StringComparer.Ordinal)
        {
            [fieldsPath] = FieldsCssInitial.Replace("height: 40px;", "height: 48px;", StringComparison.Ordinal)
        };
        var nextCssDoc = WowUiParser.Parse(ownerPath, OwnerComponentSource, new InMemoryExternalResolver("C:/proj", editedCssFiles));
        Assert.Equal(WowUiChangeClassification.StyleOnly, HotReloadStyleEvaluator.ClassifyChange(baseDoc, nextCssDoc));

        // 5. @import target change -> Structural
        var changedImport = OwnerComponentSource.Replace("./index.less", "./alt.less", StringComparison.Ordinal);
        Assert.Equal(
            WowUiChangeClassification.Structural,
            HotReloadStyleEvaluator.ClassifyChange(OwnerComponentSource, changedImport, ownerPath, baseResolver));

        // 6. @component parameter change -> Structural
        var changedParam = OwnerComponentSource.Replace("string Title = \"Owner\"", "string Heading = \"Owner\"", StringComparison.Ordinal);
        Assert.Equal(
            WowUiChangeClassification.Structural,
            HotReloadStyleEvaluator.ClassifyChange(OwnerComponentSource, changedParam, ownerPath, baseResolver));

        // 7. C# member logic change before return(...) -> Structural
        var changedLogic = OwnerComponentSource.Replace("_draftRevision = 1;", "_draftRevision = 2;", StringComparison.Ordinal);
        Assert.Equal(
            WowUiChangeClassification.Structural,
            HotReloadStyleEvaluator.ClassifyChange(OwnerComponentSource, changedLogic, ownerPath, baseResolver));

        // 8. Template markup change inside return(...) -> Structural
        var changedTemplate = OwnerComponentSource.Replace(">Save</button>", ">Commit</button>", StringComparison.Ordinal);
        Assert.Equal(
            WowUiChangeClassification.Structural,
            HotReloadStyleEvaluator.ClassifyChange(OwnerComponentSource, changedTemplate, ownerPath, baseResolver));

        // 9. Broken external .less -> ParseError
        var brokenLessFiles = new Dictionary<string, string>(baseFiles, StringComparer.Ordinal)
        {
            [indexLessPath] = ".note { color: @undefinedVar; }"
        };
        var brokenLessDoc = WowUiParser.Parse(ownerPath, OwnerComponentSource, new InMemoryExternalResolver("C:/proj", brokenLessFiles));
        Assert.Equal(WowUiChangeClassification.ParseError, HotReloadStyleEvaluator.ClassifyChange(baseDoc, brokenLessDoc));
    }

    // =========================================================================
    // 2. Multi-Directory External Style Watching, Atomic Save & State Preservation
    // =========================================================================

    [Fact]
    public void WowUiStyleWatcher_MultiDirectoryExternalStyles_SwapsPreservingNodesInputTextAndFocus()
    {
        var proj = CreateTempProject();
        try
        {
            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new FakeTimeProvider();
            var theme = ThemeEngine.Resolve();
            var focusManager = new FocusManager(arena);

            var root = arena.CreateNode(ElementTag.Root, "Root");
            using var handle = session.Mount(new HotReloadMountOptions<OwnerEditorFixtureComponent>
            {
                Key = "OwnerMultiSource",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new OwnerEditorFixtureComponent()
            });

            var component = handle.Component;
            var originalNodes = CollectSubtreeNodes(arena, component.RootNode);

            // Simulate user typing into <input class="note"> and holding keyboard focus!
            arena.SetText(component.InputNode, "Unsaved plugin notes");
            Assert.True(focusManager.Focus(component.InputNode, FocusOrigin.Keyboard));
            Assert.Equal(component.InputNode, focusManager.FocusedNode);

            HotReloadStyleSwapEvent? lastSwap = null;
            using var watcher = new WowUiStyleWatcher<OwnerEditorFixtureComponent>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = proj.OwnerWowuiPath,
                ProjectRoot = proj.RootDir,
                ScopeId = OwnerEditorFixtureComponent.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                DebounceDelay = TimeSpan.FromMilliseconds(20),
                TimeProvider = time,
                EnableFileSystemWatcher = false,
                OnStyleSwapped = (_, swap) => lastSwap = swap
            });

            // Verify cross-directory dependency tracking
            Assert.True(PathListContains(watcher.WatchedStyleDependencies, proj.FieldsCssPath));
            Assert.True(PathListContains(watcher.WatchedStyleDependencies, proj.IndexLessPath));
            Assert.True(watcher.IsWatchingExternalStyle(proj.FieldsCssPath));
            Assert.True(watcher.IsWatchingExternalStyle(proj.IndexLessPath));
            Assert.True(PathListContains(watcher.WatchedDirectories, proj.OwnerDir));
            Assert.True(PathListContains(watcher.WatchedDirectories, proj.StylesDir));

            // 1. Edit index.less and drive via SimulateExternalStyleChange
            File.WriteAllText(proj.IndexLessPath, IndexLessInitial.Replace("#102030", "#1A2B3C", StringComparison.Ordinal));
            var cls1 = watcher.SimulateExternalStyleChange(proj.IndexLessPath);
            Assert.Equal(WowUiChangeClassification.StyleOnly, cls1);
            scheduler.FlushFrame();

            Assert.NotNull(lastSwap);
            Assert.Equal(1, watcher.SwapCount);
            Assert.Equal(1, handle.StyleSwapGeneration);
            Assert.Equal(0, handle.ReloadGeneration);
            Assert.Same(component, handle.Component);
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));

            // Verify merged cascade: height 40px (fields.css) + background #1A2B3C (index.less) + border-radius 14px (inline override)
            Assert.Equal(40f, arena.GetLayoutSpec(component.InputNode).Height, precision: 2);
            Assert.Equal(theme.Alias.PaddingSM, arena.GetLayoutSpec(component.InputNode).Padding.Left, precision: 2);
            Assert.Equal(ColorRgba.FromHex("#1A2B3C").Packed, arena.GetVisualStyle(component.InputNode).BackgroundRgba);
            Assert.Equal(14f, arena.GetVisualStyle(component.InputNode).BorderRadius, precision: 2);

            // Input text and focus MUST be 100% preserved!
            Assert.Equal("Unsaved plugin notes", arena.GetText(component.InputNode));
            Assert.Equal(component.InputNode, focusManager.FocusedNode);
            Assert.True((arena.GetState(component.InputNode) & ElementStateFlags.Focus) != 0);

            // 2. Atomic save pattern (temp file + File.Move overwrite) + debounced NotifyExternalFileChanged + FakeTimeProvider
            var atomicTemp = Path.Combine(proj.OwnerDir, "index.less.tmp");
            File.WriteAllText(atomicTemp, IndexLessInitial.Replace("#102030", "#234567", StringComparison.Ordinal));
            File.Move(atomicTemp, proj.IndexLessPath, overwrite: true);

            for (var i = 0; i < 4; i++)
            {
                Assert.True(watcher.NotifyExternalFileChanged(proj.IndexLessPath));
                time.Advance(TimeSpan.FromMilliseconds(10));
            }
            scheduler.FlushFrame();
            Assert.Equal(1, watcher.SwapCount);

            time.Advance(TimeSpan.FromMilliseconds(15));
            scheduler.FlushFrame();

            Assert.Equal(2, watcher.SwapCount);
            Assert.Equal(2, handle.StyleSwapGeneration);
            Assert.Equal(ColorRgba.FromHex("#234567").Packed, arena.GetVisualStyle(component.InputNode).BackgroundRgba);
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));
            Assert.Equal("Unsaved plugin notes", arena.GetText(component.InputNode));
            Assert.Equal(component.InputNode, focusManager.FocusedNode);

            // 3. Cross-directory edit to ../../styles/fields.css updates layout height while inline border-radius still wins!
            File.WriteAllText(proj.FieldsCssPath, FieldsCssInitial.Replace("height: 40px;", "height: 52px;", StringComparison.Ordinal));
            Assert.True(watcher.NotifyExternalFileChanged(proj.FieldsCssPath));
            time.Advance(TimeSpan.FromMilliseconds(25));
            scheduler.FlushFrame();

            Assert.Equal(3, watcher.SwapCount);
            Assert.Equal(52f, arena.GetLayoutSpec(component.InputNode).Height, precision: 2);
            Assert.Equal(14f, arena.GetVisualStyle(component.InputNode).BorderRadius, precision: 2);
            Assert.Equal(ColorRgba.FromHex("#234567").Packed, arena.GetVisualStyle(component.InputNode).BackgroundRgba);
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));
            Assert.Equal("Unsaved plugin notes", arena.GetText(component.InputNode));
            Assert.Equal(component.InputNode, focusManager.FocusedNode);
        }
        finally
        {
            CleanupTempDirectory(proj.RootDir);
        }
    }

    // =========================================================================
    // 3. Strict Dependency Isolation
    // =========================================================================

    [Fact]
    public void WowUiStyleWatcher_UnrelatedLessFileInSameDirectory_DoesNotTriggerReload()
    {
        var proj = CreateTempProject();
        try
        {
            var unrelatedLessPath = Path.Combine(proj.OwnerDir, "unrelated.less");
            var unusedCssPath = Path.Combine(proj.StylesDir, "unused.css");
            File.WriteAllText(unrelatedLessPath, ".other { color: #111111; }");
            File.WriteAllText(unusedCssPath, ".unused { width: 10px; }");

            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new FakeTimeProvider();
            var theme = ThemeEngine.Resolve();
            var root = arena.CreateNode(ElementTag.Root, "Root");

            using var handle = session.Mount(new HotReloadMountOptions<OwnerEditorFixtureComponent>
            {
                Key = "IsolationCheck",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new OwnerEditorFixtureComponent()
            });

            using var watcher = new WowUiStyleWatcher<OwnerEditorFixtureComponent>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = proj.OwnerWowuiPath,
                ProjectRoot = proj.RootDir,
                ScopeId = OwnerEditorFixtureComponent.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                DebounceDelay = TimeSpan.FromMilliseconds(15),
                TimeProvider = time,
                EnableFileSystemWatcher = false
            });

            Assert.False(watcher.IsWatchingExternalStyle(unrelatedLessPath));
            Assert.False(watcher.IsWatchingExternalStyle(unusedCssPath));

            // Edit unrelated .less file in the exact same directory -> strictly ignored!
            File.WriteAllText(unrelatedLessPath, ".other { color: #FF0000; }");
            Assert.False(watcher.NotifyExternalFileChanged(unrelatedLessPath));
            Assert.Equal(WowUiChangeClassification.Unchanged, watcher.SimulateExternalStyleChange(unrelatedLessPath));

            File.WriteAllText(unusedCssPath, ".unused { width: 99px; }");
            Assert.False(watcher.NotifyExternalFileChanged(unusedCssPath));

            time.Advance(TimeSpan.FromMilliseconds(100));
            scheduler.FlushFrame();

            Assert.Equal(0, watcher.SwapCount);
            Assert.Equal(0, handle.StyleSwapGeneration);
            Assert.Equal(0, handle.ReloadGeneration);
        }
        finally
        {
            CleanupTempDirectory(proj.RootDir);
        }
    }

    // =========================================================================
    // 4. External Style Error Rollback & Automatic Recovery
    // =========================================================================

    [Fact]
    public void WowUiStyleWatcher_ExternalLessError_RetainsPreviousStyleReportsExactFileAndLineAndRecovers()
    {
        var proj = CreateTempProject();
        try
        {
            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new FakeTimeProvider();
            var theme = ThemeEngine.Resolve();
            var root = arena.CreateNode(ElementTag.Root, "Root");

            using var handle = session.Mount(new HotReloadMountOptions<OwnerEditorFixtureComponent>
            {
                Key = "ErrorRollback",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new OwnerEditorFixtureComponent()
            });

            IReadOnlyList<HotReloadStyleDiagnostic>? capturedDiags = null;
            using var watcher = new WowUiStyleWatcher<OwnerEditorFixtureComponent>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = proj.OwnerWowuiPath,
                ProjectRoot = proj.RootDir,
                ScopeId = OwnerEditorFixtureComponent.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                TimeProvider = time,
                EnableFileSystemWatcher = false,
                OnDiagnostics = d => capturedDiags = d
            });

            // 1. Apply valid edit (#112233)
            File.WriteAllText(proj.IndexLessPath, IndexLessInitial.Replace("#102030", "#112233", StringComparison.Ordinal));
            Assert.Equal(WowUiChangeClassification.StyleOnly, watcher.SimulateExternalStyleChange(proj.IndexLessPath));
            scheduler.FlushFrame();
            Assert.Equal(1, watcher.SwapCount);
            Assert.Equal(ColorRgba.FromHex("#112233").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);

            // 2. Introduce unbalanced brace syntax error in index.less
            const string brokenBraceLess =
                "@pad: 8px;\n" +
                ".note {\n" +
                "    background: #FF0000;\n" +
                "    {\n";
            File.WriteAllText(proj.IndexLessPath, brokenBraceLess);
            Assert.Equal(WowUiChangeClassification.ParseError, watcher.SimulateExternalStyleChange(proj.IndexLessPath));
            scheduler.FlushFrame();

            Assert.NotNull(capturedDiags);
            Assert.Contains(capturedDiags!, d =>
                d.FilePath is not null &&
                d.FilePath.EndsWith("index.less", StringComparison.OrdinalIgnoreCase) &&
                d.Line >= 1);
            // Previous valid style (#112233) MUST remain intact on screen!
            Assert.Equal(ColorRgba.FromHex("#112233").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);
            Assert.Equal(1, watcher.SwapCount);

            // 3. Introduce undefined LESS variable on line 3 of index.less -> WOW012 at exact file & line 3
            capturedDiags = null;
            const string undefinedVarLess =
                "@pad: 8px;\n" +
                ".note {\n" +
                "    padding: @missingPad;\n" +
                "    background: #FF0000;\n" +
                "}\n";
            File.WriteAllText(proj.IndexLessPath, undefinedVarLess);
            Assert.Equal(WowUiChangeClassification.ParseError, watcher.SimulateExternalStyleChange(proj.IndexLessPath));
            scheduler.FlushFrame();

            Assert.NotNull(capturedDiags);
            var wow012 = Assert.Single(capturedDiags!, d => d.Code == "WOW012");
            Assert.NotNull(wow012.FilePath);
            Assert.EndsWith("index.less", wow012.FilePath!, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(3, wow012.Line);
            Assert.Equal(ColorRgba.FromHex("#112233").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);
            Assert.Equal(1, watcher.SwapCount);

            // 4. Fix index.less -> automatically recovers and applies new valid style (#335577)!
            File.WriteAllText(proj.IndexLessPath, IndexLessInitial.Replace("#102030", "#335577", StringComparison.Ordinal));
            Assert.Equal(WowUiChangeClassification.StyleOnly, watcher.SimulateExternalStyleChange(proj.IndexLessPath));
            scheduler.FlushFrame();

            Assert.Equal(2, watcher.SwapCount);
            Assert.Equal(ColorRgba.FromHex("#335577").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);
        }
        finally
        {
            CleanupTempDirectory(proj.RootDir);
        }
    }

    // =========================================================================
    // 5. Case Mismatch (WOW023) & Project Root Escape (WOW022)
    // =========================================================================

    [Fact]
    public void WowUiStyleWatcher_CaseMismatchAndProjectRootEscape_EmitWow023AndWow022AndRetainValidStyles()
    {
        var proj = CreateTempProject();
        try
        {
            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new FakeTimeProvider();
            var theme = ThemeEngine.Resolve();
            var root = arena.CreateNode(ElementTag.Root, "Root");

            using var handle = session.Mount(new HotReloadMountOptions<OwnerEditorFixtureComponent>
            {
                Key = "PathValidation",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new OwnerEditorFixtureComponent()
            });

            IReadOnlyList<HotReloadStyleDiagnostic>? capturedDiags = null;
            using var watcher = new WowUiStyleWatcher<OwnerEditorFixtureComponent>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = proj.OwnerWowuiPath,
                ProjectRoot = proj.RootDir,
                ScopeId = OwnerEditorFixtureComponent.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                TimeProvider = time,
                EnableFileSystemWatcher = false,
                OnDiagnostics = d => capturedDiags = d
            });

            // Establish an active valid hot-swapped style (#1A2B3C)
            File.WriteAllText(proj.IndexLessPath, IndexLessInitial.Replace("#102030", "#1A2B3C", StringComparison.Ordinal));
            Assert.Equal(WowUiChangeClassification.StyleOnly, watcher.SimulateExternalStyleChange(proj.IndexLessPath));
            scheduler.FlushFrame();
            Assert.Equal(1, watcher.SwapCount);
            Assert.Equal(ColorRgba.FromHex("#1A2B3C").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);

            // 1. Casing mismatch: ./Index.less vs ./index.less -> WOW023, valid style retained!
            var caseMismatchWowui = OwnerComponentSource.Replace("./index.less", "./Index.less", StringComparison.Ordinal);
            Assert.Equal(WowUiChangeClassification.ParseError, watcher.ProcessSourceChange(caseMismatchWowui));
            scheduler.FlushFrame();

            Assert.NotNull(capturedDiags);
            Assert.Contains(capturedDiags!, d => d.Code == "WOW023");
            Assert.Equal(ColorRgba.FromHex("#1A2B3C").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);
            Assert.Equal(1, watcher.SwapCount);

            // 2. Project root escape: ../../../outside.css -> WOW022, valid style retained!
            capturedDiags = null;
            var escapeWowui = OwnerComponentSource.Replace("../../styles/fields.css", "../../../outside.css", StringComparison.Ordinal);
            Assert.Equal(WowUiChangeClassification.ParseError, watcher.ProcessSourceChange(escapeWowui));
            scheduler.FlushFrame();

            Assert.NotNull(capturedDiags);
            Assert.Contains(capturedDiags!, d => d.Code == "WOW022");
            Assert.Equal(ColorRgba.FromHex("#1A2B3C").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);
            Assert.Equal(1, watcher.SwapCount);

            // 3. Restore valid imports with updated style -> recovers cleanly!
            File.WriteAllText(proj.IndexLessPath, IndexLessInitial.Replace("#102030", "#2E6B4E", StringComparison.Ordinal));
            Assert.Equal(WowUiChangeClassification.StyleOnly, watcher.ProcessSourceChange(OwnerComponentSource));
            scheduler.FlushFrame();

            Assert.Equal(2, watcher.SwapCount);
            Assert.Equal(ColorRgba.FromHex("#2E6B4E").Packed, arena.GetVisualStyle(handle.Component.InputNode).BackgroundRgba);
        }
        finally
        {
            CleanupTempDirectory(proj.RootDir);
        }
    }

    // =========================================================================
    // 6. C+D @component Live Template Patching (+ Simultaneous External Style)
    // =========================================================================

    [Fact]
    public void WowUiStyleWatcher_ComponentDeclarationTemplatePatch_UpdatesTextClassAndExternalStyleInPlace()
    {
        var proj = CreateTempProject();
        try
        {
            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new FakeTimeProvider();
            var theme = ThemeEngine.Resolve();
            var focusManager = new FocusManager(arena);
            var root = arena.CreateNode(ElementTag.Root, "Root");

            using var handle = session.Mount(new HotReloadMountOptions<OwnerEditorFixtureComponent>
            {
                Key = "TemplatePatchCPlusD",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new OwnerEditorFixtureComponent()
            });

            var component = handle.Component;
            var originalNodes = CollectSubtreeNodes(arena, component.RootNode);
            arena.SetText(component.InputNode, "Draft survives template patch");
            Assert.True(focusManager.Focus(component.InputNode, FocusOrigin.Keyboard));

            HotReloadTemplatePatchEvent? lastPatch = null;
            using var watcher = new WowUiStyleWatcher<OwnerEditorFixtureComponent>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = proj.OwnerWowuiPath,
                ProjectRoot = proj.RootDir,
                ScopeId = OwnerEditorFixtureComponent.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                TimeProvider = time,
                EnableFileSystemWatcher = false,
                EnableLiveTemplatePatch = true,
                OnTemplatePatched = evt => lastPatch = evt
            });

            // 1. In-place static text + static class patch on C+D @component without rebuilding nodes
            var patchedV1 = OwnerComponentSource
                .Replace("<text class=\"title\">Owner Draft</text>", "<text class=\"title accent\">Plugin Notes</text>", StringComparison.Ordinal)
                .Replace("<button class=\"save-btn\">Save</button>", "<button class=\"save-btn primary\">Publish</button>", StringComparison.Ordinal);

            Assert.Equal(WowUiChangeClassification.Structural, watcher.ProcessSourceChange(patchedV1));
            scheduler.FlushFrame();

            Assert.NotNull(lastPatch);
            Assert.Equal(2, lastPatch!.Value.TextUpdatedNodes);
            Assert.Equal(2, lastPatch.Value.ClassUpdatedNodes);
            Assert.False(lastPatch.Value.AlsoSwappedStyles);
            Assert.Equal(1, handle.TemplatePatchGeneration);
            Assert.Equal(0, handle.ReloadGeneration);
            Assert.Same(component, handle.Component);
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));

            Assert.Equal("Plugin Notes", arena.GetText(component.TitleNode));
            Assert.Equal("Publish", arena.GetText(component.SaveButtonNode));
            Assert.Contains(CssAtomRegistry.Intern("accent"), arena.GetClassAtoms(component.TitleNode));
            Assert.Contains(CssAtomRegistry.Intern("primary"), arena.GetClassAtoms(component.SaveButtonNode));
            Assert.Equal("Draft survives template patch", arena.GetText(component.InputNode));
            Assert.Equal(component.InputNode, focusManager.FocusedNode);

            // Event listeners on patched button remain wired!
            _ = arena.DispatchEvent(component.SaveButtonNode, EventKind.Click);
            Assert.Equal(1, component.SaveClickCount);

            // 2. Simultaneous external index.less change + C+D template text/class edit -> StyleChanged == true!
            File.WriteAllText(proj.IndexLessPath, IndexLessInitial.Replace("#102030", "#445566", StringComparison.Ordinal));
            var patchedV2 = patchedV1
                .Replace("<button class=\"save-btn primary\">Publish</button>", "<button class=\"save-btn danger\">Save Now</button>", StringComparison.Ordinal);

            Assert.Equal(WowUiChangeClassification.Structural, watcher.ProcessSourceChange(patchedV2));
            scheduler.FlushFrame();

            Assert.Equal(2, handle.TemplatePatchGeneration);
            Assert.Equal(0, handle.ReloadGeneration);
            Assert.True(lastPatch!.Value.AlsoSwappedStyles);
            Assert.Equal(1, lastPatch.Value.TextUpdatedNodes);
            Assert.Equal(1, lastPatch.Value.ClassUpdatedNodes);
            Assert.Equal(1, watcher.SwapCount);

            Assert.Equal("Save Now", arena.GetText(component.SaveButtonNode));
            Assert.Contains(CssAtomRegistry.Intern("danger"), arena.GetClassAtoms(component.SaveButtonNode));
            Assert.DoesNotContain(CssAtomRegistry.Intern("primary"), arena.GetClassAtoms(component.SaveButtonNode));
            Assert.Equal(ColorRgba.FromHex("#445566").Packed, arena.GetVisualStyle(component.InputNode).BackgroundRgba);
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));
            Assert.Equal("Draft survives template patch", arena.GetText(component.InputNode));
            Assert.Equal(component.InputNode, focusManager.FocusedNode);

            _ = arena.DispatchEvent(component.SaveButtonNode, EventKind.Click);
            Assert.Equal(2, component.SaveClickCount);
        }
        finally
        {
            CleanupTempDirectory(proj.RootDir);
        }
    }
}
