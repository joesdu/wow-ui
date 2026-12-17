using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Statistic.Countdown (<c>AntStatisticCountdown.wowui</c> + <c>AntStatisticCountdown.wowui.cs</c>)
/// powered by a controllable <see cref="TimeProvider"/> with zero real-time test waits.
/// </summary>
public partial class AntStatisticCountdown
{
    private readonly ScopedState<TimeSpan> _remaining = new(TimeSpan.Zero);
    private long _startTimestamp;
    private bool _finished;

    /// <summary>Controllable clock used to compute elapsed countdown duration.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Current remaining time.</summary>
    public TimeSpan Remaining => _remaining.Value;

    /// <summary>Formatted remaining time matching <see cref="Format"/> (supports <c>DD</c>, <c>HH</c>, <c>mm</c>, <c>ss</c>).</summary>
    public string FormattedRemaining
    {
        get
        {
            var r = _remaining.Value;
            if (r < TimeSpan.Zero) r = TimeSpan.Zero;
            var fmt = string.IsNullOrEmpty(Format) ? "HH:mm:ss" : Format;
            var totalHours = fmt.Contains("DD", StringComparison.Ordinal) ? r.Hours : (int)r.TotalHours;
            return fmt
                .Replace("DD", r.Days.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("HH", totalHours.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("mm", r.Minutes.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("ss", r.Seconds.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
    }

    /// <summary>Advances the countdown against <see cref="TimeProvider"/> and fires <see cref="OnChange"/> / <see cref="OnFinish"/>.</summary>
    public TimeSpan Refresh()
    {
        var elapsed = TimeProvider.GetElapsedTime(_startTimestamp);
        var next = Duration - elapsed;
        if (next <= TimeSpan.Zero)
        {
            next = TimeSpan.Zero;
            _remaining.Value = next;
            OnChange?.Invoke(next);
            if (!_finished)
            {
                _finished = true;
                OnFinish?.Invoke();
            }
            return next;
        }

        _remaining.Value = next;
        OnChange?.Invoke(next);
        return next;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _startTimestamp = TimeProvider.GetTimestamp();
        _finished = Duration <= TimeSpan.Zero;
        _remaining.Value = Duration > TimeSpan.Zero ? Duration : TimeSpan.Zero;
        _remaining.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = StatisticToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
