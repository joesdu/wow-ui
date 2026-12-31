using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;

namespace WowUI.Reporting;

/// <summary>
/// Interactive visual banded report designer (<c>ReportDesigner.wowui</c> + <c>ReportDesigner.wowui.cs</c>)
/// providing toolbox element insertion, grid-snapped drag/move/resize &amp; alignment, data-field binding,
/// property inspection, 64-step atomic Undo/Redo, source-generated JSON save/load, and live <see cref="ReportViewer"/> preview.
/// </summary>
public partial class ReportDesigner
{
    private const int MaxUndoDepth = 64;

    internal sealed record ToolboxEntry(string Key, string Label, ReportElementKind Kind);
    internal sealed record BandElementView(string Id, string SummaryLabel, bool IsSelected);
    internal sealed record BandSectionView(string Key, ReportBandKind Kind, string Title, bool IsSelected, IReadOnlyList<BandElementView> Elements);

    private static readonly string[] DefaultFieldNames = ["Code", "Name", "Qty", "Amount"];

    private static readonly ToolboxEntry[] BuiltInTools =
    [
        new("text", "Text Label", ReportElementKind.Text),
        new("field", "Bound Field", ReportElementKind.Field),
        new("rect", "Rectangle", ReportElementKind.Rectangle),
        new("line", "Divider Line", ReportElementKind.Line),
        new("check", "CheckBox", ReportElementKind.CheckBox),
        new("barcode", "Barcode", ReportElementKind.Barcode),
        new("table", "Table", ReportElementKind.Table)
    ];

    private readonly List<string> _undoStack = [];
    private readonly List<string> _redoStack = [];
    private Signal<int>? _revisionSignal;
    private int _revisionCounter;

    private ReportDefinition? _workingDefinition;
    private ReportDefinition? _observedInitialDefinition;
    private bool _hasUserEdits;
    private ReportBandKind _selectedBandKind = ReportBandKind.Detail;
    private string _selectedBandKey = "b-Detail";
    private string? _selectedElementId;
    private bool _isPreviewMode;

    /// <summary>Active mutable <see cref="ReportDefinition"/> edited by the designer.</summary>
    public ReportDefinition ActiveDefinition
    {
        get
        {
            _ = ObserveRevision();
            if (_workingDefinition is null || (!_hasUserEdits && !ReferenceEquals(_observedInitialDefinition, InitialDefinition)))
            {
                _observedInitialDefinition = InitialDefinition;
                _workingDefinition = InitialDefinition?.DeepClone() ?? CreateStarterDefinition();
            }
            return _workingDefinition;
        }
    }

    internal int ActiveRevision => ObserveRevision();

    /// <summary>True when the live <see cref="ReportViewer"/> preview tab is active.</summary>
    public bool IsPreviewMode
    {
        get
        {
            _ = ObserveRevision();
            return _isPreviewMode;
        }
        set
        {
            _isPreviewMode = value;
            BumpRevision();
        }
    }

    /// <summary>Currently active <see cref="ReportBandKind"/> receiving toolbox insertions.</summary>
    public ReportBandKind SelectedBandKind
    {
        get
        {
            _ = ObserveRevision();
            return _selectedBandKind;
        }
    }

    /// <summary>Unique identifier of the currently selected band (e.g. <c>b-Detail</c>, <c>gh-0</c>, <c>gf-0</c>).</summary>
    public string SelectedBandKey
    {
        get
        {
            _ = ObserveRevision();
            return _selectedBandKey;
        }
    }

    /// <summary>Currently selected <see cref="ReportElementDefinition"/> on the canvas, or <see langword="null"/>.</summary>
    public ReportElementDefinition? SelectedElement
    {
        get
        {
            _ = ObserveRevision();
            return FindElementById(_selectedElementId, out _, out _);
        }
    }

    public bool CanUndo
    {
        get
        {
            _ = ObserveRevision();
            return _undoStack.Count > 0;
        }
    }

    public bool CanRedo
    {
        get
        {
            _ = ObserveRevision();
            return _redoStack.Count > 0;
        }
    }

    internal static IReadOnlyList<ToolboxEntry> ToolboxItems => BuiltInTools;

    internal IReadOnlyList<string> AvailableFieldNames
    {
        get
        {
            _ = ObserveRevision();
            if (DataSource is not null && DataSource.SchemaFields.Count > 0)
            {
                // Deduplicate schema field keys for keyed @for rendering safety
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var list = new List<string>(DataSource.SchemaFields.Count);
                for (var i = 0; i < DataSource.SchemaFields.Count; i++)
                {
                    var fld = DataSource.SchemaFields[i];
                    if (!string.IsNullOrWhiteSpace(fld) && seen.Add(fld))
                    {
                        list.Add(fld);
                    }
                }
                if (list.Count > 0) return list;
            }
            return DefaultFieldNames;
        }
    }

    internal string DesignerSummaryText
    {
        get
        {
            var def = ActiveDefinition;
            var totalEls = 0;
            for (var i = 0; i < def.Bands.Count; i++) totalEls += def.Bands[i].Elements.Count;
            for (var g = 0; g < def.Groups.Count; g++)
            {
                totalEls += def.Groups[g].HeaderBand?.Elements.Count ?? 0;
                totalEls += def.Groups[g].FooterBand?.Elements.Count ?? 0;
            }
            var gridActive = SnapToGrid && float.IsFinite(GridSizeMm) && GridSizeMm > 0.1f;
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{def.Bands.Count} bands · {totalEls} elements · Grid {(gridActive ? $"{GridSizeMm:0.#}mm" : "Off")} · {CanvasZoomPercent}%");
        }
    }

    internal string SelectedElementIdText => SelectedElement?.Id ?? "-";
    internal string SelectedElementKindText => SelectedElement?.Kind.ToString() ?? "-";

    internal string SelectedElementBoundsText
        => SelectedElement is { } el
            ? string.Create(CultureInfo.InvariantCulture, $"({el.XMm:0.#}, {el.YMm:0.#}) {el.WidthMm:0.#}×{el.HeightMm:0.#}mm")
            : "-";

    internal string SelectedElementExprText
        => SelectedElement is { } el
            ? (!string.IsNullOrWhiteSpace(el.Expression) ? el.Expression! : (el.Text ?? string.Empty))
            : "-";

    internal IReadOnlyList<BandSectionView> BandViews
    {
        get
        {
            var def = ActiveDefinition;
            var views = new List<BandSectionView>(def.Bands.Count + (def.Groups.Count * 2));
            for (var i = 0; i < def.Bands.Count; i++)
            {
                var b = def.Bands[i];
                var key = b.Kind is ReportBandKind.ReportHeader or ReportBandKind.PageHeader or ReportBandKind.Detail or ReportBandKind.PageFooter or ReportBandKind.ReportFooter
                    ? $"b-{b.Kind}"
                    : string.Create(CultureInfo.InvariantCulture, $"b-{i}-{b.Kind}");
                views.Add(BuildBandView(key, b));
            }
            for (var g = 0; g < def.Groups.Count; g++)
            {
                var groupField = def.Groups[g].GroupField;
                if (def.Groups[g].HeaderBand is { } gh)
                {
                    var ghKey = string.Create(CultureInfo.InvariantCulture, $"gh-{g}");
                    views.Add(BuildBandView(ghKey, gh, $"GroupHeader ({groupField})"));
                }
                if (def.Groups[g].FooterBand is { } gf)
                {
                    var gfKey = string.Create(CultureInfo.InvariantCulture, $"gf-{g}");
                    views.Add(BuildBandView(gfKey, gf, $"GroupFooter ({groupField})"));
                }
            }
            return views;
        }
    }

    /// <summary>Selects <paramref name="bandKind"/> as the active target band.</summary>
    public void SelectBand(ReportBandKind bandKind)
    {
        _selectedBandKind = bandKind;
        var def = ActiveDefinition;
        if (bandKind == ReportBandKind.GroupHeader && def.Groups.Count > 0)
        {
            _selectedBandKey = "gh-0";
        }
        else if (bandKind == ReportBandKind.GroupFooter && def.Groups.Count > 0)
        {
            _selectedBandKey = "gf-0";
        }
        else
        {
            _selectedBandKey = $"b-{bandKind}";
        }
        BumpRevision();
    }

    /// <summary>Selects a specific top-level or group band by its unique <paramref name="bandKey"/> (e.g. <c>b-Detail</c>, <c>gh-0</c>, <c>gf-0</c>).</summary>
    public bool SelectBandByKey(string bandKey)
    {
        if (string.IsNullOrWhiteSpace(bandKey)) return false;
        var resolved = TryResolveBandByKey(ActiveDefinition, bandKey, createIfMissing: false);
        if (resolved is null) return false;
        _selectedBandKey = bandKey;
        _selectedBandKind = resolved.Kind;
        BumpRevision();
        return true;
    }

    /// <summary>Selects an element by <paramref name="elementId"/> across all bands (including group headers and footers).</summary>
    public bool SelectElement(string? elementId)
    {
        if (string.IsNullOrWhiteSpace(elementId))
        {
            _selectedElementId = null;
            BumpRevision();
            return false;
        }

        var found = FindElementById(elementId, out var ownerBand, out var ownerBandKey);
        if (found is null) return false;
        _selectedElementId = found.Id;
        if (ownerBand is not null) _selectedBandKind = ownerBand.Kind;
        if (!string.IsNullOrEmpty(ownerBandKey)) _selectedBandKey = ownerBandKey;
        BumpRevision();
        return true;
    }

    /// <summary>Inserts a new element of <paramref name="kind"/> into <paramref name="bandKind"/> (recording an Undo snapshot).</summary>
    public ReportElementDefinition AddElement(
        ReportBandKind bandKind,
        ReportElementKind kind,
        float xMm = 0f,
        float yMm = 0f,
        float widthMm = 40f,
        float heightMm = 6f,
        string? text = null,
        string? expression = null)
    {
        var def = ActiveDefinition;
        string targetKey;
        if (bandKind == _selectedBandKind && !string.IsNullOrEmpty(_selectedBandKey))
        {
            targetKey = _selectedBandKey;
        }
        else if (bandKind == ReportBandKind.GroupHeader && def.Groups.Count > 0)
        {
            targetKey = "gh-0";
        }
        else if (bandKind == ReportBandKind.GroupFooter && def.Groups.Count > 0)
        {
            targetKey = "gf-0";
        }
        else
        {
            targetKey = $"b-{bandKind}";
        }

        return AddElementToBandCore(targetKey, bandKind, kind, xMm, yMm, widthMm, heightMm, text, expression);
    }

    /// <summary>Inserts a bound <c>[fieldName]</c> element into the currently selected band.</summary>
    public ReportElementDefinition AddBoundFieldElement(string fieldName)
    {
        var band = ResolveActiveTargetBand();
        var nextX = band.Elements.Count * 42f;
        return AddElementToBandCore(_selectedBandKey, _selectedBandKind, ReportElementKind.Field, xMm: nextX, yMm: 1f, widthMm: 40f, heightMm: 6f, text: fieldName, expression: $"[{fieldName}]");
    }

    /// <summary>Drags / moves <paramref name="elementId"/> to <c>(xMm, yMm)</c>, applying grid snapping when <see cref="SnapToGrid"/> is enabled.</summary>
    public bool MoveElement(string elementId, float xMm, float yMm)
    {
        var el = FindElementById(elementId, out _, out _);
        if (el is null) return false;
        RecordUndoSnapshot();
        el.XMm = MathF.Max(0f, SnapCoordinate(xMm));
        el.YMm = MathF.Max(0f, SnapCoordinate(yMm));
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Resizes <paramref name="elementId"/> to <c>(widthMm, heightMm)</c>, applying grid snapping when <see cref="SnapToGrid"/> is enabled.</summary>
    public bool ResizeElement(string elementId, float widthMm, float heightMm)
    {
        var el = FindElementById(elementId, out _, out _);
        if (el is null) return false;
        RecordUndoSnapshot();
        el.WidthMm = MathF.Max(2f, SnapCoordinate(widthMm));
        var minH = el.Kind == ReportElementKind.Line ? 0.2f : 1f;
        el.HeightMm = MathF.Max(minH, SnapCoordinate(heightMm));
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Applies an atomic property edit to <paramref name="elementId"/> with full Undo/Redo support.</summary>
    public bool UpdateElement(string elementId, Action<ReportElementDefinition> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        var el = FindElementById(elementId, out _, out _);
        if (el is null) return false;
        RecordUndoSnapshot();
        mutator(el);
        SanitizeElementBounds(el);
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Deletes <paramref name="elementId"/> from its containing band.</summary>
    public bool DeleteElement(string elementId)
    {
        var el = FindElementById(elementId, out var band, out _);
        if (el is null || band is null) return false;
        RecordUndoSnapshot();
        band.Elements.Remove(el);
        if (_selectedElementId == elementId) _selectedElementId = null;
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Aligns all elements in the currently selected band (including group bands) to the leftmost element's X coordinate.</summary>
    public bool AlignSelectedBandElementsLeft()
    {
        var band = TryResolveBandByKey(ActiveDefinition, _selectedBandKey, createIfMissing: false)
                   ?? ActiveDefinition.FindBand(_selectedBandKind);
        if (band is null || band.Elements.Count <= 1) return false;
        var minX = band.Elements[0].XMm;
        for (var i = 1; i < band.Elements.Count; i++) minX = MathF.Min(minX, band.Elements[i].XMm);

        RecordUndoSnapshot();
        for (var i = 0; i < band.Elements.Count; i++) band.Elements[i].XMm = MathF.Max(0f, minX);
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Reverts the most recent designer mutation.</summary>
    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        _redoStack.Add(ActiveDefinition.ToJson());
        var prevJson = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _workingDefinition = ReportDefinition.FromJson(prevJson);
        _hasUserEdits = _undoStack.Count > 0;
        RevalidateSelectionAfterRestore();
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Re-applies the most recently undone designer mutation.</summary>
    public bool Redo()
    {
        if (_redoStack.Count == 0) return false;
        _undoStack.Add(ActiveDefinition.ToJson());
        var nextJson = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _workingDefinition = ReportDefinition.FromJson(nextJson);
        _hasUserEdits = true;
        RevalidateSelectionAfterRestore();
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Serializes the active <see cref="ReportDefinition"/> to Native-AOT-safe JSON.</summary>
    public string SaveJson() => ActiveDefinition.ToJson();

    /// <summary>Loads a <see cref="ReportDefinition"/> from JSON (recording an Undo snapshot).</summary>
    public void LoadJson(string json)
    {
        var parsed = ReportDefinition.FromJson(json);
        RecordUndoSnapshot();
        _workingDefinition = parsed;
        _hasUserEdits = true;
        _selectedElementId = null;
        _selectedBandKind = ReportBandKind.Detail;
        _selectedBandKey = "b-Detail";
        NotifyDefinitionMutated();
    }

    protected override void OnUnmounting()
    {
        _revisionSignal = null;
        base.OnUnmounting();
    }

    private ReportElementDefinition AddElementToBandCore(
        string bandKey,
        ReportBandKind bandKind,
        ReportElementKind kind,
        float xMm,
        float yMm,
        float widthMm,
        float heightMm,
        string? text,
        string? expression)
    {
        RecordUndoSnapshot();
        var band = TryResolveBandByKey(ActiveDefinition, bandKey, createIfMissing: true)
                   ?? ActiveDefinition.GetOrCreateBand(bandKind);
        var fields = AvailableFieldNames;
        var defaultFieldExpr = fields.Count > 0 ? $"[{fields[0]}]" : "[Field]";
        var effectiveHeight = kind == ReportElementKind.Line && MathF.Abs(heightMm - 6f) < 0.01f ? 0.4f : heightMm;
        var minH = kind == ReportElementKind.Line ? 0.2f : 1f;

        var el = new ReportElementDefinition
        {
            Kind = kind,
            Name = $"{kind}_{band.Elements.Count + 1}",
            XMm = MathF.Max(0f, SnapCoordinate(xMm)),
            YMm = MathF.Max(0f, SnapCoordinate(yMm)),
            WidthMm = MathF.Max(2f, SnapCoordinate(widthMm)),
            HeightMm = MathF.Max(minH, SnapCoordinate(effectiveHeight)),
            Text = text ?? (kind == ReportElementKind.Text ? "Label" : null),
            Expression = expression ?? (kind == ReportElementKind.Field ? defaultFieldExpr : null)
        };
        band.Elements.Add(el);
        _selectedBandKind = band.Kind;
        _selectedBandKey = bandKey;
        _selectedElementId = el.Id;
        NotifyDefinitionMutated();
        return el;
    }

    private ReportBandDefinition ResolveActiveTargetBand()
        => TryResolveBandByKey(ActiveDefinition, _selectedBandKey, createIfMissing: true)
           ?? ActiveDefinition.GetOrCreateBand(_selectedBandKind);

    private static ReportBandDefinition? TryResolveBandByKey(ReportDefinition def, string? bandKey, bool createIfMissing)
    {
        if (string.IsNullOrWhiteSpace(bandKey)) return null;

        if (bandKey.StartsWith("gh-", StringComparison.Ordinal)
            && int.TryParse(bandKey.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ghIdx)
            && (uint)ghIdx < (uint)def.Groups.Count)
        {
            if (def.Groups[ghIdx].HeaderBand is null && createIfMissing)
            {
                def.Groups[ghIdx].HeaderBand = new ReportBandDefinition { Kind = ReportBandKind.GroupHeader, HeightMm = 7f };
            }
            return def.Groups[ghIdx].HeaderBand;
        }

        if (bandKey.StartsWith("gf-", StringComparison.Ordinal)
            && int.TryParse(bandKey.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var gfIdx)
            && (uint)gfIdx < (uint)def.Groups.Count)
        {
            if (def.Groups[gfIdx].FooterBand is null && createIfMissing)
            {
                def.Groups[gfIdx].FooterBand = new ReportBandDefinition { Kind = ReportBandKind.GroupFooter, HeightMm = 7f };
            }
            return def.Groups[gfIdx].FooterBand;
        }

        if (bandKey.StartsWith("b-", StringComparison.Ordinal))
        {
            var rest = bandKey.AsSpan(2);
            if (Enum.TryParse<ReportBandKind>(rest, ignoreCase: false, out var kind))
            {
                return createIfMissing ? def.GetOrCreateBand(kind) : def.FindBand(kind);
            }

            var dash = rest.IndexOf('-');
            if (dash > 0
                && int.TryParse(rest[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bIdx)
                && (uint)bIdx < (uint)def.Bands.Count)
            {
                return def.Bands[bIdx];
            }
        }

        return null;
    }

    private static void SanitizeElementBounds(ReportElementDefinition el)
    {
        el.XMm = float.IsFinite(el.XMm) && el.XMm >= 0f ? el.XMm : 0f;
        el.YMm = float.IsFinite(el.YMm) && el.YMm >= 0f ? el.YMm : 0f;
        el.WidthMm = float.IsFinite(el.WidthMm) && el.WidthMm >= 0.5f ? el.WidthMm : 2f;
        var minH = el.Kind == ReportElementKind.Line ? 0.2f : 0.5f;
        el.HeightMm = float.IsFinite(el.HeightMm) && el.HeightMm >= minH ? el.HeightMm : minH;
        el.Style ??= new ReportElementStyle();
    }

    private void RevalidateSelectionAfterRestore()
    {
        if (_selectedElementId is not null && FindElementById(_selectedElementId, out _, out _) is null)
        {
            _selectedElementId = null;
        }
        if (TryResolveBandByKey(ActiveDefinition, _selectedBandKey, createIfMissing: false) is null)
        {
            _selectedBandKind = ReportBandKind.Detail;
            _selectedBandKey = "b-Detail";
        }
    }

    private float SnapCoordinate(float valueMm)
    {
        if (!float.IsFinite(valueMm)) return 0f;
        if (!SnapToGrid || !float.IsFinite(GridSizeMm) || GridSizeMm <= 0.1f) return MathF.Round(valueMm, 2);
        return MathF.Round(valueMm / GridSizeMm) * GridSizeMm;
    }

    private void RecordUndoSnapshot()
    {
        var json = ActiveDefinition.ToJson();
        if (_undoStack.Count >= MaxUndoDepth) _undoStack.RemoveAt(0);
        _undoStack.Add(json);
        _redoStack.Clear();
        _hasUserEdits = true;
    }

    private void NotifyDefinitionMutated()
    {
        BumpRevision();
        OnDefinitionChanged?.Invoke(ActiveDefinition);
    }

    private int ObserveRevision()
    {
        _revisionSignal ??= new Signal<int>(_revisionCounter, ReactiveScheduler.Current);
        return _revisionSignal.Value;
    }

    private void BumpRevision()
    {
        _revisionCounter++;
        if (_revisionSignal is not null) _revisionSignal.Value = _revisionCounter;
    }

    private ReportElementDefinition? FindElementById(string? id, out ReportBandDefinition? ownerBand, out string ownerBandKey)
    {
        ownerBand = null;
        ownerBandKey = string.Empty;
        if (string.IsNullOrWhiteSpace(id)) return null;
        var def = _workingDefinition ?? InitialDefinition;
        if (def is null) return null;

        for (var i = 0; i < def.Bands.Count; i++)
        {
            var b = def.Bands[i];
            for (var e = 0; e < b.Elements.Count; e++)
            {
                if (b.Elements[e].Id == id)
                {
                    ownerBand = b;
                    ownerBandKey = b.Kind is ReportBandKind.ReportHeader or ReportBandKind.PageHeader or ReportBandKind.Detail or ReportBandKind.PageFooter or ReportBandKind.ReportFooter
                        ? $"b-{b.Kind}"
                        : string.Create(CultureInfo.InvariantCulture, $"b-{i}-{b.Kind}");
                    return b.Elements[e];
                }
            }
        }

        for (var g = 0; g < def.Groups.Count; g++)
        {
            if (def.Groups[g].HeaderBand is { } gh)
            {
                for (var e = 0; e < gh.Elements.Count; e++)
                {
                    if (gh.Elements[e].Id == id)
                    {
                        ownerBand = gh;
                        ownerBandKey = string.Create(CultureInfo.InvariantCulture, $"gh-{g}");
                        return gh.Elements[e];
                    }
                }
            }
            if (def.Groups[g].FooterBand is { } gf)
            {
                for (var e = 0; e < gf.Elements.Count; e++)
                {
                    if (gf.Elements[e].Id == id)
                    {
                        ownerBand = gf;
                        ownerBandKey = string.Create(CultureInfo.InvariantCulture, $"gf-{g}");
                        return gf.Elements[e];
                    }
                }
            }
        }
        return null;
    }

    private BandSectionView BuildBandView(string key, ReportBandDefinition band, string? customTitle = null)
    {
        var items = new BandElementView[band.Elements.Count];
        for (var i = 0; i < band.Elements.Count; i++)
        {
            var el = band.Elements[i];
            var label = !string.IsNullOrWhiteSpace(el.Expression)
                ? $"{el.Kind}: {el.Expression}"
                : $"{el.Kind}: {el.Text ?? el.Name}";
            items[i] = new BandElementView(el.Id, label, el.Id == _selectedElementId);
        }

        var title = string.Create(
            CultureInfo.InvariantCulture,
            $"{customTitle ?? band.Kind.ToString()} ({band.HeightMm:0.#}mm)");
        return new BandSectionView(key, band.Kind, title, string.Equals(key, _selectedBandKey, StringComparison.Ordinal), items);
    }

    private static ReportDefinition CreateStarterDefinition()
    {
        var def = new ReportDefinition
        {
            Name = "PurchaseOrderReport",
            Title = "Purchase Order Summary"
        };
        def.GetOrCreateBand(ReportBandKind.PageHeader, 10f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Text,
            XMm = 0f,
            YMm = 1f,
            WidthMm = 120f,
            HeightMm = 6f,
            Text = "Purchase Order Summary",
            Style = new ReportElementStyle { FontSizePt = 12f, Bold = true }
        });
        def.GetOrCreateBand(ReportBandKind.Detail, 7f);
        def.GetOrCreateBand(ReportBandKind.PageFooter, 8f).Elements.Add(new ReportElementDefinition
        {
            Kind = ReportElementKind.Field,
            XMm = 120f,
            YMm = 1f,
            WidthMm = 66f,
            HeightMm = 5f,
            Expression = "'Page ' + [PageNumber] + ' / ' + [TotalPages]",
            Style = new ReportElementStyle { FontSizePt = 8.5f, Align = WowUI.Platform.Abstractions.PrintableTextAlign.Right }
        });
        return def;
    }

    private void HandleElementChipClick(RoutedEvent evt, string elementId)
    {
        evt.StopPropagation();
        _ = SelectElement(elementId);
    }

    private void HandleSwitchDesignClick(RoutedEvent evt) { _ = evt; IsPreviewMode = false; }
    private void HandleSwitchPreviewClick(RoutedEvent evt) { _ = evt; IsPreviewMode = true; }
    private void HandleUndoClick(RoutedEvent evt) { _ = evt; _ = Undo(); }
    private void HandleRedoClick(RoutedEvent evt) { _ = evt; _ = Redo(); }
    private void HandleAlignLeftClick(RoutedEvent evt) { _ = evt; _ = AlignSelectedBandElementsLeft(); }
    private void HandleDeleteSelectedClick(RoutedEvent evt) { _ = evt; if (_selectedElementId is { } id) _ = DeleteElement(id); }

    private void HandleToolboxAdd(ReportElementKind kind)
    {
        var band = ResolveActiveTargetBand();
        var nextX = band.Elements.Count * 36f;
        var defaultH = kind == ReportElementKind.Line ? 0.4f : 6f;
        _ = AddElementToBandCore(_selectedBandKey, _selectedBandKind, kind, xMm: nextX, yMm: 1f, widthMm: 40f, heightMm: defaultH, text: null, expression: null);
    }

    private void HandleNudgeRightClick(RoutedEvent evt)
    {
        _ = evt;
        var step = float.IsFinite(GridSizeMm) && GridSizeMm > 0.1f ? MathF.Max(1f, GridSizeMm) : 2f;
        if (SelectedElement is { } el) _ = MoveElement(el.Id, el.XMm + step, el.YMm);
    }

    private void HandleNudgeDownClick(RoutedEvent evt)
    {
        _ = evt;
        var step = float.IsFinite(GridSizeMm) && GridSizeMm > 0.1f ? MathF.Max(1f, GridSizeMm) : 2f;
        if (SelectedElement is { } el) _ = MoveElement(el.Id, el.XMm, el.YMm + step);
    }

    private void HandleGrowWidthClick(RoutedEvent evt)
    {
        _ = evt;
        if (SelectedElement is { } el) _ = ResizeElement(el.Id, el.WidthMm + 5f, el.HeightMm);
    }

    private void HandleToggleBoldClick(RoutedEvent evt)
    {
        _ = evt;
        if (SelectedElement is { } el) _ = UpdateElement(el.Id, target => target.Style.Bold = !target.Style.Bold);
    }
}
