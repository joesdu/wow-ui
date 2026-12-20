using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive star/icon rating control (<c>ArcRating.wowui</c> + <c>ArcRating.wowui.cs</c>)
/// supporting full &amp; half-step ratings (<see cref="AllowHalf"/>), click-to-clear (<see cref="AllowClear"/>),
/// hover preview, <see cref="ReadOnly"/>, <see cref="Disabled"/>, custom Lucide <see cref="Icon"/>,
/// pointer hit detection, and full keyboard navigation.
/// </summary>
public partial class ArcRating
{
    internal readonly record struct RatingStarView(int Index, bool IsFull, bool IsHalf, ColorRgba Color);

    private readonly ArcScopedState<float?> _hoverValue = new(null);
    private readonly ArcScopedState<int> _themeVersion = new(0);

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>True when user pointer/keyboard input can mutate <see cref="Value"/>.</summary>
    public bool IsInteractive => !EffectiveDisabled && !ReadOnly;

    /// <summary>Clamped committed rating value in <c>[0, Max]</c>.</summary>
    public float EffectiveValue => Math.Clamp(Value, 0f, Math.Max(1, Max));

    /// <summary>Displayed value including transient hover preview.</summary>
    public float DisplayValue => _hoverValue.Value ?? EffectiveValue;

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 15f,
        ArcControlSize.Large => 24f,
        _ => 19f
    };

    internal IReadOnlyList<RatingStarView> StarViews
    {
        get
        {
            _ = _themeVersion.Value;
            var count = Math.Max(1, Max);
            var shown = DisplayValue;
            var token = ArcToggleToken.FromAlias(CurrentTheme.Alias);
            var activeColor = token.RatingActive;
            var inactiveColor = token.RatingInactive;
            var halfColor = ArcOklch.MixOklab(inactiveColor, activeColor, 0.58);

            var views = new RatingStarView[count];
            for (var i = 0; i < count; i++)
            {
                var full = shown >= i + 1f;
                var half = !full && AllowHalf && shown >= i + 0.5f;
                var color = full ? activeColor : (half ? halfColor : inactiveColor);
                views[i] = new RatingStarView(i, full, half, color);
            }
            return views;
        }
    }

    /// <summary>Sets the rating value (snapping to 0.5 or 1.0 steps and honoring <see cref="AllowClear"/>).</summary>
    public bool SetValue(float nextValue, bool allowClearToggle = true)
    {
        if (!IsInteractive) return false;

        var step = AllowHalf ? 0.5f : 1f;
        var max = Math.Max(1, Max);
        var snapped = MathF.Round(Math.Clamp(nextValue, 0f, max) / step) * step;
        if (allowClearToggle && AllowClear && MathF.Abs(snapped - EffectiveValue) < 0.001f)
        {
            snapped = 0f;
        }
        if (MathF.Abs(snapped - EffectiveValue) < 0.001f) return false;

        Value = snapped;
        OnChange?.Invoke(snapped);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hoverValue.Attach(ref disposables);
        _themeVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var valText = string.Format(CultureInfo.InvariantCulture, "{0:0.#}/{1}", EffectiveValue, Math.Max(1, Max));
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Rating",
                value: valText,
                isEnabled: !EffectiveDisabled,
                isFocusable: IsInteractive);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcToggleToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
        if (IsMountedAlive)
        {
            _themeVersion.Value = _themeVersion.Peek() + 1;
        }
    }

    private float ResolveStarValueFromPointer(int starIndex, RoutedEvent evt)
    {
        if (!AllowHalf) return starIndex + 1f;
        if (MountedArena is { } arena && !evt.CurrentTarget.IsNone && arena.IsAlive(evt.CurrentTarget))
        {
            var vp = OverlayPositioner.ComputeNodeViewportRect(arena, evt.CurrentTarget);
            if (vp.Width > 1f && evt.PointerX >= vp.X && evt.PointerX < vp.X + vp.Width * 0.5f)
            {
                return starIndex + 0.5f;
            }
        }
        return starIndex + 1f;
    }

    private void HandleStarPointerClick(int starIndex, RoutedEvent evt)
    {
        if (!IsInteractive) return;
        _ = SetValue(ResolveStarValueFromPointer(starIndex, evt), allowClearToggle: true);
    }

    private void HandleStarPointerMove(int starIndex, RoutedEvent evt)
    {
        if (!IsInteractive) return;
        var hover = ResolveStarValueFromPointer(starIndex, evt);
        if (_hoverValue.Peek() != hover)
        {
            _hoverValue.Value = hover;
            OnHoverChange?.Invoke(hover);
        }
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
        if (!IsInteractive) return;
        var step = AllowHalf ? 0.5f : 1f;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Right or VirtualKey.Up)
        {
            _ = SetValue(EffectiveValue + step, allowClearToggle: false);
            evt.PreventDefault();
        }
        else if (key is VirtualKey.Left or VirtualKey.Down)
        {
            _ = SetValue(EffectiveValue - step, allowClearToggle: false);
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Home)
        {
            _ = SetValue(AllowClear ? 0f : step, allowClearToggle: false);
            evt.PreventDefault();
        }
        else if (key == VirtualKey.End)
        {
            _ = SetValue(Math.Max(1, Max), allowClearToggle: false);
            evt.PreventDefault();
        }
        else if ((key is VirtualKey.Backspace or VirtualKey.Delete) && AllowClear)
        {
            _ = SetValue(0f, allowClearToggle: false);
            evt.PreventDefault();
        }
    }
}
