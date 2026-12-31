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
    private ReportBandKind _selectedBandKind = ReportBandKind.Detail;
    private string? _selectedElementId;
    private bool _isPreviewMode;

    /// <summary>Active mutable <see cref="ReportDefinition"/> edited by the designer.</summary>
    public ReportDefinition ActiveDefinition
    {
        get
        {
            _ = ObserveRevision();
            if (_workingDefinition is null)
            {
                _workingDefinition = InitialDefinition?.DeepClone() ?? CreateStarterDefinition();
            }
            return _workingDefinition;
        }
    }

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

    /// <summary>Currently selected <see cref="ReportElementDefinition"/> on the canvas, or <see langword="null"/>.</summary>
    public ReportElementDefinition? SelectedElement
    {
        get
        {
            _ = ObserveRevision();
            return FindElementById(_selectedElementId, out _);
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
            return DataSource?.SchemaFields ?? ["Code", "Name", "Qty", "Amount"];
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
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{def.Bands.Count} bands · {totalEls} elements · Grid {(SnapToGrid ? $"{GridSizeMm:0.#}mm" : "Off")} · {CanvasZoomPercent}%");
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
                views.Add(BuildBandView($"b-{i}-{b.Kind}", b));
            }
            for (var g = 0; g < def.Groups.Count; g++)
            {
                if (def.Groups[g].HeaderBand is { } gh) views.Add(BuildBandView($"gh-{g}", gh, $"GroupHeader ({def.Groups[g].GroupField})"));
                if (def.Groups[g].FooterBand is { } gf) views.Add(BuildBandView($"gf-{g}", gf, $"GroupFooter ({def.Groups[g].GroupField})"));
            }
            return views;
        }
    }

    /// <summary>Selects <paramref name="bandKind"/> as the active target band.</summary>
    public void SelectBand(ReportBandKind bandKind)
    {
        _selectedBandKind = bandKind;
        BumpRevision();
    }

    /// <summary>Selects an element by <paramref name="elementId"/> across all bands.</summary>
    public bool SelectElement(string? elementId)
    {
        if (string.IsNullOrWhiteSpace(elementId))
        {
            _selectedElementId = null;
            BumpRevision();
            return false;
        }

        var found = FindElementById(elementId, out var ownerBand);
        if (found is null) return false;
        _selectedElementId = found.Id;
        if (ownerBand is not null) _selectedBandKind = ownerBand.Kind;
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
        RecordUndoSnapshot();
        var band = ActiveDefinition.GetOrCreateBand(bandKind);
        var el = new ReportElementDefinition
        {
            Kind = kind,
            Name = $"{kind}_{band.Elements.Count + 1}",
            XMm = SnapCoordinate(xMm),
            YMm = SnapCoordinate(yMm),
            WidthMm = MathF.Max(2f, SnapCoordinate(widthMm)),
            HeightMm = MathF.Max(1f, SnapCoordinate(heightMm)),
            Text = text ?? (kind == ReportElementKind.Text ? "Label" : null),
            Expression = expression ?? (kind == ReportElementKind.Field ? $"[{AvailableFieldNames[0]}]" : null)
        };
        band.Elements.Add(el);
        _selectedBandKind = bandKind;
        _selectedElementId = el.Id;
        NotifyDefinitionMutated();
        return el;
    }

    /// <summary>Inserts a bound <c>[fieldName]</c> element into the currently selected band.</summary>
    public ReportElementDefinition AddBoundFieldElement(string fieldName)
    {
        var band = ActiveDefinition.GetOrCreateBand(_selectedBandKind);
        var nextX = band.Elements.Count * 42f;
        return AddElement(_selectedBandKind, ReportElementKind.Field, xMm: nextX, yMm: 1f, widthMm: 40f, heightMm: 6f, text: fieldName, expression: $"[{fieldName}]");
    }

    /// <summary>Drags / moves <paramref name="elementId"/> to <c>(xMm, yMm)</c>, applying grid snapping when <see cref="SnapToGrid"/> is enabled.</summary>
    public bool MoveElement(string elementId, float xMm, float yMm)
    {
        var el = FindElementById(elementId, out _);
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
        var el = FindElementById(elementId, out _);
        if (el is null) return false;
        RecordUndoSnapshot();
        el.WidthMm = MathF.Max(2f, SnapCoordinate(widthMm));
        el.HeightMm = MathF.Max(1f, SnapCoordinate(heightMm));
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Applies an atomic property edit to <paramref name="elementId"/> with full Undo/Redo support.</summary>
    public bool UpdateElement(string elementId, Action<ReportElementDefinition> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        var el = FindElementById(elementId, out _);
        if (el is null) return false;
        RecordUndoSnapshot();
        mutator(el);
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Deletes <paramref name="elementId"/> from its containing band.</summary>
    public bool DeleteElement(string elementId)
    {
        var el = FindElementById(elementId, out var band);
        if (el is null || band is null) return false;
        RecordUndoSnapshot();
        band.Elements.Remove(el);
        if (_selectedElementId == elementId) _selectedElementId = null;
        NotifyDefinitionMutated();
        return true;
    }

    /// <summary>Aligns all elements in the currently selected band to the leftmost element's X coordinate.</summary>
    public bool AlignSelectedBandElementsLeft()
    {
        var band = ActiveDefinition.FindBand(_selectedBandKind);
        if (band is null || band.Elements.Count <= 1) return false;
        var minX = band.Elements[0].XMm;
        for (var i = 1; i < band.Elements.Count; i++) minX = MathF.Min(minX, band.Elements[i].XMm);

        RecordUndoSnapshot();
        for (var i = 0; i < band.Elements.Count; i++) band.Elements[i].XMm = minX;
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
        _selectedElementId = null;
        NotifyDefinitionMutated();
    }

    protected override void OnUnmounting()
    {
        _revisionSignal = null;
        base.OnUnmounting();
    }

    private float SnapCoordinate(float valueMm)
    {
        if (!float.IsFinite(valueMm)) return 0f;
        if (!SnapToGrid || GridSizeMm <= 0.1f) return MathF.Round(valueMm, 2);
        return MathF.Round(valueMm / GridSizeMm) * GridSizeMm;
    }

    private void RecordUndoSnapshot()
    {
        var json = ActiveDefinition.ToJson();
        if (_undoStack.Count >= MaxUndoDepth) _undoStack.RemoveAt(0);
        _undoStack.Add(json);
        _redoStack.Clear();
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

    private ReportElementDefinition? FindElementById(string? id, out ReportBandDefinition? ownerBand)
    {
        ownerBand = null;
        if (string.IsNullOrWhiteSpace(id)) return null;
        var def = _workingDefinition ?? InitialDefinition;
        if (def is null) return null;

        for (var i = 0; i < def.Bands.Count; i++)
        {
            var b = def.Bands[i];
            for (var e = 0; e < b.Elements.Count; e++)
            {
                if (b.Elements[e].Id == id) { ownerBand = b; return b.Elements[e]; }
            }
        }

        for (var g = 0; g < def.Groups.Count; g++)
        {
            if (def.Groups[g].HeaderBand is { } gh)
            {
                for (var e = 0; e < gh.Elements.Count; e++)
                {
                    if (gh.Elements[e].Id == id) { ownerBand = gh; return gh.Elements[e]; }
                }
            }
            if (def.Groups[g].FooterBand is { } gf)
            {
                for (var e = 0; e < gf.Elements.Count; e++)
                {
                    if (gf.Elements[e].Id == id) { ownerBand = gf; return gf.Elements[e]; }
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
        return new BandSectionView(key, band.Kind, title, band.Kind == _selectedBandKind && customTitle is null, items);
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

    private void HandleSwitchDesignClick(RoutedEvent evt) { _ = evt; IsPreviewMode = false; }
    private void HandleSwitchPreviewClick(RoutedEvent evt) { _ = evt; IsPreviewMode = true; }
    private void HandleUndoClick(RoutedEvent evt) { _ = evt; _ = Undo(); }
    private void HandleRedoClick(RoutedEvent evt) { _ = evt; _ = Redo(); }
    private void HandleAlignLeftClick(RoutedEvent evt) { _ = evt; _ = AlignSelectedBandElementsLeft(); }
    private void HandleDeleteSelectedClick(RoutedEvent evt) { _ = evt; if (_selectedElementId is { } id) _ = DeleteElement(id); }

    private void HandleToolboxAdd(ReportElementKind kind)
    {
        var band = ActiveDefinition.GetOrCreateBand(_selectedBandKind);
        var nextX = band.Elements.Count * 36f;
        _ = AddElement(_selectedBandKind, kind, xMm: nextX, yMm: 1f);
    }

    private void HandleNudgeRightClick(RoutedEvent evt)
    {
        _ = evt;
        if (SelectedElement is { } el) _ = MoveElement(el.Id, el.XMm + MathF.Max(1f, GridSizeMm), el.YMm);
    }

    private void HandleNudgeDownClick(RoutedEvent evt)
    {
        _ = evt;
        if (SelectedElement is { } el) _ = MoveElement(el.Id, el.XMm, el.YMm + MathF.Max(1f, GridSizeMm));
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
