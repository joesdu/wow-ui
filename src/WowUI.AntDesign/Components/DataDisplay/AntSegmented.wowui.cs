using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Option entry inside <see cref="AntSegmented"/>.</summary>
public sealed record AntSegmentedOption(
    string Value,
    string Label = "",
    AntIconName Icon = AntIconName.None,
    bool Disabled = false);

/// <summary>Ant Design v5 Segmented (<c>AntSegmented.wowui</c> + <c>AntSegmented.wowui.cs</c>).</summary>
public partial class AntSegmented
{
    private readonly ScopedState<IReadOnlyList<AntSegmentedOption>> _options = new(Array.Empty<AntSegmentedOption>());
    private readonly ScopedState<string> _uncontrolledValue = new(string.Empty);

    /// <summary>Available segmented options.</summary>
    public IReadOnlyList<AntSegmentedOption> Options
    {
        get => _options.Value;
        set => _options.Value = value ?? Array.Empty<AntSegmentedOption>();
    }

    /// <summary>Effective selected option value.</summary>
    public string SelectedValue => Value ?? _uncontrolledValue.Value;

    /// <summary>Selects <paramref name="optionValue"/> if enabled and raises <see cref="OnChange"/>.</summary>
    public void Select(string optionValue)
    {
        if (Disabled) return;
        var opts = _options.Peek();
        for (var i = 0; i < opts.Count; i++)
        {
            if (string.Equals(opts[i].Value, optionValue, StringComparison.Ordinal))
            {
                if (opts[i].Disabled) return;
                if (string.Equals(SelectedValue, optionValue, StringComparison.Ordinal)) return;
                if (Value is null) _uncontrolledValue.Value = optionValue;
                OnChange?.Invoke(optionValue);
                return;
            }
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = DefaultValue;
        if (initial is null && _options.Peek().Count > 0)
        {
            initial = _options.Peek()[0].Value;
        }
        _uncontrolledValue.Value = initial ?? string.Empty;
        _options.Attach(ref disposables);
        _uncontrolledValue.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Segmented", value: SelectedValue, isEnabled: !Disabled);
        }, scheduler));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = SegmentedToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        var step = key switch
        {
            VirtualKey.Right or VirtualKey.Down => 1,
            VirtualKey.Left or VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var opts = _options.Peek();
        if (opts.Count == 0) return;
        var curIdx = -1;
        var cur = SelectedValue;
        for (var i = 0; i < opts.Count; i++)
        {
            if (string.Equals(opts[i].Value, cur, StringComparison.Ordinal)) { curIdx = i; break; }
        }

        for (var attempt = 1; attempt <= opts.Count; attempt++)
        {
            var idx = (curIdx + step * attempt + opts.Count * 2) % opts.Count;
            if (!opts[idx].Disabled)
            {
                Select(opts[idx].Value);
                evt.PreventDefault();
                return;
            }
        }
    }
}
