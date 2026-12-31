using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Option item descriptor for <see cref="ArcMorphSelect"/>.</summary>
public readonly record struct ArcMorphSelectOption(
    string Value,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Inline morphing selector (<c>ArcMorphSelect.wowui</c> + <c>ArcMorphSelect.wowui.cs</c>)
/// transitioning cleanly between a compact pill badge trigger and an expanded inline option surface.
/// </summary>
public partial class ArcMorphSelect
{
    internal readonly record struct MorphOptionRow(ArcMorphSelectOption Option, bool IsSelected);

    private readonly ArcPopupPortalHost _popupHost = new("ArcMorphSelectPopup")
    {
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        AlignToAnchorOrigin = true,
        EstimatedWidth = 204f,
        EstimatedHeight = 164f
    };
    private NodeId _popupNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Trigger pill badge node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Active portal overlay entry while expanded, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Fallback label when no option matches <see cref="SelectedValue"/>.</summary>
    public string Placeholder { get; set; } = "Choose...";

    /// <summary>Callback invoked when <see cref="Expanded"/> toggles.</summary>
    public Action<bool>? OnExpandedChange { get; set; }

    private string SelectedLabel
    {
        get
        {
            var opts = Options;
            var current = SelectedValue;
            if (opts is not null && !string.IsNullOrEmpty(current))
            {
                for (var i = 0; i < opts.Count; i++)
                {
                    if (string.Equals(opts[i].Value, current, StringComparison.Ordinal))
                    {
                        return opts[i].Label;
                    }
                }
            }
            return !string.IsNullOrEmpty(current) ? current : Placeholder;
        }
    }

    private ArcIconName SelectedIcon
    {
        get
        {
            var opts = Options;
            var current = SelectedValue;
            if (opts is not null && !string.IsNullOrEmpty(current))
            {
                for (var i = 0; i < opts.Count; i++)
                {
                    if (string.Equals(opts[i].Value, current, StringComparison.Ordinal))
                    {
                        return opts[i].Icon;
                    }
                }
            }
            return ArcIconName.None;
        }
    }

    internal IReadOnlyList<MorphOptionRow> OptionRows
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return [];
            var current = SelectedValue;
            var rows = new MorphOptionRow[opts.Count];
            for (var i = 0; i < opts.Count; i++)
            {
                var opt = opts[i];
                var selected = !string.IsNullOrEmpty(current) && string.Equals(opt.Value, current, StringComparison.Ordinal);
                rows[i] = new MorphOptionRow(opt, selected);
            }
            return rows;
        }
    }

    /// <summary>Expands the compact badge into the full option list.</summary>
    public void Expand()
    {
        if (Disabled || Expanded) return;
        Expanded = true;
        OnExpandedChange?.Invoke(true);
    }

    /// <summary>Collapses the option list back to the compact badge.</summary>
    public void Collapse()
    {
        if (!Expanded) return;
        Expanded = false;
        OnExpandedChange?.Invoke(false);
    }

    /// <summary>Selects <paramref name="option"/>, collapses the panel, and notifies <see cref="OnChange"/>.</summary>
    public void SelectOption(ArcMorphSelectOption option)
    {
        if (Disabled || option.Disabled) return;
        SelectedValue = option.Value;
        Expanded = false;
        OnExpandedChange?.Invoke(false);
        OnChange?.Invoke(option.Value);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && Expanded)
        {
            Collapse();
            evt.PreventDefault();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => Expanded,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => TriggerNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: (a, popup) =>
            {
                var theme = CurrentTheme;
                var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
                var token = ArcSelectToken.FromGlobal(in globalToken);
                ApplyExtendedLayoutTree(a, popup, in token);
                StyleResolver.ResolveTree(a, popup);
            },
            onDismissed: () =>
            {
                if (Expanded)
                {
                    Expanded = false;
                    OnExpandedChange?.Invoke(false);
                }
            },
            isBlocked: () => Disabled || AmbientDisabled);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "MorphSelect",
                value: SelectedLabel,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }
}
