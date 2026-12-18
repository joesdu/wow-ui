using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Animated lock/unlock padlock toggle switch (<c>ArcPadlockToggle.wowui</c> + <c>ArcPadlockToggle.wowui.cs</c>)
/// drawing an articulated GPU <see cref="VectorPath"/> padlock shackle that lifts open when unlocked
/// and snaps closed when locked.
/// </summary>
public partial class ArcPadlockToggle
{
    private const float ViewBox = 24f;
    private NodeId _lockIconNode = NodeId.None;

    /// <summary>Current visible status label (<see cref="LockedLabel"/> or <see cref="UnlockedLabel"/>).</summary>
    public string ActiveLabel => Locked ? LockedLabel : UnlockedLabel;

    private float ThumbOffsetX => Locked ? 24f : 0f;

    /// <summary>Toggles <see cref="Locked"/> and notifies <see cref="OnLockChange"/>.</summary>
    public void Toggle() => SetLocked(!Locked);

    /// <summary>Sets <see cref="Locked"/> to <see langword="true"/>.</summary>
    public void Lock() => SetLocked(true);

    /// <summary>Sets <see cref="Locked"/> to <see langword="false"/>.</summary>
    public void Unlock() => SetLocked(false);

    private void SetLocked(bool next)
    {
        if (Locked == next) return;
        Locked = next;
        OnLockChange?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var iconNode = _lockIconNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Locked;
            _ = LockedLabel;
            _ = UnlockedLabel;
            SyncLockVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncLockVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!iconNode.IsNone && arena.IsAlive(iconNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, iconNode);
            }
            _lockIconNode = NodeId.None;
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
        SyncLockVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.CheckBox,
            name: ActiveLabel,
            value: Locked ? "Locked" : "Unlocked",
            isEnabled: true,
            isFocusable: true,
            isChecked: Locked);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Space || key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            Toggle();
        }
    }

    private void SyncLockVector(NodeArena arena)
    {
        if (_lockIconNode.IsNone || !arena.IsAlive(_lockIconNode)) return;

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcSpecialToken.FromTheme(in theme, cfg, out _);

        var locked = Locked;
        var color = locked ? token.Accent : token.TextSecondary;

        // Padlock body (rounded rect)
        var body = new VectorPathBuilder(12);
        ArcSpecialVectorHelper.AppendRoundedRect(body, 5f, 11f, 14f, 10f, 2.5f);

        // Shackle: latched closed vs lifted open
        var shackle = new VectorPathBuilder(8);
        if (locked)
        {
            shackle.MoveTo(8f, 11f)
                .LineTo(8f, 7.5f)
                .CubicTo(8f, 4.5f, 16f, 4.5f, 16f, 7.5f)
                .LineTo(16f, 11f);
        }
        else
        {
            shackle.MoveTo(8f, 11f)
                .LineTo(8f, 6.2f)
                .CubicTo(8f, 3.2f, 16f, 3.2f, 16f, 6.2f)
                .LineTo(16f, 7.8f);
        }

        // Keyhole dot
        var keyhole = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(keyhole, 12f, 16f, 1.35f);

        var layers = new[]
        {
            ArcSpecialVectorHelper.CreateFillLayer(body.Build(), ViewBox, ViewBox, ArcOklch.WithAlpha(color, 0.16), strokeColor: color, strokeWidth: 1.8f),
            ArcSpecialVectorHelper.CreateStrokeLayer(shackle.Build(), ViewBox, ViewBox, color, 1.85f),
            ArcSpecialVectorHelper.CreateFillLayer(keyhole.Build(), ViewBox, ViewBox, color)
        };

        VectorPathTable.For(arena).Set(arena, _lockIconNode, new NodeVectorPathSpec(layers));
    }
}
