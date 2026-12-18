using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Visual surface variant shared across Arc Design button controls.</summary>
public enum ArcButtonVariant : byte
{
    Default = 0,
    Primary = 1,
    Secondary = 2,
    Outline = 3,
    Ghost = 4,
    Link = 5,
    Danger = 6
}

/// <summary>
/// Arc Design primary button (<c>ArcButton.wowui</c> + <c>ArcButton.wowui.cs</c>) supporting 7 variants,
/// Small/Medium/Large sizes (automatically tightening in Compact density), leading/trailing GPU Lucide icons,
/// loading spinner, block width, AntD-calibrated crisp corners (<c>6px</c> default / <c>4px</c> compact, pill only when
/// <see cref="Pill"/> is <see langword="true"/>), MVVM <see cref="Command"/> binding, keyboard activation (Enter/Space),
/// and <see cref="SemanticsRole.Button"/> accessibility.
/// </summary>
public partial class ArcButton
{
    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Resolved Lucide icon size in logical pixels for the current <see cref="Size"/>.</summary>
    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
    };

    /// <summary>Programmatically triggers this button when enabled and not loading.</summary>
    public bool Press()
    {
        if (EffectiveDisabled || Loading) return false;
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var evt = new RoutedEvent(EventKind.Click, RootNode);
            _ = arena.DispatchEvent(evt);
            return true;
        }
        if (Command is { } cmd && cmd.CanExecute(CommandParameter))
        {
            cmd.Execute(CommandParameter);
        }
        OnClick?.Invoke();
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

        IDisposable? activeCommandSub = null;
        disposables.Add(new ActionDisposable(() =>
        {
            activeCommandSub?.Dispose();
            activeCommandSub = null;
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var cmd = Command;
            var param = CommandParameter;
            activeCommandSub?.Dispose();
            activeCommandSub = null;
            if (cmd is not null)
            {
                activeCommandSub = WowUI.Mvvm.CommandBinding.BindCommand(arena, rootNode, cmd, param, scheduler);
            }
            else
            {
                arena.SetStateFlag(rootNode, ElementStateFlags.Disabled, EffectiveDisabled);
                arena.SetStateFlag(rootNode, ElementStateFlags.Loading, Loading);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var isDisabled = EffectiveDisabled;
            var isLoading = Loading;
            if (Command is null)
            {
                arena.SetStateFlag(rootNode, ElementStateFlags.Disabled, isDisabled);
                arena.SetStateFlag(rootNode, ElementStateFlags.Loading, isLoading);
            }
            else
            {
                if (isDisabled)
                {
                    arena.SetStateFlag(rootNode, ElementStateFlags.Disabled, true);
                }
                if (isLoading)
                {
                    arena.SetStateFlag(rootNode, ElementStateFlags.Loading, true);
                }
            }
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: string.IsNullOrEmpty(Text) ? null : Text,
                helpText: isLoading ? AmbientLocale.LoadingText : null,
                isEnabled: !isDisabled && !isLoading,
                isFocusable: !isDisabled && !isLoading);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleClick(RoutedEvent evt)
    {
        var arena = MountedArena;
        if (EffectiveDisabled || Loading)
        {
            evt.StopImmediatePropagation();
            return;
        }
        if (arena is not null && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var state = arena.GetState(RootNode);
            if ((state & (ElementStateFlags.Disabled | ElementStateFlags.Loading)) != 0)
            {
                evt.StopImmediatePropagation();
                return;
            }
        }

        OnClick?.Invoke();
        OnClickRouted?.Invoke(evt);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled || Loading) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
            {
                _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, RootNode));
            }
            else
            {
                OnClick?.Invoke();
            }
        }
    }
}
