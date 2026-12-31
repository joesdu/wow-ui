using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Selectable option entry for <see cref="ArcRadioGroup{TValue}"/>.</summary>
public sealed record ArcRadioOption<TValue>(
    TValue Value,
    string Label,
    string Description = "",
    bool Disabled = false);

/// <summary>
/// Generic zero-reflection radio group (<c>ArcRadioGroup.wowui</c> + <c>ArcRadioGroup.wowui.cs</c>)
/// supporting typed <typeparamref name="TValue"/> options, vertical/horizontal flow, keyboard arrow/Home/End
/// navigation, and <see cref="SemanticsRole.Group"/> accessibility.
/// </summary>
public partial class ArcRadioGroup<TValue>
{
    internal readonly record struct RadioOptionView(
        int Index,
        TValue Value,
        string Label,
        string Description,
        bool Selected,
        bool Disabled);

    private readonly ArcScopedState<TValue?> _value = new(default);
    private readonly ArcScopedState<bool> _hasValueAssigned = new(false);

    /// <summary>Currently selected option value (supports non-nullable value types without pre-selecting <c>default</c>).</summary>
    public TValue? Value
    {
        get => _value.Value;
        set
        {
            _value.Value = value;
            _hasValueAssigned.Value = default(TValue) is not null || value is not null;
        }
    }

    /// <summary>True when an option value has been explicitly assigned or selected.</summary>
    public bool HasValue => _hasValueAssigned.Value && (default(TValue) is not null || _value.Value is not null);

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    internal IReadOnlyList<RadioOptionView> OptionViews
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return [];

            var hasVal = HasValue;
            var current = Value;
            var groupDisabled = EffectiveDisabled;
            var comparer = EqualityComparer<TValue>.Default;
            var views = new RadioOptionView[opts.Count];
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                views[i] = new RadioOptionView(
                    i,
                    opt.Value,
                    opt.Label,
                    opt.Description,
                    hasVal && comparer.Equals(opt.Value, current),
                    groupDisabled || opt.Disabled);
            }
            return views;
        }
    }

    /// <summary>Selects the option at <paramref name="index"/> if enabled and invokes <see cref="OnChange"/>.</summary>
    public bool SelectIndex(int index)
    {
        if (EffectiveDisabled) return false;
        var opts = Options;
        if (opts is null || (uint)index >= (uint)opts.Count) return false;

        var target = opts[index];
        if (target.Disabled) return false;
        if (HasValue && EqualityComparer<TValue>.Default.Equals(Value, target.Value)) return false;

        Value = target.Value;
        OnChange?.Invoke(target.Value);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _value.Attach(ref disposables);
        _hasValueAssigned.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var valText = HasValue && Value is not null ? Value.ToString() : string.Empty;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Radio Group",
                value: valText,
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
        if (EffectiveDisabled) return;
        var opts = Options;
        if (opts is null || opts.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Home)
        {
            for (var i = 0; i < opts.Count; i++)
            {
                if (!opts[i].Disabled)
                {
                    _ = SelectIndex(i);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }
        if (key == VirtualKey.End)
        {
            for (var i = opts.Count - 1; i >= 0; i--)
            {
                if (!opts[i].Disabled)
                {
                    _ = SelectIndex(i);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }

        var step = key switch
        {
            VirtualKey.Right or VirtualKey.Down => 1,
            VirtualKey.Left or VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var curIdx = FindSelectedIndex(opts);
        for (var attempt = 1; attempt <= opts.Count; attempt++)
        {
            var nextIdx = (curIdx + (step * attempt) + (opts.Count * 2)) % opts.Count;
            if (!opts[nextIdx].Disabled)
            {
                _ = SelectIndex(nextIdx);
                evt.PreventDefault();
                return;
            }
        }
    }

    private int FindSelectedIndex(IReadOnlyList<ArcRadioOption<TValue>> opts)
    {
        if (!HasValue) return -1;
        var comparer = EqualityComparer<TValue>.Default;
        var current = Value;
        for (var i = 0; i < opts.Count; i++)
        {
            if (comparer.Equals(opts[i].Value, current)) return i;
        }
        return -1;
    }
}
