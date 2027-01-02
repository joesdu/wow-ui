using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Reporting;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for <see cref="WowUI.Reporting"/> (GitHub Issue #53 / <c>FEAT-53</c>):
/// banded report definition &amp; source-generated AOT JSON round-trip, zero-reflection POCO/dictionary data sources,
/// parameters, filter/sort/multi-level grouping, built-in &amp; custom aggregations, conditional visibility, subreports,
/// automatic multi-page pagination with repeating page headers/footers &amp; two-pass <c>[TotalPages]</c>,
/// <see cref="ReportViewer"/> PDF/XLSX/HTML/CSV/PNG export &amp; printing, and <see cref="ReportDesigner"/> drag/edit/undo/redo.
/// </summary>
public sealed class ReportingEngineAndDesignerTests
{
    private sealed record OrderLine(string ItemName, int Qty, double Price);

    private sealed record PurchaseOrder(
        string Region,
        string OrderNo,
        double Amount,
        bool Approved,
        IReadOnlyList<OrderLine> Lines);

    [Fact]
    public void BandedReport_Grouping_CustomAggregations_PocoSubreports_ConditionalVisibility_AndMultiPageTotalPages_RenderAndExportConsistently()
    {
        var orders = new List<PurchaseOrder>();
        // 36 orders across East & West to trigger multi-page A5 pagination with repeating headers & footers
        for (var i = 1; i <= 36; i++)
        {
            var region = i <= 18 ? "East" : "West";
            var amt = i * 100.0;
            orders.Add(new PurchaseOrder(
                Region: region,
                OrderNo: $"PO-{i:000}",
                Amount: amt,
                Approved: i % 2 == 0,
                Lines: [new OrderLine($"Part-{i}A", 2, amt * 0.5)]));
        }

        // Add one filtered-out order (Amount == 0) to verify FilterExpression excludes it
        orders.Add(new PurchaseOrder("East", "PO-ZERO", 0.0, false, []));

        var typedSource = new TypedReportDataSource<PurchaseOrder>(orders)
            .Field("Region", o => o.Region)
            .Field("OrderNo", o => o.OrderNo)
            .Field("Amount", o => o.Amount)
            .Field("Approved", o => o.Approved)
            .Subreport("Lines", o => o.Lines, child => child
                .Field("ItemName", l => l.ItemName)
                .Field("Qty", l => l.Qty)
                .Field("Price", l => l.Price));

        var subReport = new ReportDefinition
        {
            Name = "OrderLinesSub",
            Title = "Lines"
        };
        subReport.GetOrCreateBand(ReportBandKind.Detail, 5f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 4f,
            YMm = 0.5f,
            WidthMm = 80f,
            HeightMm = 4f,
            Expression = "'Line: ' + [ItemName] + ' x' + [Qty]"
        });

        var def = new ReportDefinition
        {
            Name = "RegionalPurchaseReport",
            Title = "Regional Purchase Orders",
            PaperKind = PrintPaperKind.A5,
            Orientation = PrintOrientation.Portrait,
            FilterExpression = "[Amount] > 0",
            Sorts = [new ReportSortRule { FieldName = "Amount", Direction = ReportSortDirection.Ascending }],
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["OrgName"] = "WowUI ERP",
                ["VipThreshold"] = "3000"
            }
        };

        def.GetOrCreateBand(ReportBandKind.ReportHeader, 9f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 110f,
            HeightMm = 6f,
            Expression = "@OrgName + ' Ledger'",
            Style = new ReportElementStyle { FontSizePt = 12f, Bold = true }
        });

        def.GetOrCreateBand(ReportBandKind.PageHeader, 7f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Text,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 110f,
            HeightMm = 5f,
            Text = "COL: ORDER_NO | AMOUNT | STATUS",
            Style = new ReportElementStyle { Bold = true }
        });

        def.Groups.Add(new ReportGroupDefinition
        {
            GroupField = "Region",
            SortDirection = ReportSortDirection.Ascending,
            HeaderBand = new ReportBandDefinition
            {
                Kind = ReportBandKind.GroupHeader,
                HeightMm = 7f,
                Elements =
                [
                    new ReportElementDefinition
                    {
                        Kind = ReportElementKind.Field,
                        XMm = 0f,
                        YMm = 1f,
                        WidthMm = 100f,
                        HeightMm = 5f,
                        Expression = "'GROUP=' + [GroupKey] + ' (' + [GroupCount] + ')'",
                        Style = new ReportElementStyle { Bold = true }
                    }
                ]
            },
            FooterBand = new ReportBandDefinition
            {
                Kind = ReportBandKind.GroupFooter,
                HeightMm = 7f,
                Elements =
                [
                    new ReportElementDefinition
                    {
                        Kind = ReportElementKind.Field,
                        XMm = 0f,
                        YMm = 1f,
                        WidthMm = 120f,
                        HeightMm = 5f,
                        Expression = "'GRP_SUM=' + Sum([Amount]) + ' | MEDIAN=' + Custom('Median', [Amount])",
                        Style = new ReportElementStyle { Bold = true }
                    }
                ]
            }
        });

        var detail = def.GetOrCreateBand(ReportBandKind.Detail, 7f);
        detail.Elements.AddRange(
        [
            new ReportElementDefinition { Id = "f-no", Name = "OrderNo", Kind = ReportElementKind.Field, Expression = "[OrderNo]", XMm = 0f, YMm = 1f, WidthMm = 30f, HeightMm = 5f },
            new ReportElementDefinition { Id = "f-amt", Name = "Amount", Kind = ReportElementKind.Field, Expression = "[Amount]", XMm = 32f, YMm = 1f, WidthMm = 28f, HeightMm = 5f, Style = new ReportElementStyle { Align = PrintableTextAlign.Right } },
            new ReportElementDefinition { Id = "f-chk", Name = "Approved", Kind = ReportElementKind.CheckBox, Text = "OK", Expression = "[Approved]", XMm = 62f, YMm = 1f, WidthMm = 18f, HeightMm = 5f },
            new ReportElementDefinition
            {
                Id = "f-vip",
                Name = "VipBadge",
                Kind = ReportElementKind.Text,
                Text = "VIP-HIGH-VALUE",
                VisibleExpression = "[Amount] >= @VipThreshold",
                XMm = 82f,
                YMm = 1f,
                WidthMm = 30f,
                HeightMm = 5f
            },
            new ReportElementDefinition
            {
                Id = "f-sub",
                Name = "SubLines",
                Kind = ReportElementKind.Subreport,
                Subreport = subReport,
                SubreportRelationKey = "Lines",
                VisibleExpression = "[OrderNo] == 'PO-001'",
                XMm = 2f,
                YMm = 6.5f,
                WidthMm = 100f,
                HeightMm = 5f
            }
        ]);

        def.GetOrCreateBand(ReportBandKind.ReportFooter, 8f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 120f,
            HeightMm = 5f,
            Expression = "'GRAND_TOTAL=' + Sum([Amount]) + ' | COUNT=' + Count()",
            Style = new ReportElementStyle { Bold = true }
        });

        def.GetOrCreateBand(ReportBandKind.PageFooter, 7f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 120f,
            HeightMm = 5f,
            Expression = "'PAGE ' + [PageNumber] + ' OF ' + [TotalPages]"
        });

        // Native-AOT JSON round-trip check
        var json = def.ToJson();
        var roundTripped = ReportDefinition.FromJson(json);
        Assert.Equal("RegionalPurchaseReport", roundTripped.Name);
        Assert.Single(roundTripped.Groups);

        var engine = new ReportDocumentEngine()
            .RegisterCustomAggregator("Median", vals =>
            {
                if (vals.Count == 0) return ReportValue.FromNumber(0);
                var nums = new List<double>(vals.Count);
                for (var i = 0; i < vals.Count; i++)
                {
                    if (vals[i].TryGetNumber(out var n)) nums.Add(n);
                }
                nums.Sort();
                var mid = nums.Count / 2;
                var med = nums.Count % 2 == 1 ? nums[mid] : (nums[mid - 1] + nums[mid]) * 0.5;
                return ReportValue.FromNumber(med);
            });

        var rendered = engine.Render(roundTripped, typedSource);
        Assert.True(rendered.PageCount >= 2, $"Expected multi-page pagination on A5, got {rendered.PageCount}.");

        // Every page repeats PageHeader & PageFooter with exact two-pass TotalPages
        for (var p = 0; p < rendered.PageCount; p++)
        {
            var pageTexts = string.Join("\n", rendered.Pages[p].Elements.Where(static e => e.Text is not null).Select(static e => e.Text));
            Assert.Contains("COL: ORDER_NO | AMOUNT | STATUS", pageTexts, StringComparison.Ordinal);
            Assert.Contains($"PAGE {p + 1} OF {rendered.PageCount}", pageTexts, StringComparison.Ordinal);
            Assert.DoesNotContain("PO-ZERO", pageTexts, StringComparison.Ordinal);
        }

        var allText = string.Join("\n", rendered.Pages.SelectMany(static p => p.Elements).Where(static e => e.Text is not null).Select(static e => e.Text));
        // East sum = (1..18)*100 = 17100, median of 100..1800 = 950
        Assert.Contains("GROUP=East (18)", allText, StringComparison.Ordinal);
        Assert.Contains("GRP_SUM=17100 | MEDIAN=950", allText, StringComparison.Ordinal);
        // Grand sum = (1..36)*100 = 66600, count = 36
        Assert.Contains("GRAND_TOTAL=66600 | COUNT=36", allText, StringComparison.Ordinal);
        // Subreport rendered for PO-001
        Assert.Contains("Line: Part-1A x2", allText, StringComparison.Ordinal);
        // Conditional visibility VIP-HIGH-VALUE rendered for >= 3000 (30..36 = 7 items)
        var vipHits = rendered.Pages.SelectMany(static p => p.Elements).Count(static e => e.Text == "VIP-HIGH-VALUE");
        Assert.Equal(7, vipHits);

        // Standalone runtime ReportViewer (without ReportDesigner!) mounts, navigates, and exports PDF/XLSX/HTML/CSV/PNG
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "ViewerRoot");
        var printService = new InMemoryPrintService();

        var viewer = new ReportViewer
        {
            Definition = roundTripped,
            DataSource = typedSource,
            Engine = engine,
            PrintService = printService
        };
        viewer.Mount(arena, root);
        Assert.Equal(rendered.PageCount, viewer.PageCount);
        viewer.NextPage();
        Assert.Equal(2, viewer.NormalizedCurrentPage);
        viewer.ZoomIn();
        Assert.Equal(125, viewer.ZoomPercent);

        var pdfBytes = viewer.ExportPdf();
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(pdfBytes), StringComparison.Ordinal);

        var xlsxBytes = viewer.ExportXlsx();
        using (var zip = new ZipArchive(new MemoryStream(xlsxBytes), ZipArchiveMode.Read))
        {
            var sheetXml = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8).ReadToEnd();
            _ = XDocument.Parse(sheetXml);
            Assert.Contains("PO-001", sheetXml, StringComparison.Ordinal);
            Assert.DoesNotContain("PO-ZERO", sheetXml, StringComparison.Ordinal);
        }

        var html = viewer.ExportHtml();
        Assert.Contains("GRAND_TOTAL=66600", html, StringComparison.Ordinal);

        var csv = viewer.ExportCsv();
        Assert.Contains("PO-036", csv, StringComparison.Ordinal);
        // Conditional visibility must also be honored in CSV/XLSX (only 7 rows >= 3000 get VIP-HIGH-VALUE)
        var csvVipHits = csv.Split('\n').Count(static line => line.Contains("VIP-HIGH-VALUE", StringComparison.Ordinal));
        Assert.Equal(7, csvVipHits);

        var png = viewer.ExportCurrentPagePng(dpi: 72f);
        Assert.Equal(0x89, png[0]);

        viewer.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void ReportDesigner_ToolboxDragMoveResizeSnapAlignUndoRedoJsonSaveLoad_AndLivePreview_WorkWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "DesignerRoot");
        var layout = new FlexLayoutEngine();
        var theme = ThemeEngine.Resolve();
        var styleCache = new StyleSheetCache();

        var dictRows = new IReadOnlyDictionary<string, object?>[]
        {
            new Dictionary<string, object?> { ["Code"] = "ITEM-1", ["Qty"] = 5, ["Price"] = 40.0 },
            new Dictionary<string, object?> { ["Code"] = "ITEM-2", ["Qty"] = 3, ["Price"] = 80.0 }
        };
        var dataSource = new DictionaryReportDataSource(dictRows);

        var designer = new ReportDesigner
        {
            DataSource = dataSource,
            SnapToGrid = true,
            GridSizeMm = 2f
        };

        designer.Mount(arena, root);
        ThemeAmbient.Publish(arena, in theme, styleCache);
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 1200f, Height = 760f });
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 1200f, 760f);

        // 1. Add bound field & barcode elements into Detail band
        designer.SelectBand(ReportBandKind.Detail);
        var codeEl = designer.AddBoundFieldElement("Code");
        var barcodeEl = designer.AddElement(ReportBandKind.Detail, ReportElementKind.Barcode, xMm: 51.3f, yMm: 1.1f, widthMm: 39.6f, heightMm: 8.2f, expression: "[Code]");
        Assert.True(designer.CanUndo);

        // Grid snapping (2mm grid): 51.3 -> 52.0, 1.1 -> 2.0, 39.6 -> 40.0, 8.2 -> 8.0
        Assert.Equal(52f, barcodeEl.XMm);
        Assert.Equal(2f, barcodeEl.YMm);
        Assert.Equal(40f, barcodeEl.WidthMm);
        Assert.Equal(8f, barcodeEl.HeightMm);

        // 2. Move & resize with grid snapping
        Assert.True(designer.MoveElement(codeEl.Id, 7.2f, 3.8f));
        Assert.True(designer.SelectElement(codeEl.Id));
        Assert.Equal(8f, designer.SelectedElement!.XMm);
        Assert.Equal(4f, designer.SelectedElement.YMm);

        Assert.True(designer.ResizeElement(codeEl.Id, 33.4f, 5.9f));
        Assert.Equal(34f, designer.SelectedElement.WidthMm);
        Assert.Equal(6f, designer.SelectedElement.HeightMm);

        // 3. Edit property & align left
        Assert.True(designer.UpdateElement(codeEl.Id, el => el.Style.Bold = true));
        Assert.True(designer.SelectedElement.Style.Bold);
        Assert.True(designer.AlignSelectedBandElementsLeft());

        // 4. Undo / Redo round-trip
        Assert.True(designer.Undo()); // undo align
        Assert.True(designer.CanRedo);
        Assert.True(designer.Redo()); // redo align

        // 5. Save JSON -> Load JSON into fresh designer
        var savedJson = designer.SaveJson();
        Assert.Contains("Barcode", savedJson, StringComparison.Ordinal);

        // 6. Toggle Live Preview tab (mounts ReportViewer inside ReportDesigner) and back to Design
        designer.IsPreviewMode = true;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 1200f, 760f);

        designer.IsPreviewMode = false;
        scheduler.FlushFrame();

        designer.LoadJson(savedJson);
        designer.Unmount(arena);
        scheduler.FlushFrame();
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public async Task ReportingAuditRegressions_TransitiveSort_TwoPassContext_CyclicSubreport_Exporters_GroupBandDesigner_AndAmbientPrint_AllSucceed()
    {
        // 1. ReportValue transitive CompareTo ("10", "9", "2A", "001" vs "1"), leading-zero preservation, and Equals/GetHashCode contract
        var mixedRows = new IReadOnlyDictionary<string, object?>[]
        {
            new Dictionary<string, object?> { ["Code"] = "10", ["Zip"] = "001", ["Amount"] = 500.0, ["Tag"] = "NaN" },
            new Dictionary<string, object?> { ["Code"] = "2A", ["Zip"] = "1", ["Amount"] = 200.0, ["Tag"] = "Infinity" },
            new Dictionary<string, object?> { ["Code"] = "9", ["Zip"] = "001", ["Amount"] = 100.0, ["Tag"] = "OK" }
        };
        var mixedDs = new DictionaryReportDataSource(mixedRows);

        Assert.NotEqual(ReportValue.FromText("001"), ReportValue.FromText("1"));
        Assert.Equal(ReportValue.FromText("east"), ReportValue.FromText("EAST"));
        Assert.Equal(ReportValue.FromText("east").GetHashCode(), ReportValue.FromText("EAST").GetHashCode());
        Assert.Equal(ReportValueKind.Text, ReportValue.ParseLiteralOrText("00123").Kind);
        Assert.Equal(ReportValueKind.Text, ReportValue.ParseLiteralOrText("NaN").Kind);

        // 2. Expression evaluator: unary +, chained equality, escaped quotes, bracketed commas, scientific notation, Null + Number, Format(), Count(*), Min(a,b)
        var exprRec = new ReportRecord()
            .Set("Amount", ReportValue.FromNumber(500))
            .Set("Amount, USD", ReportValue.FromNumber(1234.5))
            .Set("NullDiscount", ReportValue.Null);
        var exprCtx = new ReportEvaluationContext
        {
            CurrentRecord = exprRec,
            ScopeRecords = [exprRec]
        };
        Assert.Equal(ReportValue.FromNumber(20), ReportExpressionEvaluator.Evaluate("10 * +2", exprCtx));
        Assert.Equal(ReportValue.FromBoolean(false), ReportExpressionEvaluator.Evaluate("[Amount] > 100 == false", exprCtx));
        Assert.Equal("It's VIP", ReportExpressionEvaluator.Evaluate("IIf(true, 'It\\'s VIP', 'No')", exprCtx).ToFormattedString());
        Assert.Equal(ReportValue.FromNumber(1234.5), ReportExpressionEvaluator.Evaluate("Sum([Amount, USD])", exprCtx));
        Assert.Equal(ReportValue.FromNumber(1500), ReportExpressionEvaluator.Evaluate("1.5e3", exprCtx));
        var sumWithNull = ReportExpressionEvaluator.Evaluate("[Amount] + [NullDiscount]", exprCtx);
        Assert.Equal(ReportValueKind.Number, sumWithNull.Kind);
        Assert.Equal(ReportValue.FromNumber(500), sumWithNull);
        Assert.Equal("500.00", ReportExpressionEvaluator.Evaluate("Format([Amount], '0.00')", exprCtx).ToFormattedString());
        Assert.Equal(ReportValue.FromNumber(1), ReportExpressionEvaluator.Evaluate("Count(*)", exprCtx));
        Assert.Equal(ReportValue.FromNumber(12), ReportExpressionEvaluator.Evaluate("Min(42, 12)", exprCtx));
        // Invalid single-letter standard format specifier ("Z") falls back gracefully without FormatException
        Assert.Equal("500", ReportValue.FromNumber(500).ToFormattedString("Z"));

        // 3. Two-pass [TotalPages] preserving [GroupKey]/[Code]/FormatString, [PageNumber]==[TotalPages] VisibleExpression,
        //    cyclic Subreport guard, real Barcode (Code128 + DataMatrix), Image export in PDF/HTML/PNG, WinAnsi em-dash in Helvetica, and XML 1.0 illegal char stripping
        var def = new ReportDefinition
        {
            Name = "History", // Excel reserved sheet name
            Title = "Audit — Report \uFFFE",
            PaperKind = PrintPaperKind.A5,
            Parameters = new Dictionary<string, string> { ["orgKey"] = "0042" },
            Sorts = [new ReportSortRule { FieldName = "Code", Direction = ReportSortDirection.Ascending }]
        };

        def.Groups.Add(new ReportGroupDefinition
        {
            GroupField = "Zip",
            HeaderBand = new ReportBandDefinition
            {
                Kind = ReportBandKind.GroupHeader,
                HeightMm = 7f,
                Elements =
                [
                    new ReportElementDefinition
                    {
                        Kind = ReportElementKind.Field,
                        XMm = 0f,
                        YMm = 1f,
                        WidthMm = 110f,
                        HeightMm = 5f,
                        Expression = "'ZIP=' + [GroupKey] + ' P' + [PageNumber] + '/' + [TotalPages]"
                    }
                ]
            }
        });

        var cyclicSub = new ReportDefinition { Name = "CyclicSub" };
        var cyclicEl = new ReportElementDefinition { Kind = ReportElementKind.Subreport, WidthMm = 60f, HeightMm = 5f };
        cyclicEl.Subreport = cyclicSub;
        cyclicSub.GetOrCreateBand(ReportBandKind.ReportHeader, 5f).Elements.Add(cyclicEl);

        var detail = def.GetOrCreateBand(ReportBandKind.Detail, 72f); // Tall detail band to force multi-page layout across 3 rows on A5
        detail.Elements.AddRange(
        [
            new ReportElementDefinition
            {
                Id = "c-code",
                Name = "Code",
                Kind = ReportElementKind.Field,
                XMm = 0f,
                YMm = 1f,
                WidthMm = 80f,
                HeightMm = 5f,
                Expression = "[Code] + '@' + [GroupKey] + '#P' + [PageNumber] + '/' + [TotalPages] + ':' + @ORGKEY"
            },
            new ReportElementDefinition
            {
                Id = "c-last-only",
                Name = "LastPageOnly",
                Kind = ReportElementKind.Text,
                XMm = 0f,
                YMm = 7f,
                WidthMm = 60f,
                HeightMm = 5f,
                Text = "FINAL-PAGE-MARKER",
                VisibleExpression = "[PageNumber] == [TotalPages]"
            },
            new ReportElementDefinition
            {
                Id = "c-bar128",
                Kind = ReportElementKind.Barcode,
                BarcodeSymbology = "Code128",
                Expression = "[Code]",
                XMm = 0f,
                YMm = 13f,
                WidthMm = 50f,
                HeightMm = 8f
            },
            new ReportElementDefinition
            {
                Id = "c-bardm",
                Kind = ReportElementKind.Barcode,
                BarcodeSymbology = "DataMatrix",
                Expression = "[Code]",
                XMm = 54f,
                YMm = 13f,
                WidthMm = 12f,
                HeightMm = 12f
            },
            new ReportElementDefinition
            {
                Id = "c-img",
                Kind = ReportElementKind.Image,
                XMm = 70f,
                YMm = 13f,
                WidthMm = 8f,
                HeightMm = 8f,
                ImagePixelWidth = 2,
                ImagePixelHeight = 2,
                ImageRgba =
                [
                    255, 0, 0, 255,   0, 255, 0, 255,
                    0, 0, 255, 255,   255, 255, 0, 128
                ]
            },
            new ReportElementDefinition
            {
                Id = "c-sub-cycle",
                Kind = ReportElementKind.Subreport,
                Subreport = cyclicSub,
                XMm = 0f,
                YMm = 27f,
                WidthMm = 60f,
                HeightMm = 5f
            }
        ]);

        def.GetOrCreateBand(ReportBandKind.ReportHeader, 7f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Text,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 110f,
            HeightMm = 5f,
            Text = "WowUI — Bold WinAnsi Header",
            Style = new ReportElementStyle { Bold = true }
        });

        // Verify FromJson preserves case-insensitive Parameters lookup (@ORGKEY matches "orgKey")
        var restoredDef = ReportDefinition.FromJson(def.ToJson());
        var doc = new ReportDocumentEngine().Render(restoredDef, mixedDs);
        Assert.True(doc.PageCount >= 2);

        // Two groups ("001" and "1") must NOT be merged!
        var fullTexts = doc.Pages.SelectMany(static p => p.Elements).Where(static e => e.Text is not null).Select(static e => e.Text!).ToList();
        Assert.Contains(fullTexts, t => t.StartsWith("ZIP=001 P1/", StringComparison.Ordinal));
        Assert.Contains(fullTexts, t => t.StartsWith("ZIP=1 P", StringComparison.Ordinal));
        Assert.Contains(fullTexts, t => t.Contains("@001#P", StringComparison.Ordinal) && t.EndsWith($"/0{doc.PageCount}:0042"[^7..], StringComparison.Ordinal) || t.EndsWith($"/{doc.PageCount}:0042", StringComparison.Ordinal));

        // FINAL-PAGE-MARKER must appear ONLY on the last page, never on page 1
        Assert.DoesNotContain(doc.Pages[0].Elements, static e => e.Text == "FINAL-PAGE-MARKER");
        Assert.Contains(doc.Pages[^1].Elements, static e => e.Text == "FINAL-PAGE-MARKER");

        // PDF keeps "WowUI — Bold WinAnsi Header" on /F2 (Helvetica-Bold) with WinAnsi \227 em-dash and embeds inline image BI ... EI
        var pdfText = Encoding.ASCII.GetString(doc.ExportPdf());
        Assert.Contains("/F2 ", pdfText, StringComparison.Ordinal);
        Assert.Contains("\\227", pdfText, StringComparison.Ordinal);
        Assert.Contains("BI /W 2 /H 2", pdfText, StringComparison.Ordinal);

        // HTML embeds data:image/png;base64 and @page CSS
        var htmlOut = doc.ExportHtml();
        Assert.Contains("@page", htmlOut, StringComparison.Ordinal);
        Assert.Contains("data:image/png;base64,", htmlOut, StringComparison.Ordinal);

        // XLSX strips 0xFFFE and renames reserved "History" sheet so XDocument.Parse succeeds
        using (var zip = new ZipArchive(new MemoryStream(doc.ExportXlsx()), ZipArchiveMode.Read))
        {
            var wbXml = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open(), Encoding.UTF8).ReadToEnd();
            _ = XDocument.Parse(wbXml);
            Assert.Contains("History_Sheet", wbXml, StringComparison.Ordinal);
        }

        // PNG overflow check on EncodeRgbaToPng & page PNG export
        Assert.Throws<ArgumentException>(() => PngPageExporter.EncodeRgbaToPng([], 30000, 30000));
        var pngOut = doc.ExportPagePng(1, 96f);
        Assert.True(pngOut.Length > 200);

        // 4. Designer: empty DataSource SchemaFields safety, GroupHeader selection/add/align, NaN GridSizeMm safety, and Live Preview PrintAmbient pickup
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "AuditRoot");
        var ambientPrint = new InMemoryPrintService();
        PrintAmbient.Register(arena, ambientPrint);

        PrintJobResult? completedPrint = null;
        ReportViewer standaloneViewer;
        ReportDesigner designer;
        using (scheduler.EnterScope())
        {
            var emptyDs = new DictionaryReportDataSource(Array.Empty<IReadOnlyDictionary<string, object?>>());
            designer = new ReportDesigner
            {
                InitialDefinition = restoredDef,
                DataSource = emptyDs,
                SnapToGrid = true,
                GridSizeMm = float.NaN,
                OnPrintCompleted = r => completedPrint = r
            };
            designer.Mount(arena, root);

            // Select group header band "gh-0", add a Bound Field (even with empty SchemaFields!), add a Text at X=24, and Align Left
            Assert.True(designer.SelectBandByKey("gh-0"));
            Assert.Equal("gh-0", designer.SelectedBandKey);
            var addedGroupField = designer.AddElement(ReportBandKind.GroupHeader, ReportElementKind.Field, xMm: 24f, yMm: 1f);
            Assert.Contains(addedGroupField, designer.ActiveDefinition.Groups[0].HeaderBand!.Elements);
            Assert.Null(designer.ActiveDefinition.FindBand(ReportBandKind.GroupHeader)); // No dead orphan GroupHeader in top-level Bands!
            Assert.True(designer.AlignSelectedBandElementsLeft());
            Assert.Equal(0f, addedGroupField.XMm);

            // Standalone ReportViewer resolves PrintAmbient automatically via mounted arena without setting HostArena
            standaloneViewer = new ReportViewer
            {
                Definition = designer.ActiveDefinition,
                DataSource = mixedDs,
                OnPrintCompleted = r => completedPrint = r
            };
            standaloneViewer.Mount(arena, root);
        }

        var printRes = await standaloneViewer.PrintAsync();
        Assert.Equal(PrintJobStatus.Succeeded, printRes.Status);
        scheduler.FlushFrame();
        Assert.NotNull(completedPrint);
        Assert.Single(ambientPrint.SubmittedJobs);

        using (scheduler.EnterScope())
        {
            standaloneViewer.Unmount(arena);
            designer.Unmount(arena);
        }
    }

    [Fact]
    public void Issue82_RowRatioAggregatesCacheInLinearTime_DetailEvaluatesOnceForPagesAndTabular_AndNestedSubreportsRenderOnceWithoutOverflowingFooter()
    {
        // 1. 4,000 grouped detail rows with row-level ratio expression [Amount] / Sum([Amount]) + Custom('ScopeSum', [Amount])
        const int rowCount = 4_000;
        var records = new List<ReportRecord>(rowCount);
        for (var i = 1; i <= rowCount; i++)
        {
            records.Add(new ReportRecord()
                .Set("Dept", ReportValue.FromText(i <= 2_000 ? "Core" : "Cloud"))
                .Set("Code", ReportValue.FromText($"INV-{i:0000}"))
                .Set("Amount", ReportValue.FromNumber(i))
                .Set("Active", ReportValue.FromBoolean((i & 1) == 0)));
        }

        var ratioDef = new ReportDefinition
        {
            Name = "LinearRatioReport",
            Title = "Linear Ratio Report",
            PaperKind = PrintPaperKind.A4
        };
        ratioDef.Groups.Add(new ReportGroupDefinition
        {
            GroupField = "Dept",
            HeaderBand = new ReportBandDefinition
            {
                Kind = ReportBandKind.GroupHeader,
                HeightMm = 6f,
                Elements =
                [
                    new ReportElementDefinition
                    {
                        Kind = ReportElementKind.Field,
                        Expression = "[GroupKey] + ': ' + Sum([Amount])",
                        XMm = 0f,
                        YMm = 0.5f,
                        WidthMm = 120f,
                        HeightMm = 4.5f
                    }
                ]
            }
        });

        var ratioDetail = ratioDef.GetOrCreateBand(ReportBandKind.Detail, 5f);
        ratioDetail.Elements.AddRange(
        [
            new ReportElementDefinition { Id = "c-code", Name = "Code", Kind = ReportElementKind.Field, Expression = "[Code]", XMm = 0f, YMm = 0.5f, WidthMm = 40f, HeightMm = 4f },
            new ReportElementDefinition { Id = "c-amt", Name = "Amount", Kind = ReportElementKind.Field, Expression = "[Amount]", XMm = 45f, YMm = 0.5f, WidthMm = 35f, HeightMm = 4f },
            new ReportElementDefinition
            {
                Id = "c-share",
                Name = "Share",
                Kind = ReportElementKind.Field,
                Expression = "[Amount] / Sum([Amount]) + Custom('ZeroProbe', [Amount])",
                XMm = 85f,
                YMm = 0.5f,
                WidthMm = 50f,
                HeightMm = 4f,
                Style = new ReportElementStyle { FormatString = "0.000000" }
            },
            new ReportElementDefinition { Id = "c-act", Name = "Active", Kind = ReportElementKind.CheckBox, Expression = "[Active]", XMm = 140f, YMm = 0.5f, WidthMm = 20f, HeightMm = 4f }
        ]);

        var customProbeCalls = 0;
        var engine = new ReportDocumentEngine()
            .RegisterCustomAggregator("ZeroProbe", vals =>
            {
                customProbeCalls++;
                _ = vals.Count;
                return ReportValue.FromNumber(0d);
            });

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ratioDoc = engine.Render(ratioDef, new DictionaryReportDataSource(records));
        sw.Stop();

        // Only 2 groups ("Core" and "Cloud") => Sum([Amount]) evaluated 2 times + Custom('ZeroProbe') evaluated 2 times = 4 total aggregate sweeps (NOT 8,000!)
        Assert.Equal(2, customProbeCalls);
        Assert.Equal(4, ratioDoc.AggregateEvaluationCount);
        Assert.True(sw.ElapsedMilliseconds < 2_500, $"Expected O(N) render < 2500 ms for 4,000 ratio rows, got {sw.ElapsedMilliseconds} ms.");

        // Verify Detail elements were NOT double-evaluated for TabularSheet:
        // 4,000 rows * 4 detail expressions + 2 group headers = 16,002 top-level expression evaluations (double-eval would be > 32,000)
        Assert.Equal(rowCount, ratioDoc.TabularSheet.Rows.Count);
        Assert.InRange(ratioDoc.ExpressionEvaluationCount, 16_000, 16_050);

        // Verify numerical accuracy of [Amount] / Sum([Amount]) in both Pages and TabularSheet
        // Group "Cloud" (2001..4000) is sorted before "Core" (1..2000); Core sum = 2000*2001/2 = 2,001,000 -> last row 2000 / 2001000 = 0.0009995 -> "0.001000"
        Assert.Contains(ratioDoc.TabularSheet.Rows, static r => r[0].DisplayText == "INV-2000" && r[2].DisplayText == "0.001000");

        // 2. Nested Subreport (Parent -> Level 1 -> Level 2) with GroupHeader keep-with-next + tall subreport starting near bottom of Page 1
        var level2Def = new ReportDefinition { Name = "SubLevel2", Title = "SubLevel2" };
        level2Def.GetOrCreateBand(ReportBandKind.Detail, 4.5f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 4f,
            YMm = 0.5f,
            WidthMm = 90f,
            HeightMm = 3.5f,
            Expression = "'L2:' + [StepName]"
        });

        var level1Def = new ReportDefinition { Name = "SubLevel1", Title = "SubLevel1" };
        var l1Detail = level1Def.GetOrCreateBand(ReportBandKind.Detail, 5f);
        l1Detail.Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 2f,
            YMm = 0.5f,
            WidthMm = 100f,
            HeightMm = 4f,
            Expression = "'L1:' + [TaskName]"
        });
        l1Detail.Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Subreport,
            XMm = 4f,
            YMm = 5f,
            WidthMm = 100f,
            HeightMm = 4.5f,
            Subreport = level2Def,
            SubreportRelationKey = "Steps"
        });

        var parentDef = new ReportDefinition
        {
            Name = "MasterSubOverflowTest",
            Title = "Master Subreport Pagination",
            PaperKind = PrintPaperKind.A4,
            Orientation = PrintOrientation.Portrait,
            Margins = new PrintPageMargins(12f, 12f, 12f, 12f)
        };
        parentDef.GetOrCreateBand(ReportBandKind.PageHeader, 10f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Text,
            Text = "MASTER_PAGE_HEADER",
            XMm = 0f,
            YMm = 1f,
            WidthMm = 120f,
            HeightMm = 6f
        });
        parentDef.GetOrCreateBand(ReportBandKind.PageFooter, 12f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            Expression = "'MASTER_FOOTER_P' + [PageNumber] + '/' + [TotalPages]",
            XMm = 0f,
            YMm = 2f,
            WidthMm = 120f,
            HeightMm = 6f
        });
        parentDef.Groups.Add(new ReportGroupDefinition
        {
            GroupField = "Batch",
            HeaderBand = new ReportBandDefinition
            {
                Kind = ReportBandKind.GroupHeader,
                HeightMm = 7f,
                Elements =
                [
                    new ReportElementDefinition { Kind = ReportElementKind.Field, Expression = "'BATCH:' + [GroupKey]", XMm = 0f, YMm = 1f, WidthMm = 80f, HeightMm = 5f }
                ]
            }
        });

        var parentDetail = parentDef.GetOrCreateBand(ReportBandKind.Detail, 7f);
        parentDetail.Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            Expression = "'MASTER:' + [MasterId]",
            XMm = 0f,
            YMm = 1f,
            WidthMm = 100f,
            HeightMm = 5f
        });
        parentDetail.Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Subreport,
            XMm = 4f,
            YMm = 6.5f,
            WidthMm = 150f,
            HeightMm = 5f,
            Subreport = level1Def,
            SubreportRelationKey = "Tasks"
        });

        // Build 18 filler rows (to push CursorYMm near bottom of Page 1 ~ 225mm) followed by 1 master row carrying 45 Level-1 tasks (each with 2 Level-2 steps => ~675mm tall!)
        var masterRows = new List<ReportRecord>();
        for (var i = 1; i <= 18; i++)
        {
            masterRows.Add(new ReportRecord()
                .Set("Batch", ReportValue.FromText("B1"))
                .Set("MasterId", ReportValue.FromText($"FILL-{i:00}"))
                .SetRelation("Tasks", []));
        }

        var heavyTasks = new List<ReportRecord>(45);
        for (var t = 1; t <= 45; t++)
        {
            heavyTasks.Add(new ReportRecord()
                .Set("TaskName", ReportValue.FromText($"T-{t:00}"))
                .SetRelation("Steps",
                [
                    new ReportRecord().Set("StepName", ReportValue.FromText($"S-{t:00}-A")),
                    new ReportRecord().Set("StepName", ReportValue.FromText($"S-{t:00}-B"))
                ]));
        }
        masterRows.Add(new ReportRecord()
            .Set("Batch", ReportValue.FromText("B1"))
            .Set("MasterId", ReportValue.FromText("HEAVY-19"))
            .SetRelation("Tasks", heavyTasks));

        var subDoc = new ReportDocumentEngine().Render(parentDef, new DictionaryReportDataSource(masterRows));
        Assert.True(subDoc.PageCount >= 3, $"Expected >= 3 pages for tall embedded subreport, got {subDoc.PageCount}");

        // Exact subreport render count: 19 Master rows -> 19 Level-1 subreports + 45 Level-2 subreports = 64 unique subreports (NOT 2^D / 3^D = 190+!)
        Assert.Equal(19 + 45, subDoc.SubreportRenderCount);

        // Usable body bottom on A4 (297mm) with BottomMargin=12mm and PageFooter=12mm is footerTopMm = 297 - 12 - 12 = 273mm.
        const float footerTopMm = 297f - 12f - 12f;
        for (var p = 0; p < subDoc.Pages.Count; p++)
        {
            var page = subDoc.Pages[p];
            foreach (var el in page.Elements)
            {
                var isFooter = el.Text is not null && el.Text.StartsWith("MASTER_FOOTER_P", StringComparison.Ordinal);
                if (!isFooter)
                {
                    Assert.True(
                        el.YMm + el.HeightMm <= footerTopMm + 0.05f,
                        $"Page {page.PageNumber} element '{el.Text}' overflowed into PageFooter zone: Y={el.YMm:F2}, H={el.HeightMm:F2}, Bottom={el.YMm + el.HeightMm:F2} > {footerTopMm:F2}");
                }
                Assert.True(
                    el.YMm + el.HeightMm <= 297f - 12f + 0.05f,
                    $"Page {page.PageNumber} element '{el.Text}' overflowed paper bottom margin: Bottom={el.YMm + el.HeightMm:F2}");
            }
        }

        // Verify all 45 Level-1 tasks and all 90 Level-2 steps are present across pages
        var subAllTexts = subDoc.Pages.SelectMany(static p => p.Elements).Where(static e => e.Text is not null).Select(static e => e.Text!).ToHashSet(StringComparer.Ordinal);
        for (var t = 1; t <= 45; t++)
        {
            Assert.Contains($"L1:T-{t:00}", subAllTexts);
            Assert.Contains($"L2:S-{t:00}-A", subAllTexts);
            Assert.Contains($"L2:S-{t:00}-B", subAllTexts);
        }
    }
}
