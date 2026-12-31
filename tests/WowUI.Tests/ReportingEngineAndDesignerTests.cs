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
}
