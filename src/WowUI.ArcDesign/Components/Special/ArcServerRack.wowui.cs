using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Data-center server blade status rack monitor (<c>ArcServerRack.wowui</c> + <c>ArcServerRack.wowui.cs</c>)
/// displaying live operational LEDs, CPU/Memory utilization bars, online/alert counts, and unit selection.
/// </summary>
public partial class ArcServerRack
{
    internal readonly record struct ServerUnitView(
        ArcServerUnit Unit,
        bool Selected,
        string MetaText,
        string CpuText,
        string MemText,
        CssLength CpuWidth,
        CssLength MemWidth,
        ColorRgba CpuColor,
        ColorRgba MemColor);

    private readonly ArcScopedState<string?> _selectedUnitId = new(null);
    private readonly ArcScopedState<int> _themeRev = new(0);

    /// <summary>Currently selected blade unit ID, or <see langword="null"/> if none selected.</summary>
    public string? SelectedUnitId => _selectedUnitId.Value;

    /// <summary>Count of rack units currently in <see cref="ArcServerUnitStatus.Online"/> state.</summary>
    public int OnlineCount
    {
        get
        {
            var units = Units;
            if (units is null) return 0;
            var n = 0;
            for (var i = 0; i < units.Count; i++)
            {
                if (units[i].Status == ArcServerUnitStatus.Online) n++;
            }
            return n;
        }
    }

    /// <summary>Count of rack units in degraded or offline states.</summary>
    public int AlertCount
    {
        get
        {
            var units = Units;
            if (units is null) return 0;
            var n = 0;
            for (var i = 0; i < units.Count; i++)
            {
                if (units[i].Status is ArcServerUnitStatus.Degraded or ArcServerUnitStatus.Offline) n++;
            }
            return n;
        }
    }

    private string OnlineSummary
    {
        get
        {
            var total = Units?.Count ?? 0;
            return string.Create(CultureInfo.InvariantCulture, $"{OnlineCount}/{total} Online");
        }
    }

    private string AlertSummary => string.Create(CultureInfo.InvariantCulture, $"{AlertCount} Alert");

    internal ServerUnitView[] UnitViews
    {
        get
        {
            _ = _themeRev.Value;
            var units = Units;
            if (units is null || units.Count == 0) return Array.Empty<ServerUnitView>();

            var sel = _selectedUnitId.Value;
            var g = CurrentArcToken;
            var arr = new ServerUnitView[units.Count];
            for (var i = 0; i < units.Count; i++)
            {
                var u = units[i];
                var cpu = ArcSpecialVectorHelper.Clamp01(u.CpuLoad);
                var mem = ArcSpecialVectorHelper.Clamp01(u.MemoryLoad);
                var meta = !string.IsNullOrEmpty(u.Role) && !string.IsNullOrEmpty(u.Region)
                    ? string.Concat(u.Role, " · ", u.Region)
                    : (u.Role ?? u.Region ?? string.Empty);

                arr[i] = new ServerUnitView(
                    u,
                    string.Equals(u.Id, sel, StringComparison.Ordinal),
                    meta,
                    string.Create(CultureInfo.InvariantCulture, $"CPU {cpu * 100.0:0}%"),
                    string.Create(CultureInfo.InvariantCulture, $"MEM {mem * 100.0:0}%"),
                    CssLength.Percent((float)(cpu * 100.0)),
                    CssLength.Percent((float)(mem * 100.0)),
                    ResolveLoadColor(cpu, in g),
                    ResolveLoadColor(mem, in g));
            }
            return arr;
        }
    }

    /// <summary>Selects the blade unit matching <paramref name="unitId"/> and invokes <see cref="OnSelectUnit"/>.</summary>
    public bool SelectUnit(string unitId)
    {
        var units = Units;
        if (units is null || string.IsNullOrEmpty(unitId)) return false;

        for (var i = 0; i < units.Count; i++)
        {
            if (string.Equals(units[i].Id, unitId, StringComparison.Ordinal))
            {
                _selectedUnitId.Value = unitId;
                OnSelectUnit?.Invoke(unitId);
                return true;
            }
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedUnitId.Attach(ref disposables);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Units;
            _ = Title;
            _ = _selectedUnitId.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: string.IsNullOrEmpty(Title) ? "Server Rack" : Title,
            value: OnlineSummary,
            isEnabled: true);
    }

    private static ColorRgba ResolveLoadColor(double ratio, in ArcGlobalToken g)
    {
        if (ratio >= 0.85) return g.Danger;
        if (ratio >= 0.65) return g.Warning;
        return g.Accent;
    }
}
