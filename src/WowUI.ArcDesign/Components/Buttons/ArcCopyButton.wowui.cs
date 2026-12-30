using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// One-click copy button (<c>ArcCopyButton.wowui</c> + <c>ArcCopyButton.wowui.cs</c>) writing
/// <see cref="TextToCopy"/> to an optional <see cref="Clipboard"/>, raising <see cref="OnCopied"/>,
/// transitioning its icon from <see cref="ArcIconName.Copy"/> to <see cref="ArcIconName.Check"/>,
/// and automatically resetting <see cref="Copied"/> using a controllable <see cref="TimeProvider"/>.
/// </summary>
public partial class ArcCopyButton
{
    private ITimer? _resetTimer;
    private ReactiveScheduler? _mountedScheduler;
    private bool _disposed;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Resolved display label for the idle or copied state.</summary>
    public string EffectiveDisplayLabel
    {
        get
        {
            if (Copied)
            {
                if (!string.IsNullOrEmpty(CopiedLabel)) return CopiedLabel;
                return string.IsNullOrEmpty(Label) ? string.Empty : AmbientLocale.CopiedText;
            }
            return Label;
        }
    }

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
    };

    /// <summary>Copies <see cref="TextToCopy"/> to <see cref="Clipboard"/>, updates <see cref="Copied"/>, and schedules reset.</summary>
    public bool Copy()
    {
        if (EffectiveDisabled) return false;

        var payload = TextToCopy ?? string.Empty;
        _ = (Clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena))?.SetText(payload);
        Copied = true;
        OnCopied?.Invoke(payload);
        ScheduleReset();
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _disposed = false;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var name = Copied
                ? (!string.IsNullOrEmpty(CopiedLabel) ? CopiedLabel : AmbientLocale.CopiedText)
                : (!string.IsNullOrEmpty(Label) ? Label : AmbientLocale.CopyText);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: name,
                isEnabled: !EffectiveDisabled,
                isFocusable: !EffectiveDisabled);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _disposed = true;
            CancelResetTimer();
            _mountedScheduler = null;
        }));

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

    private void ScheduleReset()
    {
        CancelResetTimer();
        var delayMs = ResetDelayMs;
        if (delayMs <= 0 || _disposed) return;

        var clock = TimeProvider ?? System.TimeProvider.System;
        _resetTimer = clock.CreateTimer(
            static state => ((ArcCopyButton)state!).OnResetTimerTick(),
            this,
            TimeSpan.FromMilliseconds(delayMs),
            Timeout.InfiniteTimeSpan);
    }

    private void OnResetTimerTick()
    {
        if (_disposed) return;
        CancelResetTimer();

        var scheduler = _mountedScheduler;
        if (scheduler is null || scheduler.CheckAccess())
        {
            if (!_disposed) Copied = false;
        }
        else
        {
            scheduler.PostToFrame(() =>
            {
                if (!_disposed) Copied = false;
            });
        }
    }

    private void CancelResetTimer()
    {
        _resetTimer?.Dispose();
        _resetTimer = null;
    }

    private void HandleClick() => _ = Copy();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = Copy();
        }
    }
}
