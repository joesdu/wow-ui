using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Rate (<c>AntRate.wowui</c> + <c>AntRate.wowui.cs</c>)
/// supporting full &amp; half-star ratings, allow-clear toggle, tooltips, hover preview, and keyboard Left/Right adjustment.
/// </summary>
public partial class AntRate
{
    internal readonly record struct RateStarView(int Index, bool IsFull, bool IsHalf, ColorRgba FillColor);

    private readonly ScopedState<float> _uncontrolledValue = new(0f);
    private readonly ScopedState<float?> _hoverValue = new(null);

    /// <summary>Optional per-star tooltip labels.</summary>
    public IReadOnlyList<string>? Tooltips { get; set; }

    /// <summary>Current committed rating value.</summary>
    public float CurrentValue => Math.Clamp(Value ?? _uncontrolledValue.Value, 0f, Math.Max(1, Count));

    /// <summary>Displayed value including transient hover preview.</summary>
    public float DisplayValue => _hoverValue.Value ?? CurrentValue;

    /// <summary>Tooltip text matching the active star, if configured.</summary>
    public string? ActiveTooltip
    {
        get
        {
            if (Tooltips is null || Tooltips.Count == 0) return null;
            var idx = (int)MathF.Ceiling(DisplayValue) - 1;
            return idx >= 0 && idx < Tooltips.Count ? Tooltips[idx] : null;
        }
    }

    internal IReadOnlyList<RateStarView> Stars
    {
        get
        {
            _ = ThemeRevision;
            var n = Math.Max(1, Count);
            var shown = DisplayValue;
            var rateToken = RateToken.FromAlias(CurrentTheme.Alias);
            var activeColor = rateToken.StarColor;
            var halfColor = activeColor.WithAlpha(0.55f);
            var bgColor = rateToken.StarBg;

            var res = new RateStarView[n];
            for (var i = 0; i < n; i++)
            {
                var full = shown >= i + 1f;
                var half = !full && AllowHalf && shown >= i + 0.5f;
                var color = full ? activeColor : (half ? halfColor : bgColor);
                res[i] = new RateStarView(i, full, half, color);
            }
            return res;
        }
    }

    /// <summary>Sets the rating value (honoring <see cref="AllowHalf"/> and <see cref="AllowClear"/>).</summary>
    public void SetValue(float nextValue, bool allowClearToggle = true)
    {
        if (Disabled) return;
        var step = AllowHalf ? 0.5f : 1f;
        var snapped = MathF.Round(Math.Clamp(nextValue, 0f, Math.Max(1, Count)) / step) * step;
        if (allowClearToggle && AllowClear && MathF.Abs(snapped - CurrentValue) < 0.001f)
        {
            snapped = 0f;
        }
        if (!Value.HasValue) _uncontrolledValue.Value = snapped;
        OnChange?.Invoke(snapped);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledValue.Value = Math.Clamp(DefaultValue, 0f, Math.Max(1, Count));
        _uncontrolledValue.Attach(ref disposables);
        _hoverValue.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var valText = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#}/{1}", CurrentValue, Math.Max(1, Count));
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Rating",
                value: valText,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = RateToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private float ResolveStarValueFromPointer(int starIndex, RoutedEvent evt)
    {
        if (!AllowHalf) return starIndex + 1f;
        if (MountedArena is { } arena && !evt.CurrentTarget.IsNone && arena.IsAlive(evt.CurrentTarget))
        {
            var vp = WowUI.Controls.OverlayPositioner.ComputeNodeViewportRect(arena, evt.CurrentTarget);
            if (vp.Width > 1f && evt.PointerX >= vp.X && evt.PointerX < vp.X + (vp.Width * 0.5f))
            {
                return starIndex + 0.5f;
            }
        }
        return starIndex + 1f;
    }

    private void HandleStarPointerClick(int starIndex, RoutedEvent evt)
        => HandleStarClick(ResolveStarValueFromPointer(starIndex, evt));

    private void HandleStarPointerMove(int starIndex, RoutedEvent evt)
        => HandleStarHover(ResolveStarValueFromPointer(starIndex, evt));

    private void HandleStarClick(float starVal) => SetValue(starVal, allowClearToggle: true);

    private void HandleStarHover(float starVal)
    {
        if (Disabled) return;
        _hoverValue.Value = starVal;
        OnHoverChange?.Invoke(starVal);
    }

    private void HandlePointerLeave()
    {
        if (_hoverValue.Peek().HasValue)
        {
            _hoverValue.Value = null;
            OnHoverChange?.Invoke(0f);
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var step = AllowHalf ? 0.5f : 1f;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Right or VirtualKey.Up)
        {
            SetValue(CurrentValue + step, allowClearToggle: false);
            evt.PreventDefault();
        }
        else if (key is VirtualKey.Left or VirtualKey.Down)
        {
            SetValue(CurrentValue - step, allowClearToggle: false);
            evt.PreventDefault();
        }
    }
}
