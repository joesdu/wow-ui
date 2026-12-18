using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Holographic sheen interactive card (<c>ArcHoloCard.wowui</c> + <c>ArcHoloCard.wowui.cs</c>)
/// tracking pointer tilt coordinates (<see cref="TiltX"/>, <see cref="TiltY"/> in <c>[-1, 1]</c>)
/// and rendering a live GPU <see cref="VectorPath"/> iridescent diagonal specular sweep with parallax shift.
/// </summary>
public partial class ArcHoloCard
{
    private const float ViewBoxW = 320f;
    private const float ViewBoxH = 200f;

    private NodeId _cardNode = NodeId.None;
    private NodeId _sheenNode = NodeId.None;

    /// <summary>Mounted GPU holographic sheen canvas node.</summary>
    public NodeId SheenNode => _sheenNode;

    /// <summary>Horizontal tilt clamped to <c>[-1, 1]</c>.</summary>
    public float NormalizedTiltX => Math.Clamp(ArcSpecialVectorHelper.SanitizeFloat(TiltX), -1f, 1f);

    /// <summary>Vertical tilt clamped to <c>[-1, 1]</c>.</summary>
    public float NormalizedTiltY => Math.Clamp(ArcSpecialVectorHelper.SanitizeFloat(TiltY), -1f, 1f);

    /// <summary>True when either tilt axis is non-zero.</summary>
    public bool IsTilted => MathF.Abs(NormalizedTiltX) > 0.01f || MathF.Abs(NormalizedTiltY) > 0.01f;

    private float ParallaxX => NormalizedTiltX * 3f;
    private float ParallaxY => NormalizedTiltY * 3f;

    private bool HasHeader =>
        !string.IsNullOrEmpty(Title)
        || !string.IsNullOrEmpty(Subtitle)
        || !string.IsNullOrEmpty(Badge);

    /// <summary>Programmatically updates normalized holographic tilt coordinates in <c>[-1, 1]</c>.</summary>
    public void SetTilt(float tiltX, float tiltY)
    {
        TiltX = Math.Clamp(ArcSpecialVectorHelper.SanitizeFloat(tiltX), -1f, 1f);
        TiltY = Math.Clamp(ArcSpecialVectorHelper.SanitizeFloat(tiltY), -1f, 1f);
    }

    /// <summary>Resets holographic tilt back to resting center <c>(0, 0)</c>.</summary>
    public void ResetTilt()
    {
        TiltX = 0f;
        TiltY = 0f;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var sheen = _sheenNode;
        var scheduler = ReactiveScheduler.Current;

        if (!sheen.IsNone && arena.IsAlive(sheen))
        {
            arena.SetBoundaries(sheen, NodeBoundaryFlags.IgnoreHitTest);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = TiltX;
            _ = TiltY;
            _ = Title;
            _ = Subtitle;
            _ = Badge;
            SyncSheenVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncSheenVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!sheen.IsNone && arena.IsAlive(sheen))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, sheen);
            }
            _cardNode = NodeId.None;
            _sheenNode = NodeId.None;
        }));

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
        SyncSheenVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var tiltVal = string.Create(CultureInfo.InvariantCulture, $"tilt({NormalizedTiltX:0.##}, {NormalizedTiltY:0.##})");
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Holographic Card",
            value: tiltVal,
            helpText: Subtitle);
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _cardNode.IsNone || !arena.IsAlive(_cardNode)) return;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _cardNode);
        var w = box.Width > 1f ? box.Width : ViewBoxW;
        var h = box.Height > 1f ? box.Height : ViewBoxH;
        var nx = Math.Clamp(((evt.PointerX - box.X) / w) * 2f - 1f, -1f, 1f);
        var ny = Math.Clamp(((evt.PointerY - box.Y) / h) * 2f - 1f, -1f, 1f);
        SetTilt(nx, ny);
    }

    private void HandlePointerLeave() => ResetTilt();

    private void SyncSheenVector(NodeArena arena)
    {
        if (_sheenNode.IsNone || !arena.IsAlive(_sheenNode)) return;

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcSpecialToken.FromTheme(in theme, cfg, out _);

        var tx = NormalizedTiltX;
        var ty = NormalizedTiltY;
        var shiftX = tx * 95f;
        var shiftY = ty * 45f;
        var intensity = IsTilted ? 1f : 0.45f;

        // Band 1: Iridescent primary prism ribbon
        var bandA = new VectorPathBuilder(6);
        var ax = 55f + shiftX;
        bandA.MoveTo(ax - 32f, -20f)
            .LineTo(ax + 44f, -20f)
            .LineTo(ax - 12f, ViewBoxH + 20f)
            .LineTo(ax - 88f, ViewBoxH + 20f)
            .Close();

        // Band 2: Secondary chromatic prism ribbon
        var bandB = new VectorPathBuilder(6);
        var bx = 148f + shiftX * 1.15f;
        bandB.MoveTo(bx - 24f, -20f)
            .LineTo(bx + 36f, -20f)
            .LineTo(bx - 22f, ViewBoxH + 20f)
            .LineTo(bx - 82f, ViewBoxH + 20f)
            .Close();

        // Band 3: Specular highlight orb following pointer
        var glint = new VectorPathBuilder(8);
        var gx = ViewBoxW * 0.5f + tx * (ViewBoxW * 0.36f);
        var gy = ViewBoxH * 0.5f + shiftY;
        ArcSpecialVectorHelper.AppendCircle(glint, gx, gy, 54f);

        // Crisp top specular rim line
        var rim = new VectorPathBuilder(4);
        rim.MoveTo(12f, 2f).LineTo(ViewBoxW - 12f, 2f);

        var layers = new[]
        {
            ArcSpecialVectorHelper.CreateFillLayer(bandA.Build(), ViewBoxW, ViewBoxH, token.HoloSheenA, opacity: 0.72f * intensity),
            ArcSpecialVectorHelper.CreateFillLayer(bandB.Build(), ViewBoxW, ViewBoxH, token.HoloSheenB, opacity: 0.68f * intensity),
            ArcSpecialVectorHelper.CreateFillLayer(glint.Build(), ViewBoxW, ViewBoxH, token.HoloSheenC, opacity: 0.48f * intensity),
            ArcSpecialVectorHelper.CreateStrokeLayer(rim.Build(), ViewBoxW, ViewBoxH, token.GlassSheen, 2f, opacity: 0.85f)
        };

        VectorPathTable.For(arena).Set(arena, _sheenNode, new NodeVectorPathSpec(layers));
    }
}
