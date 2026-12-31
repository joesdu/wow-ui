using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Internal zero-reflection dynamic <see cref="WowComponent"/> mount host used by custom cell templates,
/// custom cell editors, row details, and schema-driven field containers without perturbing exported
/// <see cref="ArcComponentBase"/> catalog counts.
/// </summary>
internal sealed class ArcDynamicSlotHost : WowComponent
{
    private readonly ArcScopedState<WowComponent?> _component = new(null);

    /// <summary>Dynamic child component to mount inside this host container.</summary>
    public WowComponent? Component
    {
        get => _component.Value;
        set => _component.Value = value;
    }

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var host = ctx.CreateElement(ElementTag.Div, "ArcDynamicSlotHost");
        _component.Attach(ref disposables);

        AnchorSlot? activeSlot = null;
        WowComponent? mounted = null;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = _component.Value;
            if (!arena.IsAlive(host) || ReferenceEquals(next, mounted))
            {
                return;
            }

            activeSlot?.Dispose();
            activeSlot = null;
            mounted = null;

            if (next is not null)
            {
                var anchor = new AnchorSlot(arena, host);
                anchor.Mount((ref ComponentMountContext slotCtx, NodeId parent, NodeId insertBefore, ref DisposableBag slotDisposables) =>
                {
                    slotCtx.MountChild(next, parent, ref slotDisposables, insertBefore);
                });
                activeSlot = anchor;
                mounted = next;
                StyleResolver.ResolveTree(arena, host);
            }
        }, ReactiveScheduler.Current));

        disposables.Add(new ActionDisposable(() =>
        {
            activeSlot?.Dispose();
            activeSlot = null;
            mounted = null;
        }));

        return host;
    }
}
