using System.Numerics;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression suite verifying that <see cref="ArcDonutChart"/>, <see cref="ArcSunburst"/>, and <see cref="ArcChordDiagram"/>
/// render closed filled annular sectors with constant-pixel parallel radial joints and tangent-continuous rounded corners,
/// eliminating thick butt-stroke chord-normal tilt notches and background gray track bleed.
/// </summary>
public sealed class ArcDonutChartJointsTests
{
    [Fact]
    public void ArcDonutChart_JointsAreParallelConstantWidthFilledAnnularSectors_WithZeroTrackBleed()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);

        var donut = new ArcDonutChart
        {
            Title = "Revenue Mix",
            Slices =
            [
                new("Enterprise", 54),
                new("Team", 31),
                new("Starter", 15)
            ],
            SizePx = 176f,
            InnerRatio = 0.62f,
            CenterLabel = "Share",
            Config = config
        };

        donut.Mount(arena, root);
        donut.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(VectorPathTable.For(arena).TryGet(arena, donut.CanvasNode, out var spec));
        // Exactly 3 filled slice layers (zero background gray track layer bleeding through gaps).
        Assert.Equal(3, spec!.Layers.Length);

        var startWalls = new (Vector2 InPt, Vector2 OutPt)[3];
        var endWalls = new (Vector2 OutPt, Vector2 InPt)[3];

        for (var i = 0; i < 3; i++)
        {
            var layer = spec.Layers[i];
            Assert.NotEqual(0u, layer.FillRgba);
            Assert.Equal(0f, layer.StrokeWidth);

            var verbs = layer.Path.Verbs;
            var pts = layer.Path.Points;
            Assert.True(verbs.Length >= 6);
            Assert.Equal(VectorPathVerb.MoveTo, verbs[0]);
            Assert.Equal(VectorPathVerb.LineTo, verbs[1]);
            Assert.Equal(VectorPathVerb.Close, verbs[^1]);

            // Start straight wall is always MoveTo(w0In) -> LineTo(w0Out) at points[0..3].
            startWalls[i] = (new Vector2(pts[0], pts[1]), new Vector2(pts[2], pts[3]));

            // Find the second LineTo verb (end straight wall w1Out -> w1In).
            var pi = 0;
            var foundEndWall = false;
            var prevPt = Vector2.Zero;
            for (var vIdx = 0; vIdx < verbs.Length; vIdx++)
            {
                var verb = verbs[vIdx];
                var count = VectorPath.PointsPerVerb(verb);
                if (verb == VectorPathVerb.LineTo && vIdx > 1)
                {
                    endWalls[i] = (prevPt, new Vector2(pts[pi], pts[pi + 1]));
                    foundEndWall = true;
                    break;
                }
                if (count >= 2)
                {
                    prevPt = new Vector2(pts[pi + count - 2], pts[pi + count - 1]);
                }
                pi += count;
            }
            Assert.True(foundEndWall, $"Expected straight end wall LineTo in slice {i}.");
        }

        // Boundary angles between slices (clockwise from -90 deg / 12 o'clock):
        // Joint 0->1: -90 + 0.54 * 360 = 104.4 deg
        // Joint 1->2: 104.4 + 0.31 * 360 = 216.0 deg
        // Joint 2->0 (12 o'clock wrap): 270.0 deg (-90.0 deg)
        float[] jointAnglesDeg = [104.4f, 216.0f, 270.0f];
        var center = new Vector2(88f, 88f);

        for (var j = 0; j < 3; j++)
        {
            var next = (j + 1) % 3;
            var rad = jointAnglesDeg[j] * (MathF.PI / 180f);
            var rayUnit = new Vector2(MathF.Cos(rad), MathF.Sin(rad));
            var tangentUnit = new Vector2(-rayUnit.Y, rayUnit.X);

            var endDir = Vector2.Normalize(endWalls[j].OutPt - endWalls[j].InPt);
            var startDir = Vector2.Normalize(startWalls[next].OutPt - startWalls[next].InPt);

            // Both walls must be strictly parallel to the true radial boundary ray (zero chord-normal tilt).
            var endCross = MathF.Abs((endDir.X * rayUnit.Y) - (endDir.Y * rayUnit.X));
            var startCross = MathF.Abs((startDir.X * rayUnit.Y) - (startDir.Y * rayUnit.X));
            Assert.True(endCross < 1e-4f, $"Joint {j}->{next} end wall is tilted from radial ray (cross={endCross}).");
            Assert.True(startCross < 1e-4f, $"Joint {j}->{next} start wall is tilted from radial ray (cross={startCross}).");

            // Constant perpendicular pixel gap from inner ring to outer ring (zero V-pinching or inner overlap).
            var innerPerpGap = Vector2.Dot(startWalls[next].InPt - center, tangentUnit)
                - Vector2.Dot(endWalls[j].InPt - center, tangentUnit);
            var outerPerpGap = Vector2.Dot(startWalls[next].OutPt - center, tangentUnit)
                - Vector2.Dot(endWalls[j].OutPt - center, tangentUnit);

            Assert.InRange(innerPerpGap, 2.18f, 2.22f);
            Assert.InRange(outerPerpGap, 2.18f, 2.22f);
            Assert.InRange(MathF.Abs(outerPerpGap - innerPerpGap), 0f, 0.01f);
        }

        // Selecting a slice pops its outer radius outward while keeping the inner ring radius calm and unbroken.
        var baseOuterRadius = EstimateMaxDistanceFromCenter(spec.Layers[0].Path, center);
        var baseInnerRadius = EstimateMinDistanceFromCenter(spec.Layers[0].Path, center);
        donut.SelectSlice(0);
        scheduler.FlushFrame();
        Assert.True(VectorPathTable.For(arena).TryGet(arena, donut.CanvasNode, out var selectedSpec));
        var activeOuterRadius = EstimateMaxDistanceFromCenter(selectedSpec!.Layers[0].Path, center);
        var activeInnerRadius = EstimateMinDistanceFromCenter(selectedSpec.Layers[0].Path, center);
        Assert.InRange(activeOuterRadius - baseOuterRadius, 2.8f, 3.2f);
        Assert.InRange(MathF.Abs(activeInnerRadius - baseInnerRadius), 0f, 0.05f);

        // Single 100% slice renders 1 seamless 360-degree closed hollow ring (2 MoveTo subpaths: outer + inner).
        donut.SelectSlice(-1);
        donut.Slices = [new("All", 100)];
        scheduler.FlushFrame();
        Assert.True(VectorPathTable.For(arena).TryGet(arena, donut.CanvasNode, out var singleSpec));
        Assert.Single(singleSpec!.Layers);
        Assert.Equal(2, CountVerbs(singleSpec.Layers[0].Path, VectorPathVerb.MoveTo));

        // Empty data renders 1 seamless placeholder ring track.
        donut.Slices = [];
        scheduler.FlushFrame();
        Assert.True(VectorPathTable.For(arena).TryGet(arena, donut.CanvasNode, out var emptySpec));
        Assert.Single(emptySpec!.Layers);
        Assert.NotEqual(0u, emptySpec.Layers[0].FillRgba);
        Assert.Equal(0f, emptySpec.Layers[0].StrokeWidth);

        // Extreme tiny sliver (0.4%) + 99.6% slice renders 2 valid closed filled layers without inversion.
        donut.Slices = [new("Dominant", 99.6), new("Sliver", 0.4)];
        scheduler.FlushFrame();
        Assert.True(VectorPathTable.For(arena).TryGet(arena, donut.CanvasNode, out var sliverSpec));
        Assert.Equal(2, sliverSpec!.Layers.Length);
        Assert.All(sliverSpec.Layers, static l =>
        {
            Assert.NotEqual(0u, l.FillRgba);
            Assert.Equal(0f, l.StrokeWidth);
            Assert.True(l.Path.VerbCount >= 4);
        });

        donut.Unmount(arena);
        scheduler.FlushFrame();
        Assert.Equal(0, VectorPathTable.For(arena).Count);
    }

    [Fact]
    public void ArcSunburst_And_ArcChordDiagram_UseClosedAnnularSectors_AndRenderHiDpiComparisonSnapshots()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "DonutSnapshotRoot");
        var layout = new FlexLayoutEngine();
        using var backend = new SkiaWasmRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var host = arena.CreateNode(ElementTag.Div, "Host");
        ref var hostExt = ref LayoutStyleTable.Edit(arena, host);
        hostExt.Display = LayoutDisplayMode.Flex;
        hostExt.HasFlexDirection = true;
        hostExt.FlexDirection = FlexDirection.Row;
        hostExt.HasAlignItems = true;
        hostExt.AlignItems = AlignItems.Center;
        hostExt.SetGap(18f);
        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { Width = 1140f, Padding = EdgeInsets.All(24f) });
        arena.AppendChild(root, host);

        var revenueMix = new ArcDonutChart
        {
            Title = "Revenue Mix",
            Slices =
            [
                new("Enterprise", 54),
                new("Team", 31),
                new("Starter", 15)
            ],
            SizePx = 176f,
            CenterLabel = "Share",
            ShowLegend = true,
            Config = config
        };

        var sunburst = new ArcSunburst
        {
            Title = "Bundle Breakdown",
            SizePx = 196f,
            Root = new ArcSunburstNode("Total", 0,
            [
                new("Core", 0, [new("Arena", 28), new("Reactive", 22)]),
                new("GPU", 0, [new("D3D11", 20), new("Metal", 14)]),
                new("Style", 16)
            ]),
            Config = config
        };

        var chord = new ArcChordDiagram
        {
            Title = "Service Mesh",
            SizePx = 196f,
            Labels = ["Gateway", "Auth", "Billing", "Search"],
            Matrix =
            [
                [0, 34, 22, 18],
                [12, 0, 16, 9],
                [8, 14, 0, 11],
                [15, 7, 10, 0]
            ],
            Config = config
        };

        var revenueWrap = arena.CreateNode(ElementTag.Div, "RevenueWrap");
        ref var revExt = ref LayoutStyleTable.Edit(arena, revenueWrap);
        revExt.HasFlexShrink = true;
        revExt.FlexShrink = 0f;
        StyleResolver.SetInlineStyle(arena, revenueWrap, new StyleDeclaration { Width = 430f });
        arena.AppendChild(host, revenueWrap);

        revenueMix.Mount(arena, revenueWrap);
        sunburst.Mount(arena, host);
        chord.Mount(arena, host);

        void RenderAndSave(ArcThemeConfig themeCfg, string fileName)
        {
            config.UpdateTheme(themeCfg);
            scheduler.FlushFrame();
            var theme = config.Theme.Value;
            var alias = theme.Alias;
            var global = ArcGlobalToken.FromAlias(in alias);
            pipeline.ClearColorRgba = global.Background.Packed;
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration
            {
                Width = 1140f,
                Height = 290f,
                Background = global.Background
            });
            ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
            StyleResolver.ResolveTree(arena, root);
            _ = pipeline.TickFrame(root, 1140f, 290f, 2f, 16.0);

            var dirInfo = new DirectoryInfo(AppContext.BaseDirectory);
            while (dirInfo is not null && !File.Exists(Path.Combine(dirInfo.FullName, "WowUI.slnx")))
            {
                dirInfo = dirInfo.Parent;
            }
            var outDir = Path.Combine(dirInfo!.FullName, "artifacts", "verify", "arcdesign");
            Directory.CreateDirectory(outDir);
            Assert.True(backend.SaveSnapshotPng(Path.Combine(outDir, fileName)));
        }

        RenderAndSave(ArcThemeConfig.LightDefault, "arc-donut-joints-light.png");
        RenderAndSave(ArcThemeConfig.DarkDefault, "arc-donut-joints-dark.png");

        // Verify ArcSunburst uses closed filled wedges with zero stroked arcs.
        Assert.True(VectorPathTable.For(arena).TryGet(arena, sunburst.CanvasNode, out var sunSpec));
        Assert.True(sunSpec!.Layers.Length >= 5);
        Assert.All(sunSpec.Layers, static l =>
        {
            Assert.NotEqual(0u, l.FillRgba);
            Assert.Equal(0f, l.StrokeWidth);
        });

        // Verify ArcChordDiagram outer group arcs are closed filled layers (chords have 0.75f thin border, outer sectors have 0f stroke).
        Assert.True(VectorPathTable.For(arena).TryGet(arena, chord.CanvasNode, out var chordSpec));
        Assert.Contains(chordSpec!.Layers, static l => l.FillRgba != 0u && l.StrokeWidth == 0f);
        Assert.DoesNotContain(chordSpec.Layers, static l => l.FillRgba == 0u && l.StrokeWidth >= 4f);

        revenueMix.Unmount(arena);
        sunburst.Unmount(arena);
        chord.Unmount(arena);
        scheduler.FlushFrame();
        Assert.Equal(0, VectorPathTable.For(arena).Count);
    }

    private static int CountVerbs(VectorPath path, VectorPathVerb target)
    {
        var count = 0;
        var verbs = path.Verbs;
        for (var i = 0; i < verbs.Length; i++)
        {
            if (verbs[i] == target) count++;
        }
        return count;
    }

    private static float EstimateMaxDistanceFromCenter(VectorPath path, Vector2 center)
    {
        var verbs = path.Verbs;
        var pts = path.Points;
        var pi = 0;
        var maxDist = 0f;
        for (var i = 0; i < verbs.Length; i++)
        {
            var count = VectorPath.PointsPerVerb(verbs[i]);
            if (count >= 2)
            {
                var anchor = new Vector2(pts[pi + count - 2], pts[pi + count - 1]);
                var d = Vector2.Distance(anchor, center);
                if (d > maxDist) maxDist = d;
            }
            pi += count;
        }
        return maxDist;
    }

    private static float EstimateMinDistanceFromCenter(VectorPath path, Vector2 center)
    {
        var verbs = path.Verbs;
        var pts = path.Points;
        var pi = 0;
        var minDist = float.MaxValue;
        for (var i = 0; i < verbs.Length; i++)
        {
            var count = VectorPath.PointsPerVerb(verbs[i]);
            if (count >= 2)
            {
                var anchor = new Vector2(pts[pi + count - 2], pts[pi + count - 1]);
                var d = Vector2.Distance(anchor, center);
                if (d < minDist) minDist = d;
            }
            pi += count;
        }
        return minDist;
    }
}
