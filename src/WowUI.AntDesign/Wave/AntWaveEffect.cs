using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design click wave ripple effect driven by <see cref="AnimationController"/>.
/// Expands an outer border ring and fades opacity over <c>MotionDurationSlowMs</c> with
/// <see cref="CssEasing.MotionEaseOut"/> using zero runtime reflection.
/// Automatically suppresses when <c>SeedToken.Motion == false</c>, <c>AnimationController.MotionEnabled == false</c>,
/// or the target element is <see cref="ElementStateFlags.Disabled"/> or <see cref="ElementStateFlags.Loading"/>.
/// </summary>
public sealed class AntWaveEffect
{
    /// <summary>Initial border ring opacity at wave onset.</summary>
    public const float DefaultInitialOpacity = 0.45f;

    /// <summary>Target outward expansion distance (in logical pixels per side) of the wave ring.</summary>
    public const float DefaultWaveSpreadPx = 6f;

    /// <summary>Interned CSS class atom stamped on wave ring overlay nodes.</summary>
    public static readonly ushort ClassWave = CssAtomRegistry.Intern("ant-wave");

    private NodeId _waveNode = NodeId.None;

    /// <summary>Retained overlay ring node inside the target element, or <see cref="NodeId.None"/> before first trigger.</summary>
    public NodeId WaveNode => _waveNode;

    /// <summary>Number of wave animations actually triggered (suppressed triggers do not increment this count).</summary>
    public int TriggerCount { get; private set; }

    /// <summary>Disables this wave effect instance unconditionally when <see langword="true"/>.</summary>
    public bool Disabled { get; set; }

    /// <summary>Optional custom wave ring color overriding the default theme/caller color.</summary>
    public ColorRgba? CustomColor { get; set; }

    /// <summary>Returns <see langword="true"/> when this wave effect currently has in-flight transitions in <paramref name="controller"/>.</summary>
    public bool IsActive(AnimationController? controller)
        => controller is not null
            && !_waveNode.IsNone
            && controller.HasActiveTransition(_waveNode);

    /// <summary>Returns <see langword="true"/> when a wave effect must be suppressed for the given target, theme, and controller state.</summary>
    public static bool ShouldSuppress(
        NodeArena arena,
        NodeId targetNode,
        in ResolvedTheme theme,
        AnimationController? controller = null,
        bool isDisabled = false,
        bool isLoading = false,
        float? durationOverrideMs = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (isDisabled || isLoading) return true;
        if (!arena.IsAlive(targetNode)) return true;

        var state = arena.GetState(targetNode);
        if ((state & (ElementStateFlags.Disabled | ElementStateFlags.Loading)) != 0)
        {
            return true;
        }

        if (!theme.Alias.Map.Seed.Motion)
        {
            return true;
        }

        var anim = controller ?? StyleResolver.GetAnimationController(arena);
        if (anim is null || !anim.MotionEnabled)
        {
            return true;
        }

        var durationMs = durationOverrideMs ?? theme.Alias.MotionDurationSlowMs;
        return !float.IsFinite(durationMs) || durationMs <= 0f;
    }

    /// <summary>
    /// Triggers the expanding AntD click ripple ring around <paramref name="targetNode"/>.
    /// Returns <see langword="true"/> if the wave animation started, or <see langword="false"/> if suppressed.
    /// </summary>
    public bool Trigger(
        NodeArena arena,
        NodeId targetNode,
        in ResolvedTheme theme,
        ColorRgba? waveColor = null,
        AnimationController? controller = null,
        bool isDisabled = false,
        bool isLoading = false,
        float? durationOverrideMs = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (Disabled || ShouldSuppress(arena, targetNode, in theme, controller, isDisabled, isLoading, durationOverrideMs))
        {
            return false;
        }

        var anim = controller ?? StyleResolver.GetAnimationController(arena);
        if (anim is null)
        {
            return false;
        }

        var durationMs = durationOverrideMs ?? theme.Alias.MotionDurationSlowMs;
        var borderWidth = MathF.Max(2f, theme.Alias.LineWidth * 2f);
        var ringNode = EnsureWaveNode(arena, targetNode, borderWidth);

        var targetVisual = arena.GetVisualStyle(targetNode);
        var targetBox = arena.GetBoxModel(targetNode).BorderBox;
        var baseRadius = targetVisual.BorderRadius;
        var targetScaleX = targetBox.Width > 1f
            ? (targetBox.Width + DefaultWaveSpreadPx * 2f) / targetBox.Width
            : 1.12f;
        var targetScaleY = targetBox.Height > 1f
            ? (targetBox.Height + DefaultWaveSpreadPx * 2f) / targetBox.Height
            : 1.28f;

        var color = CustomColor ?? waveColor ?? theme.Alias.ColorPrimary;

        // Restart cleanly from 0% when re-clicked mid-wave.
        anim.CancelTransitions(ringNode);

        var started = false;
        started |= anim.StartTransition(arena, ringNode, AnimatableProperty.Opacity, DefaultInitialOpacity, 0f, durationMs, CssEasing.MotionEaseOut);
        started |= anim.StartTransition(arena, ringNode, AnimatableProperty.ScaleX, 1f, targetScaleX, durationMs, CssEasing.MotionEaseOut);
        started |= anim.StartTransition(arena, ringNode, AnimatableProperty.ScaleY, 1f, targetScaleY, durationMs, CssEasing.MotionEaseOut);
        started |= anim.StartTransition(arena, ringNode, AnimatableProperty.BorderColor, color, color.WithAlpha(0f), durationMs, CssEasing.MotionEaseOut);
        started |= anim.StartTransition(arena, ringNode, AnimatableProperty.BorderRadius, baseRadius, baseRadius + DefaultWaveSpreadPx * 0.5f, durationMs, CssEasing.MotionEaseOut);

        if (started)
        {
            TriggerCount++;
        }

        return started;
    }

    /// <summary>Cancels any in-flight wave animation and restores the wave ring to hidden idle state.</summary>
    public void Cancel(NodeArena arena, AnimationController? controller = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (_waveNode.IsNone)
        {
            return;
        }

        var anim = controller ?? StyleResolver.GetAnimationController(arena);
        anim?.CancelTransitions(_waveNode);

        if (arena.IsAlive(_waveNode))
        {
            ref var visual = ref arena.GetVisualStyle(_waveNode);
            visual.Opacity = 0f;
            visual.BorderColorRgba = 0u;
            StyleResolver.SetCompositorTransform(arena, _waveNode, NodeCompositorTransform.Identity);
            arena.MarkDirty(_waveNode, DirtyFlags.Paint | DirtyFlags.Compositor);
        }
    }

    /// <summary>Resets internal node reference after the host element is unmounted.</summary>
    public void Detach() => _waveNode = NodeId.None;

    private NodeId EnsureWaveNode(NodeArena arena, NodeId targetNode, float borderWidth)
    {
        var extTable = LayoutStyleTable.For(arena);
        var hostExt = extTable.Get(arena, targetNode);
        if (hostExt.Position == PositionType.Static)
        {
            hostExt.Position = PositionType.Relative;
            extTable.Set(arena, targetNode, in hostExt);
        }

        if (!_waveNode.IsNone && arena.IsAlive(_waveNode) && arena.GetTopology(_waveNode).Parent == targetNode)
        {
            return _waveNode;
        }

        var ring = arena.CreateNode(ElementTag.Div, "ant-wave");
        arena.ToggleClass(ring, ClassWave, true);
        arena.AppendChild(targetNode, ring);

        // Place behind the host element in paint/hit-test order so the outer halo never intercepts clicks.
        var ringExt = ExtendedLayoutStyle.Default;
        ringExt.Position = PositionType.Absolute;
        ringExt.SetInset(LayoutLength.Px(0f));
        ringExt.SetZIndex(-1);
        extTable.Set(arena, ring, in ringExt);

        // Layer-2 inline idle state ensures subsequent StyleResolver.ResolveTree passes keep the idle ring invisible.
        StyleResolver.SetInlineStyle(arena, ring, new StyleDeclaration
        {
            Opacity = 0f,
            Border = EdgeInsets.All(borderWidth),
            Background = new ColorRgba(0, 0, 0, 0),
            BorderColor = new ColorRgba(0, 0, 0, 0)
        });

        _waveNode = ring;
        return ring;
    }
}
