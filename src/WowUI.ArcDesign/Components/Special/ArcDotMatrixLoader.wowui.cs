using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Crisp pulsing dot-matrix loader (<c>ArcDotMatrixLoader.wowui</c> + <c>ArcDotMatrixLoader.wowui.cs</c>)
/// driving a diagonal opacity &amp; scale wave across a configurable <see cref="Rows"/> x <see cref="Columns"/> grid.
/// </summary>
public partial class ArcDotMatrixLoader
{
    internal readonly record struct MatrixDotCell(int Key, float Opacity, float Scale);
    internal sealed record MatrixDotRow(int RowIndex, MatrixDotCell[] Cells);

    /// <summary>Clamped row count (<c>1..8</c>).</summary>
    public int EffectiveRows => Math.Clamp(Rows, 1, 8);

    /// <summary>Clamped column count (<c>1..12</c>).</summary>
    public int EffectiveColumns => Math.Clamp(Columns, 1, 12);

    internal MatrixDotRow[] MatrixRows
    {
        get
        {
            var rCount = EffectiveRows;
            var cCount = EffectiveColumns;
            var active = Active;
            var phase = Phase;
            var span = Math.Max(2, rCount + cCount);
            var rows = new MatrixDotRow[rCount];

            for (var r = 0; r < rCount; r++)
            {
                var cells = new MatrixDotCell[cCount];
                for (var c = 0; c < cCount; c++)
                {
                    float opacity;
                    float scale;
                    if (!active)
                    {
                        opacity = 0.28f;
                        scale = 0.85f;
                    }
                    else
                    {
                        var wavePos = (((r + c - phase) % span) + span) % span;
                        var norm = 1f - (float)wavePos / span;
                        var pulse = MathF.Pow(norm, 1.8f);
                        opacity = 0.22f + 0.78f * pulse;
                        scale = 0.78f + 0.34f * pulse;
                    }
                    cells[c] = new MatrixDotCell(r * 16 + c, opacity, scale);
                }
                rows[r] = new MatrixDotRow(r, cells);
            }
            return rows;
        }
    }

    /// <summary>Advances the dot-matrix wave <see cref="Phase"/> by one step.</summary>
    public void AdvancePhase()
    {
        var period = Math.Max(2, EffectiveRows + EffectiveColumns);
        Phase = (Phase + 1) % period;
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
            _ = Label;
            _ = Rows;
            _ = Columns;
            _ = Active;
            _ = Phase;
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
        var state = Active
            ? string.Create(CultureInfo.InvariantCulture, $"Active (phase {Phase})")
            : "Idle";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrEmpty(Label) ? "Dot Matrix Loader" : Label,
            value: state,
            isEnabled: true);
    }
}
