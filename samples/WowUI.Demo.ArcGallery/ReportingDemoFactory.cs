using WowUI.Platform.Abstractions;
using WowUI.Reporting;

namespace WowUI.Demo.ArcGallery;

/// <summary>
/// Builds a rich banded ERP Purchase Order report definition and typed zero-reflection dataset
/// showcased via <c>WowUI.Demo.ArcGallery --reporting-demo</c>.
/// </summary>
public static class ReportingDemoFactory
{
    public sealed record ErpOrderItem(string Department, string Sku, string Product, int Qty, double UnitPrice, bool Priority);

    public static ReportDesigner CreateDemoDesigner()
    {
        var items = new[]
        {
            new ErpOrderItem("Manufacturing", "SKU-101", "Industrial Servo Drive", 6, 420.0, true),
            new ErpOrderItem("Manufacturing", "SKU-108", "Optical Torque Sensor", 10, 185.0, false),
            new ErpOrderItem("Logistics", "SKU-204", "Handheld Barcode Terminal", 8, 310.0, true),
            new ErpOrderItem("Logistics", "SKU-219", "Thermal Label Roll Pack", 25, 24.0, false)
        };

        var dataSource = new TypedReportDataSource<ErpOrderItem>(items)
            .Field("Department", x => x.Department)
            .Field("Sku", x => x.Sku)
            .Field("Product", x => x.Product)
            .Field("Qty", x => x.Qty)
            .Field("UnitPrice", x => x.UnitPrice)
            .Field("LineTotal", x => x.Qty * x.UnitPrice)
            .Field("Priority", x => x.Priority);

        var def = new ReportDefinition
        {
            Name = "ErpPurchaseOrder",
            Title = "ERP Purchase Order Summary",
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CompanyName"] = "WowUI Manufacturing Co."
            }
        };

        def.GetOrCreateBand(ReportBandKind.ReportHeader, 10f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 140f,
            HeightMm = 7f,
            Expression = "@CompanyName + ' — Purchase Order Report'",
            Style = new ReportElementStyle { FontSizePt = 13f, Bold = true }
        });

        def.GetOrCreateBand(ReportBandKind.PageHeader, 8f).Elements.AddRange(
        [
            new ReportElementDefinition { Kind = ReportElementKind.Text, Name = "SKU", Text = "SKU", XMm = 0f, YMm = 1f, WidthMm = 32f, HeightMm = 5f, Style = new ReportElementStyle { Bold = true } },
            new ReportElementDefinition { Kind = ReportElementKind.Text, Name = "Product", Text = "Product", XMm = 34f, YMm = 1f, WidthMm = 72f, HeightMm = 5f, Style = new ReportElementStyle { Bold = true } },
            new ReportElementDefinition { Kind = ReportElementKind.Text, Name = "Qty", Text = "Qty", XMm = 108f, YMm = 1f, WidthMm = 24f, HeightMm = 5f, Style = new ReportElementStyle { Bold = true, Align = PrintableTextAlign.Right } },
            new ReportElementDefinition { Kind = ReportElementKind.Text, Name = "Total", Text = "Amount", XMm = 136f, YMm = 1f, WidthMm = 40f, HeightMm = 5f, Style = new ReportElementStyle { Bold = true, Align = PrintableTextAlign.Right } }
        ]);

        def.Groups.Add(new ReportGroupDefinition
        {
            GroupField = "Department",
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
                        WidthMm = 120f,
                        HeightMm = 5f,
                        Expression = "'Dept: ' + [GroupKey] + ' (' + [GroupCount] + ' items)'",
                        Style = new ReportElementStyle { Bold = true, BackgroundHex = "#F1F5F9" }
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
                        XMm = 90f,
                        YMm = 1f,
                        WidthMm = 86f,
                        HeightMm = 5f,
                        Expression = "'Subtotal: $' + Format(Sum([LineTotal]), '0.00')",
                        Style = new ReportElementStyle { Bold = true, Align = PrintableTextAlign.Right }
                    }
                ]
            }
        });

        def.GetOrCreateBand(ReportBandKind.Detail, 7.5f).Elements.AddRange(
        [
            new ReportElementDefinition { Id = "col-sku", Name = "SKU", Kind = ReportElementKind.Field, Expression = "[Sku]", XMm = 0f, YMm = 1f, WidthMm = 28f, HeightMm = 5f },
            new ReportElementDefinition { Id = "col-bar", Name = "Barcode", Kind = ReportElementKind.Barcode, BarcodeSymbology = "Code128", Expression = "[Sku]", XMm = 30f, YMm = 0.8f, WidthMm = 34f, HeightMm = 5.6f },
            new ReportElementDefinition { Id = "col-prod", Name = "Product", Kind = ReportElementKind.Field, Expression = "[Product]", XMm = 66f, YMm = 1f, WidthMm = 54f, HeightMm = 5f },
            new ReportElementDefinition { Id = "col-qty", Name = "Qty", Kind = ReportElementKind.Field, Expression = "[Qty]", XMm = 122f, YMm = 1f, WidthMm = 18f, HeightMm = 5f, Style = new ReportElementStyle { Align = PrintableTextAlign.Right } },
            new ReportElementDefinition { Id = "col-amt", Name = "Amount", Kind = ReportElementKind.Field, Expression = "[LineTotal]", XMm = 142f, YMm = 1f, WidthMm = 34f, HeightMm = 5f, Style = new ReportElementStyle { Align = PrintableTextAlign.Right, FormatString = "0.00" } }
        ]);

        def.GetOrCreateBand(ReportBandKind.ReportFooter, 9f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 80f,
            YMm = 1.5f,
            WidthMm = 96f,
            HeightMm = 6f,
            Expression = "'Grand Total: $' + Format(Sum([LineTotal]), '0.00')",
            Style = new ReportElementStyle { FontSizePt = 10.5f, Bold = true, Align = PrintableTextAlign.Right }
        });

        def.GetOrCreateBand(ReportBandKind.PageFooter, 8f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 110f,
            YMm = 1f,
            WidthMm = 66f,
            HeightMm = 5f,
            Expression = "'Page ' + [PageNumber] + ' / ' + [TotalPages]",
            Style = new ReportElementStyle { FontSizePt = 8.5f, Align = PrintableTextAlign.Right }
        });

        return new ReportDesigner
        {
            InitialDefinition = def,
            DataSource = dataSource
        };
    }
}
