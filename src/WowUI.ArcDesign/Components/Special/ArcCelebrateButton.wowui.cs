using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive celebration button (<c>ArcCelebrateButton.wowui</c> + <c>ArcCelebrateButton.wowui.cs</c>)
/// triggering deterministic multi-shape GPU <see cref="VectorPath"/> confetti bursts across OKLCH accent colors.
/// </summary>
public partial class ArcCelebrateButton
{
    private const float ViewBoxW = 240f;
    private const float ViewBoxH = 96f;

    private readonly ArcScopedState<float> _burstProgress = new(0f);
    private NodeId _burstNode = NodeId.None;

    /// <summary>Mounted GPU confetti burst canvas node.</summary>
    public NodeId BurstCanvasNode => _burstNode;

    /// <summary>Current normalized confetti burst progression in <c>[0, 1]</c>.</summary>
    public float BurstProgress => _burstProgress.Value;

    private string CountLabel => TriggerCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Triggers a celebratory confetti burst, increments <see cref="TriggerCount"/>, and invokes <see cref="OnCelebrate"/>.</summary>
    public void Celebrate()
    {
        TriggerCount = TriggerCount + 1;
        _burstProgress.Value = 0.55f;
        OnCelebrate?.Invoke();
    }

    /// <summary>Advances confetti burst expansion progress by <paramref name="delta"/> (clamped to <c>[0, 1]</c>).</summary>
    public void StepBurst(float delta)
    {
        if (!float.IsFinite(delta)) return;
        _burstProgress.Value = Math.Clamp(_burstProgress.Peek() + delta, 0f, 1f);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _burstProgress.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var burstNode = _burstNode;
        var scheduler = ReactiveScheduler.Current;

        if (!burstNode.IsNone && arena.IsAlive(burstNode))
        {
            arena.SetBoundaries(burstNode, NodeBoundaryFlags.IgnoreHitTest);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = TriggerCount;
            _ = BurstCount;
            _ = _burstProgress.Value;
            _ = Label;
            SyncConfettiVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncConfettiVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!burstNode.IsNone && arena.IsAlive(burstNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, burstNode);
            }
            _burstNode = NodeId.None;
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
        SyncConfettiVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: Label,
            value: CountLabel,
            isEnabled: true,
            isFocusable: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            Celebrate();
        }
    }

    private void SyncConfettiVector(NodeArena arena)
    {
        if (_burstNode.IsNone || !arena.IsAlive(_burstNode)) return;

        var triggers = TriggerCount;
        var count = Math.Clamp(BurstCount, 0, 48);
        var progress = _burstProgress.Peek();
        if (triggers <= 0 || count == 0 || progress <= 0.01f)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _burstNode);
            return;
        }

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcSpecialToken.FromTheme(in theme, cfg, out _);

        var cx = ViewBoxW * 0.5f;
        var cy = ViewBoxH * 0.5f;
        var fade = progress >= 0.99f ? 0.35f : Math.Clamp(1.1f - progress * 0.6f, 0.25f, 1f);
        var layers = new VectorPathLayer[count];

        for (var i = 0; i < count; i++)
        {
            // Deterministic golden-angle particle dispersion keyed by trigger count
            var seed = unchecked((uint)(triggers * 2654435761u + (uint)i * 2246822519u));
            var angle = (i * 2.3999632f) + ((seed & 0xFFu) / 255f) * 0.65f;
            var radialNorm = 0.45f + (((seed >> 8) & 0xFFu) / 255f) * 0.55f;
            var radiusX = (36f + 78f * radialNorm) * progress;
            var radiusY = (14f + 30f * radialNorm) * progress;
            var px = cx + MathF.Cos(angle) * radiusX;
            var py = cy + MathF.Sin(angle) * radiusY - (1f - progress) * 4f;
            var size = 2.6f + (((seed >> 16) & 0x3Fu) / 63f) * 2.8f;

            var builder = new VectorPathBuilder(10);
            switch (i % 3)
            {
                case 0:
                    ArcSpecialVectorHelper.AppendStar(builder, px, py, size * 1.15f, size * 0.48f, 4);
                    break;
                case 1:
                    ArcSpecialVectorHelper.AppendDiamond(builder, px, py, size);
                    break;
                default:
                    ArcSpecialVectorHelper.AppendCircle(builder, px, py, size * 0.85f);
                    break;
            }

            var color = token.ResolveSeriesColor(i + triggers);
            layers[i] = ArcSpecialVectorHelper.CreateFillLayer(builder.Build(), ViewBoxW, ViewBoxH, color, opacity: fade);
        }

        VectorPathTable.For(arena).Set(arena, _burstNode, new NodeVectorPathSpec(layers));
    }
}
