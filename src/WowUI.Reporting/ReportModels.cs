using System.Text.Json;
using System.Text.Json.Serialization;
using WowUI.Platform.Abstractions;

namespace WowUI.Reporting;

/// <summary>Banded report section classification.</summary>
public enum ReportBandKind : byte
{
    ReportHeader = 0,
    PageHeader = 1,
    GroupHeader = 2,
    Detail = 3,
    GroupFooter = 4,
    PageFooter = 5,
    ReportFooter = 6
}

/// <summary>Visual element kind placed inside a <see cref="ReportBandDefinition"/>.</summary>
public enum ReportElementKind : byte
{
    Text = 0,
    Field = 1,
    Image = 2,
    Line = 3,
    Rectangle = 4,
    CheckBox = 5,
    Barcode = 6,
    Table = 7,
    Subreport = 8
}

/// <summary>Built-in and custom aggregation operators for report fields and group/report footers.</summary>
public enum ReportAggregateKind : byte
{
    None = 0,
    Sum = 1,
    Average = 2,
    Count = 3,
    Min = 4,
    Max = 5,
    Custom = 6
}

/// <summary>Sort direction applied to report detail records or group keys.</summary>
public enum ReportSortDirection : byte
{
    Ascending = 0,
    Descending = 1
}

/// <summary>Sorting rule over a bound field name.</summary>
public sealed class ReportSortRule
{
    public string FieldName { get; set; } = string.Empty;
    public ReportSortDirection Direction { get; set; } = ReportSortDirection.Ascending;
}

/// <summary>Column definition inside a <see cref="ReportElementKind.Table"/> element.</summary>
public sealed class ReportTableColumn
{
    public string Header { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public float WidthMm { get; set; } = 30f;
    public PrintableTextAlign Align { get; set; } = PrintableTextAlign.Left;
    public string? FormatString { get; set; }
}

/// <summary>Visual typography, color, and border properties for a <see cref="ReportElementDefinition"/>.</summary>
public sealed class ReportElementStyle
{
    public float FontSizePt { get; set; } = 9.5f;
    public bool Bold { get; set; }
    public bool Monospace { get; set; }
    public PrintableTextAlign Align { get; set; } = PrintableTextAlign.Left;
    public string ForegroundHex { get; set; } = "#1E293B";
    public string? BackgroundHex { get; set; }
    public string? BorderHex { get; set; }
    public float BorderWidthMm { get; set; } = 0.2f;
    public string? FormatString { get; set; }

    public ReportElementStyle Clone() => new()
    {
        FontSizePt = FontSizePt,
        Bold = Bold,
        Monospace = Monospace,
        Align = Align,
        ForegroundHex = ForegroundHex,
        BackgroundHex = BackgroundHex,
        BorderHex = BorderHex,
        BorderWidthMm = BorderWidthMm,
        FormatString = FormatString
    };
}

/// <summary>Serializable visual element positioned in millimeters within a <see cref="ReportBandDefinition"/>.</summary>
public sealed class ReportElementDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public ReportElementKind Kind { get; set; } = ReportElementKind.Text;
    public string Name { get; set; } = string.Empty;
    public float XMm { get; set; }
    public float YMm { get; set; }
    public float WidthMm { get; set; } = 45f;
    public float HeightMm { get; set; } = 6f;
    public string? Text { get; set; }
    public string? Expression { get; set; }
    public string? VisibleExpression { get; set; }
    public ReportAggregateKind Aggregate { get; set; } = ReportAggregateKind.None;
    public string? CustomAggregateName { get; set; }
    public string? BarcodeSymbology { get; set; }
    public byte[]? ImageRgba { get; set; }
    public int ImagePixelWidth { get; set; }
    public int ImagePixelHeight { get; set; }
    public List<ReportTableColumn>? TableColumns { get; set; }
    public ReportDefinition? Subreport { get; set; }
    public string? SubreportRelationKey { get; set; }
    public ReportElementStyle Style { get; set; } = new();
}

/// <summary>Serializable report band containing positioned <see cref="Elements"/>.</summary>
public sealed class ReportBandDefinition
{
    public ReportBandKind Kind { get; set; } = ReportBandKind.Detail;
    public float HeightMm { get; set; } = 8f;
    public string? VisibleExpression { get; set; }
    public List<ReportElementDefinition> Elements { get; set; } = [];
}

/// <summary>Hierarchical grouping level with optional <see cref="HeaderBand"/> and <see cref="FooterBand"/>.</summary>
public sealed class ReportGroupDefinition
{
    public string GroupField { get; set; } = string.Empty;
    public ReportSortDirection SortDirection { get; set; } = ReportSortDirection.Ascending;
    public ReportBandDefinition? HeaderBand { get; set; }
    public ReportBandDefinition? FooterBand { get; set; }
}

/// <summary>
/// Root serializable banded report definition supporting Native AOT JSON round-trip via <see cref="ReportJsonContext"/>.
/// </summary>
public sealed class ReportDefinition
{
    public string Name { get; set; } = "UntitledReport";
    public string Title { get; set; } = "Report";
    public PrintPaperKind PaperKind { get; set; } = PrintPaperKind.A4;
    public float CustomPaperWidthMm { get; set; } = 210f;
    public float CustomPaperHeightMm { get; set; } = 297f;
    public PrintOrientation Orientation { get; set; } = PrintOrientation.Portrait;
    public PrintPageMargins Margins { get; set; } = PrintPageMargins.Default;
    public string? FilterExpression { get; set; }
    public List<ReportSortRule> Sorts { get; set; } = [];
    public List<ReportGroupDefinition> Groups { get; set; } = [];
    public List<ReportBandDefinition> Bands { get; set; } = [];
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Resolves the physical <see cref="PrintPaperSize"/> configured on this report.</summary>
    public PrintPaperSize ResolvePaperSize() => PaperKind switch
    {
        PrintPaperKind.Letter => PrintPaperSize.Letter,
        PrintPaperKind.Legal => PrintPaperSize.Legal,
        PrintPaperKind.A3 => PrintPaperSize.A3,
        PrintPaperKind.A5 => PrintPaperSize.A5,
        PrintPaperKind.Custom => PrintPaperSize.Custom(CustomPaperWidthMm, CustomPaperHeightMm),
        _ => PrintPaperSize.A4
    };

    /// <summary>Finds the first band matching <paramref name="kind"/>, or <see langword="null"/>.</summary>
    public ReportBandDefinition? FindBand(ReportBandKind kind)
    {
        for (var i = 0; i < Bands.Count; i++)
        {
            if (Bands[i].Kind == kind) return Bands[i];
        }
        return null;
    }

    /// <summary>Gets or creates the band for <paramref name="kind"/>.</summary>
    public ReportBandDefinition GetOrCreateBand(ReportBandKind kind, float defaultHeightMm = 8f)
    {
        if (FindBand(kind) is { } existing) return existing;
        var created = new ReportBandDefinition { Kind = kind, HeightMm = defaultHeightMm };
        Bands.Add(created);
        return created;
    }

    /// <summary>Normalizes collections, case-insensitive parameter lookup, unique element IDs, and finite coordinates after deserialization.</summary>
    public ReportDefinition Normalize() => NormalizeCore(null);

    private ReportDefinition NormalizeCore(HashSet<ReportDefinition>? visited)
    {
        visited ??= new HashSet<ReportDefinition>(ReferenceEqualityComparer.Instance);
        if (!visited.Add(this))
        {
            return this;
        }

        Name = string.IsNullOrWhiteSpace(Name) ? "UntitledReport" : Name;
        Title ??= string.Empty;
        CustomPaperWidthMm = SanitizePositive(CustomPaperWidthMm, 210f, 20f);
        CustomPaperHeightMm = SanitizePositive(CustomPaperHeightMm, 297f, 20f);
        Margins = new PrintPageMargins(
            SanitizeNonNegative(Margins.TopMm, 12f),
            SanitizeNonNegative(Margins.RightMm, 12f),
            SanitizeNonNegative(Margins.BottomMm, 12f),
            SanitizeNonNegative(Margins.LeftMm, 12f));

        // Ensure case-insensitive parameter dictionary even after System.Text.Json deserialization.
        var normalizedParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Parameters is not null)
        {
            foreach (var kv in Parameters)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    normalizedParams[kv.Key] = kv.Value ?? string.Empty;
                }
            }
        }
        Parameters = normalizedParams;

        Sorts ??= [];
        Sorts.RemoveAll(static s => s is null);
        Groups ??= [];
        Groups.RemoveAll(static g => g is null);
        Bands ??= [];
        Bands.RemoveAll(static b => b is null);

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Bands.Count; i++)
        {
            NormalizeBand(Bands[i], seenIds, visited);
        }

        for (var g = 0; g < Groups.Count; g++)
        {
            Groups[g].GroupField ??= string.Empty;
            if (Groups[g].HeaderBand is { } gh) NormalizeBand(gh, seenIds, visited);
            if (Groups[g].FooterBand is { } gf) NormalizeBand(gf, seenIds, visited);
        }

        return this;
    }

    /// <summary>Serializes this report definition to formatted UTF-8 JSON without reflection.</summary>
    public string ToJson()
    {
        Normalize();
        return JsonSerializer.Serialize(this, ReportJsonContext.Default.ReportDefinition);
    }

    /// <summary>Deserializes a <see cref="ReportDefinition"/> from JSON without reflection.</summary>
    public static ReportDefinition FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var parsed = JsonSerializer.Deserialize(json, ReportJsonContext.Default.ReportDefinition)
            ?? throw new JsonException("Deserialized ReportDefinition was null.");
        return parsed.Normalize();
    }

    /// <summary>Creates a deep clone via source-generated JSON round-trip (used by designer Undo/Redo snapshots).</summary>
    public ReportDefinition DeepClone() => FromJson(ToJson());

    private static void NormalizeBand(ReportBandDefinition band, HashSet<string> seenIds, HashSet<ReportDefinition> visited)
    {
        band.HeightMm = SanitizePositive(band.HeightMm, 8f, 1f);
        band.Elements ??= [];
        band.Elements.RemoveAll(static el => el is null);
        for (var i = 0; i < band.Elements.Count; i++)
        {
            var el = band.Elements[i];
            if (string.IsNullOrWhiteSpace(el.Id) || !seenIds.Add(el.Id))
            {
                string candidate;
                do
                {
                    candidate = Guid.NewGuid().ToString("N")[..8];
                }
                while (!seenIds.Add(candidate));
                el.Id = candidate;
            }

            el.Name ??= string.Empty;
            el.XMm = SanitizeNonNegative(el.XMm, 0f);
            el.YMm = SanitizeNonNegative(el.YMm, 0f);
            el.WidthMm = SanitizePositive(el.WidthMm, 40f, 0.5f);
            el.HeightMm = el.Kind == ReportElementKind.Line
                ? SanitizeNonNegative(el.HeightMm, 0.4f)
                : SanitizePositive(el.HeightMm, 6f, 0.5f);
            el.Style ??= new ReportElementStyle();
            el.Style.FontSizePt = SanitizePositive(el.Style.FontSizePt, 9.5f, 4f);
            el.Style.BorderWidthMm = SanitizeNonNegative(el.Style.BorderWidthMm, 0.2f);
            el.Style.ForegroundHex = string.IsNullOrWhiteSpace(el.Style.ForegroundHex) ? "#1E293B" : el.Style.ForegroundHex;
            if (el.TableColumns is not null)
            {
                el.TableColumns.RemoveAll(static c => c is null);
                for (var c = 0; c < el.TableColumns.Count; c++)
                {
                    el.TableColumns[c].Header ??= string.Empty;
                    el.TableColumns[c].Expression ??= string.Empty;
                    el.TableColumns[c].WidthMm = SanitizePositive(el.TableColumns[c].WidthMm, 30f, 4f);
                }
            }
            el.Subreport?.NormalizeCore(visited);
        }
    }

    private static float SanitizePositive(float value, float fallback, float min)
        => float.IsFinite(value) && value >= min ? value : fallback;

    private static float SanitizeNonNegative(float value, float fallback)
        => float.IsFinite(value) && value >= 0f ? value : fallback;
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReferenceHandler = JsonKnownReferenceHandler.IgnoreCycles)]
[JsonSerializable(typeof(ReportDefinition))]
public partial class ReportJsonContext : JsonSerializerContext;
