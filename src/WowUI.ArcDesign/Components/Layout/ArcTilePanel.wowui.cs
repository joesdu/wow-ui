using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Uniform CSS Grid tile container (<c>ArcTilePanel.wowui</c> + <c>ArcTilePanel.wowui.cs</c>)
/// arranging slotted and declarative <see cref="Children"/> into equal-width responsive columns
/// with configurable <see cref="Columns"/>, <see cref="GapPx"/>, and <see cref="MinTileWidthPx"/>.
/// </summary>
public partial class ArcTilePanel
{
    private NodeId _gridNode = NodeId.None;

    /// <summary>Optional declarative child components mounted directly into the tile grid.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Underlying grid container <see cref="NodeId"/>.</summary>
    public NodeId GridNode => _gridNode;

    /// <summary>Effective non-negative grid gap in logical pixels.</summary>
    public float EffectiveGapPx => float.IsFinite(GapPx) && GapPx >= 0f ? GapPx : 0f;

    /// <summary>
    /// Computed effective column count. When <see cref="MinTileWidthPx"/> &gt; 0 and a definite container width
    /// is available (<see cref="ViewportWidthPx"/> or layout box width), automatically fits as many columns as
    /// fit without violating <see cref="MinTileWidthPx"/>; otherwise uses <see cref="Columns"/>.
    /// </summary>
    public int EffectiveColumns
    {
        get
        {
            var requested = Math.Max(1, Columns);
            var minTile = float.IsFinite(MinTileWidthPx) ? MinTileWidthPx : 0f;
            if (minTile <= 0f)
            {
                return requested;
            }

            var available = ResolveAvailableWidth();
            if (available <= 0f)
            {
                return requested;
            }

            var gap = EffectiveGapPx;
            var autoCols = Math.Max(1, (int)MathF.Floor((available + gap) / (minTile + gap)));
            return Columns > 0 ? Math.Min(requested, autoCols) : autoCols;
        }
    }

    private float ResolveAvailableWidth()
    {
        if (float.IsFinite(ViewportWidthPx) && ViewportWidthPx > 0f)
        {
            return ViewportWidthPx;
        }
        if (MountedArena is { } arena && !_gridNode.IsNone && arena.IsAlive(_gridNode))
        {
            var boxWidth = arena.GetBoxModel(_gridNode).BorderBox.Width;
            if (float.IsFinite(boxWidth) && boxWidth > 0f)
            {
                return boxWidth;
            }
        }
        return 0f;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        var target = !_gridNode.IsNone && arena.IsAlive(_gridNode) ? _gridNode : rootNode;
        MountDeclarativeChildren(Children, ref ctx, target, ref disposables);

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Columns;
            _ = GapPx;
            _ = MinTileWidthPx;
            _ = ViewportWidthPx;
            SyncGridLayout(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void SyncGridLayout(NodeArena arena)
    {
        if (_gridNode.IsNone || !arena.IsAlive(_gridNode)) return;

        var cols = EffectiveColumns;
        var gap = EffectiveGapPx;
        var minTile = float.IsFinite(MinTileWidthPx) && MinTileWidthPx > 0f ? MinTileWidthPx : 0f;

        var track = minTile > 0f
            ? GridTrackSize.MinMax(GridTrackBreadth.Px(minTile), GridTrackBreadth.Fr(1f))
            : GridTrackSize.Fr(1f);

        ref var ext = ref LayoutStyleTable.For(arena).GetMut(arena, _gridNode);
        ext.Display = LayoutDisplayMode.Grid;
        ext.GridAutoFlow = GridAutoFlow.Row;
        ext.GridTemplateColumns = GridTemplateTracks.Repeat(cols, track);
        ext.SetGap(gap);
        arena.MarkDirty(_gridNode, DirtyFlags.Layout);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcLayoutToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
        SyncGridLayout(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Tile Panel",
            value: string.Create(CultureInfo.InvariantCulture, $"{EffectiveColumns} columns"));
    }
}
