using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 TimePicker.RangePicker (<c>AntTimeRangePicker.wowui</c> + <c>AntTimeRangePicker.wowui.cs</c>).</summary>
public partial class AntTimeRangePicker : IAntFormStatusTarget
{
    private AntTimePicker? _startPicker;
    private AntTimePicker? _endPicker;
    private TimeOnly? _start;
    private TimeOnly? _end;
    private bool _syncingSwap;

    public PortalOverlayManager? OverlayManager
    {
        get;
        set
        {
            field = value;
            if (_startPicker is not null) _startPicker.OverlayManager = value;
            if (_endPicker is not null) _endPicker.OverlayManager = value;
        }
    }

    /// <summary>Validation status highlight forwarded to start and end pickers.</summary>
    public AntFormStatus Status
    {
        get;
        set
        {
            field = value;
            if (_startPicker is not null) _startPicker.Status = value;
            if (_endPicker is not null) _endPicker.Status = value;
        }
    } = AntFormStatus.Default;

    /// <summary>Optional viewport rectangle forwarded to the start and end <see cref="AntTimePicker"/> popups.</summary>
    public LayoutRect ViewportRect
    {
        get;
        set
        {
            field = value;
            if (_startPicker is not null) _startPicker.ViewportRect = value;
            if (_endPicker is not null) _endPicker.ViewportRect = value;
        }
    }

    public (TimeOnly? Start, TimeOnly? End) CurrentRange => (_start, _end);

    public void SetRange(TimeOnly? start, TimeOnly? end)
    {
        if (Disabled) return;
        if (start.HasValue && end.HasValue && end.Value < start.Value)
        {
            (start, end) = (end, start);
        }
        _start = start;
        _end = end;
        _syncingSwap = true;
        try
        {
            if (_startPicker is not null) _startPicker.SelectTime(start);
            if (_endPicker is not null) _endPicker.SelectTime(end);
        }
        finally
        {
            _syncingSwap = false;
        }
        OnChange?.Invoke((_start, _end));
    }

    private void HandleStartChange(TimeOnly? val, string _)
    {
        if (_syncingSwap) return;
        _start = val;
        if (_start.HasValue && _end.HasValue && _end.Value < _start.Value)
        {
            (_start, _end) = (_end, _start);
            SyncChildPickers();
        }
        OnChange?.Invoke((_start, _end));
    }

    private void HandleEndChange(TimeOnly? val, string _)
    {
        if (_syncingSwap) return;
        _end = val;
        if (_start.HasValue && _end.HasValue && _end.Value < _start.Value)
        {
            (_start, _end) = (_end, _start);
            SyncChildPickers();
        }
        OnChange?.Invoke((_start, _end));
    }

    private void SyncChildPickers()
    {
        _syncingSwap = true;
        try
        {
            if (_startPicker is not null) _startPicker.SelectTime(_start);
            if (_endPicker is not null) _endPicker.SelectTime(_end);
        }
        finally
        {
            _syncingSwap = false;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (_startPicker is not null)
        {
            if (OverlayManager is not null) _startPicker.OverlayManager = OverlayManager;
            _startPicker.ViewportRect = ViewportRect;
            _startPicker.Status = Status;
        }
        if (_endPicker is not null)
        {
            if (OverlayManager is not null) _endPicker.OverlayManager = OverlayManager;
            _endPicker.ViewportRect = ViewportRect;
            _endPicker.Status = Status;
        }
        if (_start.HasValue || _end.HasValue)
        {
            SyncChildPickers();
        }
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DatePickerToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
