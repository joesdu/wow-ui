using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.ArcDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.LiveMarkdown;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Router;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Pre-release comprehensive audit regression suite (<c>AUDIT-02b</c>..<c>AUDIT-02d</c>):
/// verifies 64-bit pagination &amp; slider tick overflow guards, non-nullable generic radio groups,
/// inward precision rounding bounds, dynamic keyed-list / slot updates without spurious remounts,
/// chart <c>NaN</c>/<c>Infinity</c> safety, barcode RGBA/Latin-1/ECI/QR exports, secure storage
/// namespace isolation &amp; entropy binding, <c>position: sticky</c> hit-testing &amp; overlay anchoring,
/// nested router pattern combination &amp; external history sync, streaming Markdown link-definition reuse,
/// and <c>.wowui</c> compiler/LSP raw &amp; verbatim string handling.
/// </summary>
public sealed class Audit02ComprehensiveRegressionTests
{
    private sealed record KeyedRow(int Id, string Label);

    private static readonly ArcRadioOption<int>[] IntRadioOptions =
    [
        new(0, "Zero"),
        new(1, "One")
    ];

    private static readonly ArcRadioCardOption<int>[] IntRadioCardOptions =
    [
        new(0, "Card Zero"),
        new(1, "Card One")
    ];

    private static readonly ChartWordDatum[] NonFiniteWords =
    [
        new("Alpha", double.NaN, "G1"),
        new("Beta", double.PositiveInfinity, "G1"),
        new("Gamma", 42.0, "G1")
    ];

    private static readonly ChartGraphNode[] GraphNodes =
    [
        new("n1", "Source", "Cat"),
        new("n2", "Sink", "Cat")
    ];

    private static readonly ChartGraphEdge[] NonFiniteEdges =
    [
        new("n1", "n2", "edge", double.NaN)
    ];

    private static readonly double[] OutlierHistogramValues = [0.0, 0.0, 1.0, 1.0, 1e12];

    private static readonly double[] ExtremeViolinSamples = [1e307, 1.2e307, 1.4e307, 1.6e307];

    private static readonly ChartViolinSeries[] MultiSeriesViolin =
    [
        new("Q1", ExtremeViolinSamples, "SeriesA"),
        new("Q1", ExtremeViolinSamples, "SeriesB")
    ];

    private static readonly ChartBoxDatum[] MultiSeriesBoxesWithNaN =
    [
        new("Q1", 10, 20, 30, 40, 50, "S1"),
        new("Q1", 15, 25, 35, 45, 55, "S2"),
        new("Q1", double.NaN, 20, 30, 40, 50, "S1")
    ];

    private static readonly double[] BulletRangesWithNaN = [double.NaN, 100.0, 200.0];
    private static readonly double[] BulletMeasuresWithNaN = [double.NaN, 140.0];

    private static readonly ChartBulletDatum[] BulletWithNaN =
    [
        new("Revenue", BulletRangesWithNaN, BulletMeasuresWithNaN, 180.0)
    ];

    private static readonly ChartHierarchyNode ExtremePackingRoot = new(
        "root",
        "Root",
        0.0,
        [
            new ChartHierarchyNode("c1", "HugeA", 1e40),
            new ChartHierarchyNode("c2", "HugeB", 5e39),
            new ChartHierarchyNode("c3", "HugeC", 2e39)
        ]);

    [Fact]
    public void ComponentLibraries_PaginationOverflow_NonNullableRadios_RoundingBounds_DynamicSlots_AndChartNaN_AllSafe()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "AuditCompRoot");

        // 1. ArcPagination 64-bit exact TotalPages & int.MaxValue overflow safety
        var arcPager24 = new ArcPagination { TotalItems = 16_777_217, PageSize = 1 };
        Assert.Equal(16_777_217, arcPager24.TotalPages);

        var arcPagerMax = new ArcPagination { TotalItems = int.MaxValue, PageSize = 1, CurrentPage = int.MaxValue };
        Assert.Equal(int.MaxValue, arcPagerMax.TotalPages);
        Assert.Contains("2147483647-2147483647", arcPagerMax.PageSummaryText, StringComparison.Ordinal);
        arcPagerMax.GoNext();
        arcPagerMax.JumpNext();
        Assert.Equal(int.MaxValue, arcPagerMax.ActivePage);

        // 2. ArcRulerSlider extreme span / step does not overflow int
        var ruler = new ArcRulerSlider { Min = 0.0, Max = 1e10, MajorStep = 1.0 };
        ruler.Mount(arena, root);
        scheduler.FlushFrame();
        ruler.Unmount(arena);

        // 3. ArcRadioGroup<int> & ArcRadioCards<int> unselected state vs explicit 0 selection
        int? pickedRadio = null;
        var radioGroup = new ArcRadioGroup<int>
        {
            Options = IntRadioOptions,
            OnChange = v => pickedRadio = v
        };
        Assert.False(radioGroup.HasValue);
        Assert.True(radioGroup.SelectIndex(0));
        Assert.True(radioGroup.HasValue);
        Assert.Equal(0, pickedRadio);

        int? pickedCard = null;
        var radioCards = new ArcRadioCards<int>
        {
            Options = IntRadioCardOptions,
            OnChange = v => pickedCard = v
        };
        Assert.False(radioCards.HasValue);
        Assert.True(radioCards.SelectIndex(0));
        Assert.True(radioCards.HasValue);
        Assert.Equal(0, pickedCard);

        // 4. ArcScrubInput & AntInputNumber inward precision bounds + extreme Precision/DecimalValue safety
        var scrub = new ArcScrubInput { Min = 0.04, Max = 0.96, Precision = 1 };
        scrub.SetClampedValue(1.0);
        Assert.Equal(0.9, scrub.Value, precision: 6);
        scrub.SetClampedValue(0.0);
        Assert.Equal(0.1, scrub.Value, precision: 6);

        var antNum = new AntInputNumber { Min = 0.04, Max = 0.96, Precision = 1, Value = 1.0 };
        Assert.Equal(0.9, antNum.Value!.Value, precision: 6);
        Assert.Equal("0.9", antNum.FormattedText);
        antNum.Precision = 50;
        Assert.NotEmpty(antNum.FormattedText);
        var hugeNum = new AntInputNumber { Value = 1e40 };
        Assert.Null(hugeNum.DecimalValue);

        // 5. ArcFormSchemaRenderer duplicate diagnostic messages do not crash KeyedListReconciler
        var dupSchema = new ArcFormSchema
        {
            Title = "Dup",
            Fields =
            [
                new ArcFormFieldSchema { Key = "email", Label = "E1" },
                new ArcFormFieldSchema { Key = "email", Label = "E2" },
                new ArcFormFieldSchema { Key = "email", Label = "E3" }
            ]
        };
        var schemaRenderer = new ArcFormSchemaRenderer { Schema = dupSchema, ShowDiagnostics = true };
        schemaRenderer.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.True(schemaRenderer.Diagnostics.Count >= 2);
        schemaRenderer.Unmount(arena);

        // 6. ArcTabs untracked slot mounting does not remount active pane when child signal mutates
        var childSig = new Signal<int>(0, scheduler);
        var paneMountCount = 0;
        WowSlot paneSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag bag) =>
        {
            paneMountCount++;
            var txt = ctx.CreateElement(ElementTag.Text, "pane-txt");
            ctx.AttachChild(parent, txt, insertBefore);
            var localArena = ctx.Arena;
            bag.Add(new ReactiveEffect(() => localArena.SetText(txt, $"Count={childSig.Value}"), scheduler));
        };
        var arcTabs = new ArcTabs
        {
            Items =
            [
                new ArcTabItem("t1", "Tab 1", Content: paneSlot),
                new ArcTabItem("t2", "Tab 2")
            ]
        };
        arcTabs.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(1, paneMountCount);
        childSig.Value = 42;
        scheduler.FlushFrame();
        Assert.Equal(1, paneMountCount); // Must NOT remount active pane!
        // Updating inactive tab badge while keeping active tab Content delegate identical also preserves mounted pane
        arcTabs.Items =
        [
            new ArcTabItem("t1", "Tab 1", Content: paneSlot),
            new ArcTabItem("t2", "Tab 2 Updated", Badge: "9")
        ];
        scheduler.FlushFrame();
        Assert.Equal(1, paneMountCount);
        arcTabs.Unmount(arena);

        // 7. AntFormItem runtime Controller replacement migrates registration cleanly
        var ctrl1 = new AntFormController();
        var ctrl2 = new AntFormController();
        var formItem = new AntFormItem<string>
        {
            Name = "user",
            Controller = ctrl1,
            ValueGetter = static () => string.Empty,
            Rules = [new FormRule<string>(static v => string.IsNullOrEmpty(v) ? AntValidationResult.Error("Required") : AntValidationResult.Ok, isRequired: true)]
        };
        formItem.Mount(arena, root);
        Assert.False(ctrl1.Validate());
        formItem.Controller = ctrl2;
        Assert.True(ctrl1.Validate()); // Unregistered from ctrl1
        Assert.False(ctrl2.Validate()); // Migrated to ctrl2
        formItem.Unmount(arena);

        // 8. AntList custom RenderItem updates on same-key item replacement & XBubbleList attachment chip updates
        var list = new AntList<KeyedRow, int>
        {
            KeySelector = static r => r.Id,
            Items = [new KeyedRow(1, "Initial")],
            RenderItem = static (KeyedRow item, int _, ref ComponentMountContext c, NodeId p, ref DisposableBag _) =>
            {
                _ = c.CreateText(p, item.Label, "custom-row-txt");
            }
        };
        list.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Contains("Initial", CollectSubtreeText(arena, list.RootNode), StringComparison.Ordinal);
        list.Items = [new KeyedRow(1, "ReplacedSameKey")];
        scheduler.FlushFrame();
        Assert.Contains("ReplacedSameKey", CollectSubtreeText(arena, list.RootNode), StringComparison.Ordinal);
        list.Unmount(arena);

        using var bubbles = new XBubbleList
        {
            Items =
            [
                new XChatMessage("m1", default, "Hi", Attachments: [new XAttachmentItem("att-1", "draft.bin", 0)])
            ]
        };
        bubbles.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Contains("draft.bin", CollectSubtreeText(arena, bubbles.RootNode), StringComparison.Ordinal);
        bubbles.Items =
        [
            new XChatMessage("m1", default, "Hi", Attachments: [new XAttachmentItem("att-1", "final.pdf", 2048)])
        ];
        scheduler.FlushFrame();
        Assert.Contains("final.pdf", CollectSubtreeText(arena, bubbles.RootNode), StringComparison.Ordinal);
        bubbles.Unmount(arena);

        // 9. Web3CryptoInput decimal overflow safety & AdmSlider bounds re-clamp
        using var crypto = new Web3CryptoInput
        {
            SelectedToken = Web3Tokens.All[0],
            Value = "1000000000000000000000000000"
        };
        Assert.Equal(decimal.MaxValue, crypto.EstimatedUsdValue);

        using var admSlider = new AdmSlider { Min = 0f, Max = 100f, Value = 80f, Ticks = true };
        admSlider.Max = 50f;
        Assert.Equal(50f, admSlider.Value);
        admSlider.Max = 1e10f;
        admSlider.Mount(arena, root);
        scheduler.FlushFrame();
        admSlider.Unmount(arena);

        // 10. Charts NaN / Infinity / extreme double geometry safety
        ChartCanvasBase[] charts =
        [
            new WordCloudChart { Data = NonFiniteWords },
            new FlowGraph { Nodes = GraphNodes, Edges = NonFiniteEdges },
            new NetworkGraph { Nodes = GraphNodes, Edges = NonFiniteEdges, Iterations = 10 },
            new HistogramChart { Values = OutlierHistogramValues },
            new ViolinChart { SeriesData = MultiSeriesViolin },
            new BoxChart { Data = MultiSeriesBoxesWithNaN },
            new BulletChart { Data = BulletWithNaN },
            new CirclePackingChart { Root = ExtremePackingRoot }
        ];

        for (var i = 0; i < charts.Length; i++)
        {
            using var chart = charts[i];
            chart.Mount(arena, root);
            scheduler.FlushFrame();
            for (var l = 0; l < chart.LastRenderedLayers.Count; l++)
            {
                var layer = chart.LastRenderedLayers[l];
                Assert.True(float.IsFinite(layer.StrokeWidth), $"Non-finite StrokeWidth in {chart.GetType().Name} layer {l}.");
                var path = layer.Path;
                if (path is null) continue;
                var pts = path.Points;
                for (var p = 0; p < pts.Length; p++)
                {
                    Assert.True(float.IsFinite(pts[p]), $"Non-finite point in {chart.GetType().Name} layer {l}.");
                }
            }
            chart.Unmount(arena);
        }
    }

    [Fact]
    public async Task Barcodes_SecureStorage_StickyHitTest_Router_AndStreamingMarkdown_AuditRegressionsPass()
    {
        // 1. Barcode ColorRgba PNG channel order (opaque black must not have Alpha=0), SVG custom colors, DataMatrix Latin-1 vs UTF-8 ECI, and QR validation
        var antBar = new AntBarcode
        {
            Value = "WOW-2027",
            Symbology = BarcodeSymbology.Code128,
            Color = new ColorRgba(0, 0, 0, 255),
            BgColor = new ColorRgba(255, 255, 255, 255)
        };
        var pngBytes = antBar.ExportPng(scalePxPerModule: 2);
        Assert.True(pngBytes.Length > 80);
        var svg = antBar.ExportSvg();
        Assert.Contains("#000000", svg, StringComparison.OrdinalIgnoreCase);

        var encodedRes = BarcodeEncoder.Encode("WOW-2027", new BarcodeEncodeOptions(BarcodeSymbology.Code128));
        var directColorPng = encodedRes.ToPng(2, 2, new ColorRgba(0, 0, 0, 255), new ColorRgba(255, 255, 255, 255));
        var directUintPng = encodedRes.ToPng(2, 2, 0x000000FFu, 0xFFFFFFFFu);
        Assert.Equal(directUintPng, directColorPng);

        Assert.True(DataMatrixEncoder.TryEncode("Café", out var dmLatin1, out var dmLatin1Size, out _));
        Assert.True(dmLatin1Size >= 10 && dmLatin1.Length == dmLatin1Size * dmLatin1Size);
        Assert.True(DataMatrixEncoder.TryEncode("中文", out var dmUtf8, out var dmUtf8Size, out _));
        Assert.True(dmUtf8Size >= 12 && dmUtf8.Length == dmUtf8Size * dmUtf8Size);

        var qrNoProvider = BarcodeEncoder.Encode("HELLO", new BarcodeEncodeOptions(BarcodeSymbology.QrCode));
        Assert.False(qrNoProvider.IsValid);

        // 2. SecureStorage namespace delimiter isolation & AdditionalEntropy cryptographic envelope
        var memStore = new InMemorySecureStorage();
        _ = await memStore.SetAsync("b|c", "secret-1", new SecureStorageOptions(ServiceNamespace: "a"));
        _ = await memStore.SetAsync("c", "secret-2", new SecureStorageOptions(ServiceNamespace: "a|b"));
        Assert.Equal("secret-1", (await memStore.GetAsync("b|c", new SecureStorageOptions(ServiceNamespace: "a"))).Value);
        Assert.Equal("secret-2", (await memStore.GetAsync("c", new SecureStorageOptions(ServiceNamespace: "a|b"))).Value);
        Assert.Equal(1, await memStore.ClearAsync(new SecureStorageOptions(ServiceNamespace: "a")));
        Assert.Equal("secret-2", (await memStore.GetAsync("c", new SecureStorageOptions(ServiceNamespace: "a|b"))).Value);

        byte[] plain = [10, 20, 30, 40];
        byte[] ent1 = [1, 2, 3];
        byte[] ent2 = [1, 2, 4];
        var wrapped = SecureStorageDefaults.WrapWithOptionalEntropy(plain, ent1, "svc:key");
        Assert.False(SecureStorageDefaults.TryUnwrapOptionalEntropy(wrapped, [], "svc:key", out _, out var missingEntStatus));
        Assert.Equal(SecureStorageStatus.DecryptionFailed, missingEntStatus);
        Assert.False(SecureStorageDefaults.TryUnwrapOptionalEntropy(wrapped, ent2, "svc:key", out _, out var wrongEntStatus));
        Assert.Equal(SecureStorageStatus.DecryptionFailed, wrongEntStatus);
        Assert.True(SecureStorageDefaults.TryUnwrapOptionalEntropy(wrapped, ent1, "svc:key", out var unwrapped, out _));
        Assert.Equal(plain, unwrapped);

        // 3. PositionType.Sticky HitTest & OverlayPositioner.ComputeNodeViewportRect parity after scroll
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "StickyRoot");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.Width = 300f;
        rootSpec.Height = 200f;
        rootSpec.HasExplicitWidth = true;
        rootSpec.HasExplicitHeight = true;

        var scrollerNode = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        ref var scrollerSpec = ref arena.GetLayoutSpec(scrollerNode);
        scrollerSpec.Width = 300f;
        scrollerSpec.Height = 200f;
        scrollerSpec.HasExplicitWidth = true;
        scrollerSpec.HasExplicitHeight = true;
        LayoutStyleTable.Edit(arena, scrollerNode).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, scrollerNode);

        var stickyHeader = arena.CreateNode(ElementTag.Button, "StickyHeader");
        ref var stickySpec = ref arena.GetLayoutSpec(stickyHeader);
        stickySpec.Width = 300f;
        stickySpec.Height = 40f;
        stickySpec.HasExplicitWidth = true;
        stickySpec.HasExplicitHeight = true;
        ref var stickyExt = ref LayoutStyleTable.Edit(arena, stickyHeader);
        stickyExt.Position = PositionType.Sticky;
        stickyExt.InsetTop = LayoutLength.Px(0f);
        arena.AppendChild(scrollerNode, stickyHeader);

        var tallBody = arena.CreateNode(ElementTag.Div, "TallBody");
        ref var bodySpec = ref arena.GetLayoutSpec(tallBody);
        bodySpec.Width = 300f;
        bodySpec.Height = 800f;
        bodySpec.HasExplicitWidth = true;
        bodySpec.HasExplicitHeight = true;
        arena.AppendChild(scrollerNode, tallBody);

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 300f, 200f);
        LayoutStyleTable.SetScrollOffset(arena, scrollerNode, 0f, 200f);

        var stickyVp = OverlayPositioner.ComputeNodeViewportRect(arena, stickyHeader);
        Assert.Equal(0f, stickyVp.Y, precision: 1);
        Assert.Equal(stickyHeader, LayoutStacking.HitTest(arena, root, 40f, 15f));

        // 4. RouteLocation.CombinePatterns leading '/' child pattern & WowRouter External redirect/cancel history sync
        Assert.Equal("/dashboard/settings", RouteLocation.CombinePatterns("/dashboard", "/settings"));

        var scheduler = new ReactiveScheduler();
        var replacedUrls = new List<string>();
        using var bridge = new BrowserHistoryBridgeAdapter(
            readInitialLocation: static () => "/home",
            pushState: static _ => { },
            replaceState: replacedUrls.Add,
            go: static _ => { });
        var table = new RouteTableBuilder()
            .Map("/home", static () => new DummyRouteView())
            .Map("/dashboard", static () => new DummyRouteView(), d => d.Children(c =>
            {
                c.Map("/settings", static () => new DummyRouteView(), r => r.Name("dash-settings"));
            }))
            .MapRedirect("/legacy", "/home")
            .Map("/blocked", static () => new DummyRouteView(), r => r.CanActivate(_ => NavigationGuardResult.Cancel("blocked")))
            .Build();

        using (var router = new WowRouter(table, bridge, scheduler: scheduler))
        {
            var namedRes = await router.NavigateByNameAsync("dash-settings");
            Assert.Equal(NavigationStatus.Succeeded, namedRes.Status);
            Assert.Equal("/dashboard/settings", router.CurrentLocation.Value.Path);

            // External popstate onto redirect route updates History to redirected target
            replacedUrls.Clear();
            bridge.NotifyPopState("/legacy");
            Assert.Equal("/home", router.CurrentLocation.Value.Path);
            Assert.Equal("/home", bridge.Entries[bridge.Index]);
            Assert.Contains("/home", replacedUrls);

            // External popstate cancelled by guard restores History back to current route
            replacedUrls.Clear();
            bridge.NotifyPopState("/blocked");
            Assert.Equal("/home", router.CurrentLocation.Value.Path);
            Assert.Equal("/home", bridge.Entries[bridge.Index]);
            Assert.Contains("/home", replacedUrls);
        }

        // 5. MarkdownStreamingParser preserves prefix reuse with blockquote link definition & rejects paragraph continuation link def
        var md = new MarkdownStreamingParser();
        md.AppendChunk("> [docs]: https://wowui.dev\n\nFirst paragraph.\n\n");
        md.AppendChunk("Second [docs] paragraph.\n");
        Assert.True(md.ReusedPrefixBlockCount >= 1);
        Assert.True(md.Document.LinkDefinitions.ContainsKey("docs"));

        var mdPara = new MarkdownStreamingParser();
        mdPara.AppendChunk("Hello world\n[notdef]: https://example.com\n");
        Assert.False(mdPara.Document.LinkDefinitions.ContainsKey("notdef"));
    }

    [Fact]
    public void Compiler_Parser_Emitter_AndFormatter_HandleTrailingBackslashAttributes_RawInterpolatedInpc_AndCommentSignals()
    {
        var source = """"
@namespace AuditTest;

@component SampleAuditComp(
  MyVm? Vm = null
) {
  // Example comment: Signal<string> PlainText
  public string PlainText { get; set; } = "Hello";
  private string _raw = $@"C:\temp\";

  return (
    <div data-dir="C:\Temp\" data-dir2="C:\Temp\\">
      <input bind:value={PlainText} />
      @for (var p in new[] { @"C:\", @"D:\" }; key: p) {
        <text>{p}</text>
      }
      <text>{$"""User: {Vm.Name}"""}</text>
      <text>{$$"""{"role": "{{Vm.Role}}"}"""}</text>
    </div>
  );
}
"""";

        var parsed = WowUiParser.Parse("SampleAuditComp.wowui", source);
        Assert.DoesNotContain(parsed.Diagnostics, static d => d.Severity == WowDiagnosticSeverity.Error);

        var emitted = WowUiCodeEmitter.EmitComponentCode(parsed);
        Assert.DoesNotContain("PlainText.Value", emitted, StringComparison.Ordinal);
        Assert.Contains("\"Name\"", emitted, StringComparison.Ordinal);
        Assert.Contains("\"Role\"", emitted, StringComparison.Ordinal);

        // Formatter preserves @$"C:\dir\" + "x" and multi-line raw string interior whitespace untouched
        var unformatted = "@namespace AuditFmt;\n<script>\nvar a = @$\"C:\\dir\\\"+\"x\";\nvar raw = \"\"\"\n    indented   +   preserved\n\"\"\";\n</script>\n<template><div /></template>\n";
        var fmtDoc = WowUiParser.Parse("AuditFmt.wowui", unformatted);
        var fmtEdits = WowUiFormatter.FormatDocument(new IncrementalTextBuffer(unformatted), fmtDoc, new LspFormattingOptions(2, true));
        // Only the operator line (`var a = @$"C:\dir\"+"x";`) should be edited; the multi-line raw string interior must have zero edits!
        var singleEdit = Assert.Single(fmtEdits);
        Assert.Equal("var a = @$\"C:\\dir\\\" + \"x\";", singleEdit.NewText.Trim());
    }

    private static string CollectSubtreeText(NodeArena arena, NodeId node)
    {
        if (node.IsNone || !arena.IsAlive(node)) return string.Empty;
        var sb = new System.Text.StringBuilder();
        Walk(arena, node, sb);
        return sb.ToString();

        static void Walk(NodeArena a, NodeId n, System.Text.StringBuilder b)
        {
            var t = a.GetText(n);
            if (!string.IsNullOrEmpty(t)) b.Append(t).Append(' ');
            var ch = a.GetTopology(n).FirstChild;
            while (!ch.IsNone)
            {
                Walk(a, ch, b);
                ch = a.GetTopology(ch).NextSibling;
            }
        }
    }

    private sealed class DummyRouteView : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
            => ctx.CreateElement(ElementTag.Div, "route-view");
    }
}
