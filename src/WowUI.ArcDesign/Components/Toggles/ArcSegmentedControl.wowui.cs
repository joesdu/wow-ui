using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Option descriptor for <see cref="ArcSegmentedControl"/>.</summary>
public sealed record ArcSegmentedOption(
    string Value,
    string Label = "",
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Crisp segmented option bar (<c>ArcSegmentedControl.wowui</c> + <c>ArcSegmentedControl.wowui.cs</c>)
/// synchronizing <see cref="SelectedIndex"/> and <see cref="SelectedValue"/> with AntD-calibrated
/// <c>RadiusControl</c> track &amp; active thumb (optional <see cref="Pill"/> mode), block layout, and keyboard navigation.
/// </summary>
public partial class ArcSegmentedControl
{
    internal readonly record struct SegmentedOptionView(
        int Index,
        string Value,
        string Label,
        ArcIconName Icon,
        bool Selected,
        bool Disabled);

    private int _lastObservedIndex;
    private string? _lastObservedValue;
    private bool _trackingInitialized;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Effective selected option index resolved from <see cref="SelectedValue"/> or <see cref="SelectedIndex"/>.</summary>
    public int EffectiveSelectedIndex
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return -1;

            var curIdx = SelectedIndex;
            var curVal = SelectedValue;
            if (!_trackingInitialized)
            {
                _lastObservedIndex = curIdx;
                _lastObservedValue = curVal;
                _trackingInitialized = true;
            }
            else if (!string.Equals(curVal, _lastObservedValue, StringComparison.Ordinal))
            {
                _lastObservedValue = curVal;
                _lastObservedIndex = curIdx;
            }
            else if (curIdx != _lastObservedIndex)
            {
                _lastObservedIndex = curIdx;
                if ((uint)curIdx < (uint)opts.Count)
                {
                    _lastObservedValue = opts[curIdx].Value;
                    SelectedValue = _lastObservedValue;
                }
                return (uint)curIdx < (uint)opts.Count ? curIdx : 0;
            }

            if (curVal is not null)
            {
                for (var i = 0; i < opts.Count; i++)
                {
                    if (string.Equals(opts[i].Value, curVal, StringComparison.Ordinal))
                    {
                        return i;
                    }
                }
            }

            return (uint)curIdx < (uint)opts.Count ? curIdx : 0;
        }
    }

    /// <summary>Effective selected option value, or empty string when <see cref="Options"/> is empty.</summary>
    public string EffectiveSelectedValue
    {
        get
        {
            var opts = Options;
            var idx = EffectiveSelectedIndex;
            return opts is not null && (uint)idx < (uint)opts.Count ? opts[idx].Value : string.Empty;
        }
    }

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 12f,
        ArcControlSize.Large => 16f,
        _ => 14f
    };

    internal IReadOnlyList<SegmentedOptionView> OptionViews
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return [];

            var activeIdx = EffectiveSelectedIndex;
            var groupDisabled = EffectiveDisabled;
            var views = new SegmentedOptionView[opts.Count];
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                var label = string.IsNullOrEmpty(opt.Label) ? opt.Value : opt.Label;
                views[i] = new SegmentedOptionView(
                    i,
                    opt.Value,
                    label,
                    opt.Icon,
                    i == activeIdx,
                    groupDisabled || opt.Disabled);
            }
            return views;
        }
    }

    /// <summary>Selects the option at <paramref name="index"/> if enabled and notifies callbacks.</summary>
    public bool SelectIndex(int index)
    {
        if (EffectiveDisabled) return false;
        var opts = Options;
        if (opts is null || (uint)index >= (uint)opts.Count) return false;

        var opt = opts[index];
        if (opt.Disabled) return false;
        if (EffectiveSelectedIndex == index) return false;

        SelectedIndex = index;
        SelectedValue = opt.Value;
        _lastObservedIndex = index;
        _lastObservedValue = opt.Value;
        _trackingInitialized = true;
        OnIndexChange?.Invoke(index);
        OnChange?.Invoke(opt.Value);
        return true;
    }

    /// <summary>Selects the first option matching <paramref name="value"/> if enabled.</summary>
    public bool SelectValue(string value)
    {
        var opts = Options;
        if (opts is null) return false;
        for (var i = 0; i < opts.Count; i++)
        {
            if (string.Equals(opts[i].Value, value, StringComparison.Ordinal))
            {
                return SelectIndex(i);
            }
        }
        return false;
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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Segmented Control",
                value: EffectiveSelectedValue,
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

        var curIdx = EffectiveSelectedIndex;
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
}
