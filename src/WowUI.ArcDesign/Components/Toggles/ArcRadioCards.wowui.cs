using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Card-style selectable radio option for <see cref="ArcRadioCards{TValue}"/>.</summary>
public sealed record ArcRadioCardOption<TValue>(
    TValue Value,
    string Title,
    string Description = "",
    ArcIconName Icon = ArcIconName.None,
    string Badge = "",
    bool Disabled = false);

/// <summary>
/// Generic card-style selectable radio group (<c>ArcRadioCards.wowui</c> + <c>ArcRadioCards.wowui.cs</c>)
/// arranged in a configurable CSS Grid (<see cref="Columns"/>) with AntD-calibrated <c>RadiusPanel</c> crisp borders,
/// optional icon, badge, description, and keyboard arrow navigation.
/// </summary>
public partial class ArcRadioCards<TValue>
{
    internal readonly record struct RadioCardView(
        int Index,
        TValue Value,
        string Title,
        string Description,
        ArcIconName Icon,
        string Badge,
        bool Selected,
        bool Disabled);

    private readonly ArcScopedState<TValue?> _value = new(default);
    private readonly ArcScopedState<bool> _hasValueAssigned = new(false);

    /// <summary>Currently selected card value (supports non-nullable value types without pre-selecting <c>default</c>).</summary>
    public TValue? Value
    {
        get => _value.Value;
        set
        {
            _value.Value = value;
            _hasValueAssigned.Value = default(TValue) is not null || value is not null;
        }
    }

    /// <summary>True when a card value has been explicitly assigned or selected.</summary>
    public bool HasValue => _hasValueAssigned.Value && (default(TValue) is not null || _value.Value is not null);

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    internal IReadOnlyList<RadioCardView> CardViews
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return [];

            var hasVal = HasValue;
            var current = Value;
            var groupDisabled = EffectiveDisabled;
            var comparer = EqualityComparer<TValue>.Default;
            var views = new RadioCardView[opts.Count];
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                views[i] = new RadioCardView(
                    i,
                    opt.Value,
                    opt.Title,
                    opt.Description,
                    opt.Icon,
                    opt.Badge,
                    hasVal && comparer.Equals(opt.Value, current),
                    groupDisabled || opt.Disabled);
            }
            return views;
        }
    }

    /// <summary>Selects the radio card at <paramref name="index"/> if enabled and invokes <see cref="OnChange"/>.</summary>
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
            SyncCustomGridColumns(arena, rootNode);
            var valText = HasValue && Value is not null ? Value.ToString() : string.Empty;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Radio Cards",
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
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncCustomGridColumns(arena, RootNode);
        }
    }

    private void SyncCustomGridColumns(NodeArena arena, NodeId rootNode)
    {
        var cols = Columns;
        if (cols > 4)
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, rootNode);
            ext.Display = LayoutDisplayMode.Grid;
            ext.GridTemplateColumns = GridTemplateTracks.Repeat(Math.Clamp(cols, 1, 12), GridTrackSize.Fr(1f));
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var opts = Options;
        if (opts is null || opts.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var step = key switch
        {
            VirtualKey.Right or VirtualKey.Down => 1,
            VirtualKey.Left or VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var curIdx = -1;
        if (HasValue)
        {
            var comparer = EqualityComparer<TValue>.Default;
            var cur = Value;
            for (var i = 0; i < opts.Count; i++)
            {
                if (comparer.Equals(opts[i].Value, cur)) { curIdx = i; break; }
            }
        }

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
