using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 TimePicker.RangePicker (<c>AntTimeRangePicker.wowui</c> + <c>AntTimeRangePicker.wowui.cs</c>).</summary>
public partial class AntTimeRangePicker
{
    private AntTimePicker? _startPicker;
    private AntTimePicker? _endPicker;
    private TimeOnly? _start;
    private TimeOnly? _end;

    public PortalOverlayManager? OverlayManager { get; set; }
    public (TimeOnly? Start, TimeOnly? End) CurrentRange => (_start, _end);

    public void SetRange(TimeOnly? start, TimeOnly? end)
    {
        if (start.HasValue && end.HasValue && end.Value < start.Value)
        {
            (start, end) = (end, start);
        }
        _start = start;
        _end = end;
        if (_startPicker is not null) _startPicker.SelectTime(start);
        if (_endPicker is not null) _endPicker.SelectTime(end);
        OnChange?.Invoke((_start, _end));
    }

    private void HandleStartChange(TimeOnly? val, string _)
    {
        _start = val;
        if (_start.HasValue && _end.HasValue && _end.Value < _start.Value) (_start, _end) = (_end, _start);
        OnChange?.Invoke((_start, _end));
    }

    private void HandleEndChange(TimeOnly? val, string _)
    {
        _end = val;
        if (_start.HasValue && _end.HasValue && _end.Value < _start.Value) (_start, _end) = (_end, _start);
        OnChange?.Invoke((_start, _end));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (_startPicker is not null) _startPicker.OverlayManager = OverlayManager;
        if (_endPicker is not null) _endPicker.OverlayManager = OverlayManager;
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DatePickerToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
