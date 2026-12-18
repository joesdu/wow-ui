using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-blob OKLCH GPU vector gradient mesh surface (<c>ArcGradientMesh.wowui</c> + <c>ArcGradientMesh.wowui.cs</c>)
/// rendering deterministic seeded organic Bezier blobs, layered translucent radial halos, and sweeping mesh ribbons
/// via <see cref="VectorPathTable"/> beneath slotted foreground content.
/// </summary>
public partial class ArcGradientMesh
{
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node holding the gradient mesh layers.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Number of vector mesh layers emitted in the latest render pass.</summary>
    public int LayerCount { get; private set; }

    internal float ResolvedWidth => ArcEditorsProShared.SanitizeDimension(WidthPx, 360f, 32f);
    internal float ResolvedHeight => ArcEditorsProShared.SanitizeDimension(HeightPx, 220f, 32f);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = WidthPx;
            _ = HeightPx;
            _ = Color1;
            _ = Color2;
            _ = Color3;
            _ = Color4;
            _ = Seed;
            _ = Opacity;
            SyncMeshVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncMeshVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncMeshVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Gradient Mesh Surface",
            value: string.Create(CultureInfo.InvariantCulture, $"Seed {Seed}"));
    }

    private void SyncMeshVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode))
        {
            return;
        }

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ResolveArcToken(in theme, cfg, out _);
        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var masterOpacity = float.IsFinite(Opacity) ? Math.Clamp(Opacity, 0f, 1f) : 0.85f;

        var c1 = Color1 ?? token.Series1;
        var c2 = Color2 ?? token.Series2;
        var c3 = Color3 ?? token.Series3;
        var c4 = Color4 ?? token.Series4;

        var blend12 = ArcOklch.MixOklab(c1, c2, 0.5);
        var blend34 = ArcOklch.MixOklab(c3, c4, 0.5);
        var baseWash = ArcOklch.MixOklab(token.Surface, blend12, token.IsDark ? 0.24 : 0.14);

        var rng = (uint)(Seed == 0 ? 0x9E3779B9u : (uint)Seed ^ 0xA5A5A5A5u);
        var layers = new List<VectorPathLayer>(16);

        // 1. Base atmospheric wash
        var washBuilder = new VectorPathBuilder(6);
        ArcEditorsProShared.AppendRoundedRect(washBuilder, 0f, 0f, w, h, 0f);
        layers.Add(ArcEditorsProShared.CreateFillLayer(washBuilder.Build(), w, h, baseWash, opacity: masterOpacity));

        // 2. Four seeded OKLCH multi-halo organic blobs
        Span<ColorRgba> stops = stackalloc ColorRgba[4];
        stops[0] = c1;
        stops[1] = c2;
        stops[2] = c3;
        stops[3] = c4;

        Span<float> anchorX = stackalloc float[4];
        Span<float> anchorY = stackalloc float[4];
        anchorX[0] = 0.20f; anchorY[0] = 0.24f;
        anchorX[1] = 0.78f; anchorY[1] = 0.28f;
        anchorX[2] = 0.28f; anchorY[2] = 0.78f;
        anchorX[3] = 0.76f; anchorY[3] = 0.74f;

        for (var b = 0; b < 4; b++)
        {
            var jitterX = (NextUnit(ref rng) - 0.5f) * 0.26f;
            var jitterY = (NextUnit(ref rng) - 0.5f) * 0.26f;
            var cx = Math.Clamp(anchorX[b] + jitterX, 0.08f, 0.92f) * w;
            var cy = Math.Clamp(anchorY[b] + jitterY, 0.08f, 0.92f) * h;
            var baseRx = (0.30f + NextUnit(ref rng) * 0.18f) * w;
            var baseRy = (0.32f + NextUnit(ref rng) * 0.20f) * h;
            var phase = NextUnit(ref rng) * MathF.Tau;
            var blobColor = stops[b];

            // Outer soft halo
            var outerBuilder = new VectorPathBuilder(18);
            AppendOrganicBlob(outerBuilder, cx, cy, baseRx * 1.25f, baseRy * 1.25f, phase, 0.14f);
            layers.Add(ArcEditorsProShared.CreateFillLayer(
                outerBuilder.Build(),
                w,
                h,
                blobColor,
                opacity: masterOpacity * 0.20f));

            // Mid body
            var midBuilder = new VectorPathBuilder(18);
            AppendOrganicBlob(midBuilder, cx, cy, baseRx * 0.86f, baseRy * 0.86f, phase + 0.5f, 0.12f);
            layers.Add(ArcEditorsProShared.CreateFillLayer(
                midBuilder.Build(),
                w,
                h,
                ArcOklch.MixOklab(blobColor, stops[(b + 1) & 3], 0.25),
                opacity: masterOpacity * 0.28f));

            // Luminous inner core
            var coreBuilder = new VectorPathBuilder(14);
            ArcEditorsProShared.AppendEllipse(coreBuilder, cx, cy, baseRx * 0.48f, baseRy * 0.48f);
            layers.Add(ArcEditorsProShared.CreateFillLayer(
                coreBuilder.Build(),
                w,
                h,
                blobColor,
                opacity: masterOpacity * 0.34f));
        }

        // 3. Sweeping OKLCH silk mesh wave ribbons
        var wave1Y = (0.35f + NextUnit(ref rng) * 0.22f) * h;
        var wave1 = new VectorPathBuilder(10);
        wave1.MoveTo(-w * 0.08f, wave1Y)
            .CubicTo(w * 0.28f, wave1Y - h * 0.30f, w * 0.68f, wave1Y + h * 0.32f, w * 1.08f, wave1Y - h * 0.08f)
            .LineTo(w * 1.08f, h * 1.08f)
            .LineTo(-w * 0.08f, h * 1.08f)
            .Close();
        layers.Add(ArcEditorsProShared.CreateFillLayer(wave1.Build(), w, h, blend12, opacity: masterOpacity * 0.18f));

        var wave2Y = (0.52f + NextUnit(ref rng) * 0.20f) * h;
        var wave2 = new VectorPathBuilder(10);
        wave2.MoveTo(-w * 0.08f, wave2Y + h * 0.10f)
            .CubicTo(w * 0.34f, wave2Y + h * 0.28f, w * 0.66f, wave2Y - h * 0.28f, w * 1.08f, wave2Y + h * 0.04f)
            .LineTo(w * 1.08f, h * 1.08f)
            .LineTo(-w * 0.08f, h * 1.08f)
            .Close();
        layers.Add(ArcEditorsProShared.CreateFillLayer(wave2.Build(), w, h, blend34, opacity: masterOpacity * 0.16f));

        LayerCount = layers.Count;
        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static float NextUnit(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FFFFFFu) / 16777216f;
    }

    private static void AppendOrganicBlob(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float rx,
        float ry,
        float phase,
        float wobble)
    {
        const int segments = 6;
        Span<(float X, float Y)> pts = stackalloc (float, float)[segments];
        for (var i = 0; i < segments; i++)
        {
            var angle = phase + (i / (float)segments) * MathF.Tau;
            var mod = 1f + MathF.Sin(angle * 2f + phase) * wobble;
            pts[i] = (cx + MathF.Cos(angle) * rx * mod, cy + MathF.Sin(angle) * ry * mod);
        }

        const float tension = 0.28f;
        builder.MoveTo(pts[0].X, pts[0].Y);
        for (var i = 0; i < segments; i++)
        {
            var p0 = pts[(i + segments - 1) % segments];
            var p1 = pts[i];
            var p2 = pts[(i + 1) % segments];
            var p3 = pts[(i + 2) % segments];

            var c1x = p1.X + (p2.X - p0.X) * tension;
            var c1y = p1.Y + (p2.Y - p0.Y) * tension;
            var c2x = p2.X - (p3.X - p1.X) * tension;
            var c2y = p2.Y - (p3.Y - p1.Y) * tension;
            builder.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
        }
        builder.Close();
    }
}
