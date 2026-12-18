using System.Text;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Generic zero-reflection, Native AOT-safe enum selector (<c>ArcEnumSelector.wowui</c> + <c>ArcEnumSelector.wowui.cs</c>)
/// backed by <see cref="Enum.GetValues{TEnum}"/>, rendering crisp selectable enum segments with custom
/// <see cref="LabelFormatter"/> support and keyboard arrow navigation.
/// </summary>
public partial class ArcEnumSelector<TEnum>
    where TEnum : struct, Enum
{
    private static readonly TEnum[] CachedValues = Enum.GetValues<TEnum>();

    internal readonly record struct EnumOptionView(int Index, TEnum Value, string Label, bool Selected);

    /// <summary>All declared values of <typeparamref name="TEnum"/> (cached once per closed generic type, zero reflection).</summary>
    public IReadOnlyList<TEnum> EnumValues => CachedValues;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    internal IReadOnlyList<EnumOptionView> OptionViews
    {
        get
        {
            if (CachedValues.Length == 0) return Array.Empty<EnumOptionView>();
            var current = Value;
            var formatter = LabelFormatter;
            var comparer = EqualityComparer<TEnum>.Default;
            var views = new EnumOptionView[CachedValues.Length];
            for (var i = 0; i < CachedValues.Length; i++)
            {
                var v = CachedValues[i];
                var label = formatter is not null ? (formatter(v) ?? string.Empty) : FormatDefaultLabel(v);
                views[i] = new EnumOptionView(i, v, label, comparer.Equals(v, current));
            }
            return views;
        }
    }

    /// <summary>Selects <paramref name="nextValue"/> when enabled and raises <see cref="OnChange"/> if changed.</summary>
    public bool Select(TEnum nextValue)
    {
        if (EffectiveDisabled) return false;
        if (EqualityComparer<TEnum>.Default.Equals(Value, nextValue)) return false;

        Value = nextValue;
        OnChange?.Invoke(nextValue);
        return true;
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
            if (!arena.IsAlive(rootNode)) return;
            var currentLabel = LabelFormatter is not null
                ? (LabelFormatter(Value) ?? Value.ToString())
                : FormatDefaultLabel(Value);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Enum Selector",
                value: currentLabel,
                isEnabled: !EffectiveDisabled);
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
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled || CachedValues.Length == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Home)
        {
            _ = Select(CachedValues[0]);
            evt.PreventDefault();
            return;
        }
        if (key == VirtualKey.End)
        {
            _ = Select(CachedValues[^1]);
            evt.PreventDefault();
            return;
        }

        var step = key switch
        {
            VirtualKey.Right or VirtualKey.Down => 1,
            VirtualKey.Left or VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var comparer = EqualityComparer<TEnum>.Default;
        var cur = Value;
        var curIdx = -1;
        for (var i = 0; i < CachedValues.Length; i++)
        {
            if (comparer.Equals(CachedValues[i], cur)) { curIdx = i; break; }
        }

        var nextIdx = (curIdx + step + CachedValues.Length * 2) % CachedValues.Length;
        _ = Select(CachedValues[nextIdx]);
        evt.PreventDefault();
    }

    private static string FormatDefaultLabel(TEnum value)
    {
        var raw = value.ToString();
        if (raw.Length <= 1) return raw;

        var sb = new StringBuilder(raw.Length + 4);
        sb.Append(raw[0]);
        for (var i = 1; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (char.IsUpper(ch) && !char.IsUpper(raw[i - 1]) && raw[i - 1] != ' ')
            {
                sb.Append(' ');
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
