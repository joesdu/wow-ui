using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Translucent frosted segmented control (<c>ArcGlassSegmented.wowui</c> + <c>ArcGlassSegmented.wowui.cs</c>)
/// with crisp AntD-calibrated corners, frosted active capsule, and Left/Right/Home/End keyboard selection.
/// </summary>
public partial class ArcGlassSegmented
{
    internal readonly record struct GlassSegmentView(int Index, string Label, bool Selected);

    /// <summary>Normalized selected index within <see cref="Options"/>, or <c>-1</c> when empty.</summary>
    public int EffectiveSelectedIndex
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return -1;
            return Math.Clamp(SelectedIndex, 0, opts.Count - 1);
        }
    }

    /// <summary>Currently selected option text, or empty string when <see cref="Options"/> is empty.</summary>
    public string SelectedOption
    {
        get
        {
            var opts = Options;
            var idx = EffectiveSelectedIndex;
            return opts is not null && (uint)idx < (uint)opts.Count ? opts[idx] : string.Empty;
        }
    }

    internal GlassSegmentView[] OptionViews
    {
        get
        {
            var opts = Options;
            if (opts is null || opts.Count == 0) return Array.Empty<GlassSegmentView>();

            var active = EffectiveSelectedIndex;
            var views = new GlassSegmentView[opts.Count];
            for (var i = 0; i < opts.Count; i++)
            {
                views[i] = new GlassSegmentView(i, opts[i] ?? string.Empty, i == active);
            }
            return views;
        }
    }

    /// <summary>Selects the option at <paramref name="index"/> and invokes <see cref="OnChange"/>.</summary>
    public bool SelectIndex(int index)
    {
        var opts = Options;
        if (opts is null || (uint)index >= (uint)opts.Count) return false;
        if (EffectiveSelectedIndex == index) return false;

        SelectedIndex = index;
        OnChange?.Invoke(index);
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
            _ = Options;
            _ = SelectedIndex;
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
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Glass Segmented",
            value: SelectedOption,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var opts = Options;
        if (opts is null || opts.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var cur = EffectiveSelectedIndex;
        switch (key)
        {
            case VirtualKey.Left:
            case VirtualKey.Up:
                _ = SelectIndex((cur - 1 + opts.Count) % opts.Count);
                evt.PreventDefault();
                break;
            case VirtualKey.Right:
            case VirtualKey.Down:
                _ = SelectIndex((cur + 1) % opts.Count);
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                _ = SelectIndex(0);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                _ = SelectIndex(opts.Count - 1);
                evt.PreventDefault();
                break;
        }
    }
}
