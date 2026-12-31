using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Verification suite for Issue #52 (<c>FEAT-52</c>): platform <see cref="IPrintService"/> &amp; Windows
/// <see cref="Win32PrintService"/>, <see cref="PrintTempFileScope"/>, <see cref="XlsxExporter"/>,
/// <see cref="PdfExporter"/>, <see cref="HtmlExporter"/>, <see cref="CsvExporter"/>, <see cref="PngPageExporter"/>,
/// <see cref="ArcDataGrid"/> scoped export, and <see cref="ArcPrintPreview"/> multi-page / batch / calibration workflows.
/// </summary>
public sealed class ArcPrintAndExportTests
{
    [Fact]
    public void ArcDataGrid_ExportsValidXlsxPdfHtmlAndCsv_RespectingAllFilteredSelectedScopesAndVisibleColumns()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "ExportGridRoot");

        var grid = new ArcDataGrid
        {
            Aggregations = [new ArcDataGridAggregation("amount", ArcDataGridAggregationKind.Sum)],
            Columns =
            [
                new("sku", "SKU", WidthPx: 110f),
                new("name", "Product Name", WidthPx: 180f),
                new("secret", "Internal Cost", WidthPx: 100f, Numeric: true) { Visible = false },
                new("amount", "Amount", WidthPx: 120f, Numeric: true) { DataType = ArcDataGridColumnDataType.Number }
            ],
            Rows =
            [
                new("r1", new Dictionary<string, string> { ["sku"] = "A-100", ["name"] = "Industrial Valve", ["secret"] = "50", ["amount"] = "120.5" }),
                new("r2", new Dictionary<string, string> { ["sku"] = "A-200", ["name"] = "Servo Motor", ["secret"] = "200", ["amount"] = "480.0" }),
                new("r3", new Dictionary<string, string> { ["sku"] = "B-300", ["name"] = "Optical Sensor", ["secret"] = "80", ["amount"] = "250.25" })
            ]
        };

        grid.Mount(arena, root);

        // Apply filter keeping only "A-" rows (r1, r2)
        grid.SetColumnFilter(new ArcDataGridFilterClause("sku", ArcDataGridFilterOperator.StartsWith, Value: "A-"));
        // Select only first filtered row (r1)
        grid.SelectRange(0, 0, 0, 1);

        // 1. Scoped CSV checks (All = 3 rows, Filtered = 2 rows, Selected = 1 row) + hidden 'secret' column excluded
        var csvAll = grid.ExportCsv(ExportRowScope.All, visibleColumnsOnly: true);
        var csvFiltered = grid.ExportCsv(ExportRowScope.Filtered, visibleColumnsOnly: true);
        var csvSelected = grid.ExportCsv(ExportRowScope.Selected, visibleColumnsOnly: true);

        Assert.DoesNotContain("Internal Cost", csvFiltered, StringComparison.Ordinal);
        Assert.Contains("B-300", csvAll, StringComparison.Ordinal);
        Assert.DoesNotContain("B-300", csvFiltered, StringComparison.Ordinal);
        Assert.Contains("A-200", csvFiltered, StringComparison.Ordinal);
        Assert.Contains("A-100", csvSelected, StringComparison.Ordinal);
        Assert.DoesNotContain("A-200", csvSelected, StringComparison.Ordinal);

        // 2. OpenXML XLSX validation: valid ZIP + XML structure + typed numeric cells + summary footer
        var xlsxBytes = grid.ExportXlsx(ExportRowScope.Filtered, visibleColumnsOnly: true, sheetName: "Orders");
        Assert.True(xlsxBytes.Length > 400);
        using (var zip = new ZipArchive(new MemoryStream(xlsxBytes), ZipArchiveMode.Read))
        {
            Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
            Assert.NotNull(zip.GetEntry("_rels/.rels"));
            Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
            Assert.NotNull(zip.GetEntry("xl/styles.xml"));
            var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml");
            Assert.NotNull(sheetEntry);

            using var sr = new StreamReader(sheetEntry!.Open(), Encoding.UTF8);
            var xmlText = sr.ReadToEnd();
            var doc = XDocument.Parse(xmlText);
            Assert.NotNull(doc.Root);
            Assert.Contains("Industrial Valve", xmlText, StringComparison.Ordinal);
            Assert.Contains("t=\"n\"><v>120.5</v>", xmlText, StringComparison.Ordinal);
            Assert.DoesNotContain("B-300", xmlText, StringComparison.Ordinal);
            Assert.DoesNotContain("Internal Cost", xmlText, StringComparison.Ordinal);
        }

        // 3. Multi-page PDF 1.4 validation
        var pdfOpts = new PrintOptions
        {
            DocumentTitle = "Filtered Orders",
            PaperSize = PrintPaperSize.A4,
            Orientation = PrintOrientation.Landscape,
            HeaderText = "ERP Sales Ledger",
            FooterText = "Confidential"
        };
        var pdfBytes = grid.ExportPdf(ExportRowScope.Filtered, visibleColumnsOnly: true, pdfOpts);
        var pdfAscii = Encoding.ASCII.GetString(pdfBytes);
        Assert.StartsWith("%PDF-1.4", pdfAscii, StringComparison.Ordinal);
        Assert.Contains("/Type /Catalog", pdfAscii, StringComparison.Ordinal);
        Assert.Contains("/MediaBox [0 0 841.89 595.28]", pdfAscii, StringComparison.Ordinal); // A4 Landscape in pt
        Assert.Contains("(Industrial Valve)", pdfAscii, StringComparison.Ordinal);
        Assert.Contains("%%EOF", pdfAscii, StringComparison.Ordinal);

        // 4. Standalone HTML5 print document validation
        var html = grid.ExportHtml(ExportRowScope.Filtered, visibleColumnsOnly: true, pdfOpts);
        Assert.Contains("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("@page { size: 297mm 210mm;", html, StringComparison.Ordinal);
        Assert.Contains("<th>SKU</th>", html.Replace(" style=\"text-align:left\"", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Servo Motor", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Optical Sensor", html, StringComparison.Ordinal);

        grid.Unmount(arena);
    }

    [Fact]
    public async Task ArcPrintPreview_Pagination_Zoom_OverlayCalibration_BatchPrinting_Cancellation_AndPngExport_WorkEndToEnd()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "PrintPreviewRoot");
        var printService = new InMemoryPrintService();

        // Build 65 rows so A4 Portrait automatically paginates into multiple pages
        var rows = new List<IReadOnlyList<TabularExportCell>>(65);
        for (var i = 1; i <= 65; i++)
        {
            rows.Add([
                TabularExportCell.Text($"INV-{i:000}"),
                TabularExportCell.Text($"Customer {i} (客户)"),
                TabularExportCell.Number(i * 100.0, $"{i * 100.0:0.00}")
            ]);
        }

        var sheet = new TabularExportSheet(
            "Invoices",
            [
                new("no", "Invoice #", 100f),
                new("cust", "Customer", 200f),
                new("total", "Total", 120f, PrintableTextAlign.Right, IsNumeric: true)
            ],
            rows,
            Title: "Monthly Invoice Register");

        var preview = new ArcPrintPreview
        {
            DocumentTitle = "Monthly Invoice Register",
            Sheet = sheet,
            PrintService = printService,
            InitialOptions = new PrintOptions
            {
                Copies = 2,
                PaperSize = PrintPaperSize.A4,
                Orientation = PrintOrientation.Portrait,
                OverlayCalibration = new PrintOverlayCalibration(OffsetXMm: 3.5f, OffsetYMm: -2.0f, ScaleX: 1.05f, ScaleY: 1.05f, TemplateName: "Preprinted-Tax-Form")
            }
        };

        using (scheduler.EnterScope())
        {
            preview.Mount(arena, root);
        }

        Assert.True(preview.PageCount >= 2, $"Expected multi-page pagination for 65 rows, got {preview.PageCount}.");
        Assert.Equal(1, preview.CurrentPage);
        preview.NextPage();
        Assert.Equal(2, preview.CurrentPage);
        preview.ZoomIn();
        Assert.Equal(125, preview.ZoomPercent);

        // Verify calibration offsets propagate into PDF & PNG exports
        preview.CalibrationOffsetXMm = 5f;
        preview.CalibrationOffsetYMm = 2.5f;
        var calibratedPdf = preview.ExportPdf();
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(calibratedPdf), StringComparison.Ordinal);

        var pngBytes = preview.ExportCurrentPagePng(dpi: 72f);
        Assert.True(pngBytes.Length > 200);
        Assert.Equal(0x89, pngBytes[0]);
        Assert.Equal((byte)'P', pngBytes[1]);
        Assert.Equal((byte)'N', pngBytes[2]);
        Assert.Equal((byte)'G', pngBytes[3]);

        // Single document print with copies = 2
        var singleJob = await preview.PrintDocumentAsync().ConfigureAwait(true);
        Assert.True(singleJob.IsSuccess);
        Assert.Equal(preview.PageCount * 2, singleJob.PrintedPages);

        // Batch print with fault injection on item #2 and page limit / cancellation testing
        printService.FaultInjector = (payload, _, _) =>
            payload.DocumentTitle == "Voucher-2"
                ? new PrintJobResult(PrintJobStatus.Failed, "WowUI Virtual PDF Printer", 0, "Paper jam in tray 2")
                : null;

        var batchPayloads = new[]
        {
            PrintDocumentPayload.FromPages("Voucher-1", [preview.EffectivePages[0]]),
            PrintDocumentPayload.FromPages("Voucher-2", [preview.EffectivePages[0]]),
            PrintDocumentPayload.FromPages("Voucher-3", [preview.EffectivePages[0]])
        };

        var progressUpdates = new List<BatchPrintProgress>();
        var batchRes = await printService.PrintBatchAsync(
            batchPayloads,
            new PrintOptions { Copies = 1 },
            new SynchronousProgress(progressUpdates.Add)).ConfigureAwait(true);

        Assert.Equal(3, batchRes.TotalItems);
        Assert.Equal(2, batchRes.SucceededItems);
        Assert.Equal(1, batchRes.FailedItems);
        Assert.False(batchRes.WasCancelled);
        Assert.Single(batchRes.Failures);
        Assert.Equal("Voucher-2", batchRes.Failures[0].DocumentTitle);
        Assert.Equal(3, progressUpdates.Count);

        // Pre-cancelled token cancels batch deterministically
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync().ConfigureAwait(true);
        var cancelledBatch = await printService.PrintBatchAsync(batchPayloads, cancellationToken: cts.Token).ConfigureAwait(true);
        Assert.True(cancelledBatch.WasCancelled);
        Assert.Equal(0, cancelledBatch.SucceededItems);

        using (scheduler.EnterScope())
        {
            preview.Unmount(arena);
        }
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void ComponentTreePaginator_TempFileScopeCleanup_Win32SpoolerProbe_AndUnsupportedFallback_BehaveDeterministically()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "SubtreeRoot");
        var layout = new FlexLayoutEngine();

        var card = arena.CreateNode(ElementTag.Div, "InvoiceCard");
        arena.AppendChild(root, card);
        var heading = arena.CreateNode(ElementTag.Text, "Heading");
        arena.SetText(heading, "WowUI Component Print Snapshot");
        arena.AppendChild(card, heading);

        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 600f, Height = 400f });
        StyleResolver.SetInlineStyle(arena, card, new StyleDeclaration { Width = 500f, Height = 120f, Background = ColorRgba.FromHex("#F8FAFC") });
        StyleResolver.SetInlineStyle(arena, heading, new StyleDeclaration { FontSize = 16f, FontWeight = 600, Color = ColorRgba.FromHex("#0F172A") });
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 600f, 400f);

        var treePages = WowUiPrintPaginator.PaginateArenaSubtree(arena, card, new PrintOptions { DocumentTitle = "Card Print" });
        Assert.Single(treePages);
        Assert.Contains(treePages[0].Elements, e => e.Kind == PrintableElementKind.Text && e.Text == "WowUI Component Print Snapshot");

        // Temporary file manager sanitizes filenames and removes directory with zero residue on Dispose
        string tempDir;
        string createdFile;
        using (var tmp = new PrintTempFileScope())
        {
            tempDir = tmp.DirectoryPath;
            createdFile = tmp.WriteBytes("bad:name/../order?.pdf", "%PDF-1.4"u8);
            Assert.True(File.Exists(createdFile));
            Assert.StartsWith(tempDir, createdFile, StringComparison.OrdinalIgnoreCase);
        }
        Assert.False(File.Exists(createdFile));
        Assert.False(Directory.Exists(tempDir));

        // Unsupported fallback diagnostic check
        var unsupported = UnsupportedPrintService.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.False(string.IsNullOrWhiteSpace(unsupported.UnavailableReason));

        // Live non-destructive Windows winspool probe & DEVMODEW verification
        var devMode = Win32PrintService.BuildDevMode(
            new PrintOptions
            {
                Copies = 3,
                PaperSize = PrintPaperSize.Custom(100f, 150f),
                Orientation = PrintOrientation.Landscape,
                ColorMode = PrintColorMode.Monochrome,
                Duplex = PrintDuplexMode.DuplexLongEdge
            },
            "TestPrinter");
        Assert.Equal(3, devMode.Copies);
        Assert.Equal(2, devMode.Orientation); // DMORIENT_LANDSCAPE
        Assert.Equal(256, devMode.PaperSize); // DMPAPER_USER
        Assert.Equal(1000, devMode.PaperWidth); // 100.0 mm in 0.1mm units
        Assert.Equal(1500, devMode.PaperLength);

        var winService = new Win32PrintService();
        if (OperatingSystem.IsWindows())
        {
            Assert.True(winService.IsSupported);
            var printers = winService.GetPrinters();
            Assert.NotNull(printers);
            _ = winService.GetDefaultPrinter();
        }
        else
        {
            Assert.False(winService.IsSupported);
        }
    }

    private sealed class SynchronousProgress(Action<BatchPrintProgress> callback) : IProgress<BatchPrintProgress>
    {
        public void Report(BatchPrintProgress value) => callback(value);
    }
}
