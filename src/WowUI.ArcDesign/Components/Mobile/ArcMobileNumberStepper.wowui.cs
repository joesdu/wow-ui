using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Touch-sized <c>- / value / +</c> mobile quantity stepper (<c>ArcMobileNumberStepper.wowui</c> +
/// <c>ArcMobileNumberStepper.wowui.cs</c>) with 44px/36px targets, range clamping, floating-point drift
/// normalization, keyboard arrows, and programmatic <see cref="Increment"/> / <see cref="Decrement"/> methods.
/// </summary>
public partial class ArcMobileNumberStepper : IArcFormDisabledTarget
{
    private const double Epsilon = 1e-9;

    private NodeId _decButtonNode = NodeId.None;
    private NodeId _incButtonNode = NodeId.None;

    private double EffectiveMin => Math.Min(Min, Max);
    private double EffectiveMax => Math.Max(Min, Max);
    private double EffectiveStep => double.IsFinite(Step) && Step > 0.0 ? Step : 1.0;

    /// <summary>True when incrementing is currently permitted.</summary>
    public bool CanIncrement => !Disabled && Value + Epsilon < EffectiveMax;

    /// <summary>True when decrementing is currently permitted.</summary>
    public bool CanDecrement => !Disabled && Value - Epsilon > EffectiveMin;

    /// <summary>Culture-invariant formatted display text for <see cref="Value"/>.</summary>
    public string FormattedValue => Normalize(Value).ToString("G12", CultureInfo.InvariantCulture);

    /// <summary>Increments <see cref="Value"/> by <see cref="Step"/> clamped to <see cref="Max"/> and raises <see cref="OnChange"/>.</summary>
    public void Increment()
    {
        if (!CanIncrement) return;
        SetValue(Value + EffectiveStep);
    }

    /// <summary>Decrements <see cref="Value"/> by <see cref="Step"/> clamped to <see cref="Min"/> and raises <see cref="OnChange"/>.</summary>
    public void Decrement()
    {
        if (!CanDecrement) return;
        SetValue(Value - EffectiveStep);
    }

    /// <summary>Clamps <paramref name="next"/> to <c>[Min, Max]</c>, assigns <see cref="Value"/>, and invokes <see cref="OnChange"/> when changed.</summary>
    public void SetValue(double next)
    {
        if (Disabled || !double.IsFinite(next)) return;
        var clamped = Normalize(Math.Clamp(next, EffectiveMin, EffectiveMax));
        if (Math.Abs(clamped - Value) <= Epsilon) return;
        Value = clamped;
        OnChange?.Invoke(clamped);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Value;
            _ = Min;
            _ = Max;
            _ = Disabled;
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Number stepper",
            value: FormattedValue,
            isEnabled: !Disabled,
            isFocusable: !Disabled);

        if (!_decButtonNode.IsNone && arena.IsAlive(_decButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _decButtonNode,
                role: SemanticsRole.Button,
                name: "Decrease",
                isEnabled: CanDecrement,
                isFocusable: CanDecrement);
        }

        if (!_incButtonNode.IsNone && arena.IsAlive(_incButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _incButtonNode,
                role: SemanticsRole.Button,
                name: "Increase",
                isEnabled: CanIncrement,
                isFocusable: CanIncrement);
        }
    }

    private void HandleDecrementClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Decrement();
    }

    private void HandleIncrementClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Increment();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;

        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                evt.PreventDefault();
                Increment();
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                evt.PreventDefault();
                Decrement();
                break;
            case VirtualKey.Home:
                evt.PreventDefault();
                SetValue(EffectiveMin);
                break;
            case VirtualKey.End:
                evt.PreventDefault();
                SetValue(EffectiveMax);
                break;
        }
    }

    private static double Normalize(double value)
    {
        if (!double.IsFinite(value)) return 0.0;
        var rounded = Math.Round(value, 10, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0 : rounded;
    }
}
