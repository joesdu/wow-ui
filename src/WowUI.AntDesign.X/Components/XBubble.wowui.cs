using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X role-aware message bubble (<c>XBubble.wowui</c> + <c>XBubble.wowui.cs</c>) supporting
/// <see cref="XBubblePlacement"/>, <see cref="XBubbleVariant"/>, <see cref="XBubbleShape"/>, loading state,
/// progressive typing reveal via controllable <see cref="TimeProvider"/> / <see cref="AdvanceTyping"/>,
/// and <see cref="HeaderSlot"/> / <see cref="FooterSlot"/> / <see cref="AvatarSlot"/> / <see cref="WowComponent.DefaultSlot"/>.
/// </summary>
public partial class XBubble
{
    private readonly ScopedState<int> _revealedLength = new(0);
    private ReactiveScheduler? _scheduler;
    private ITimer? _typingTimer;
    private bool _typingCompletedNotified;
    private string _lastTrackedContent = string.Empty;

    /// <summary>Optional controllable <see cref="System.TimeProvider"/> driving progressive <see cref="Typing"/> animation (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider? TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Optional named slot rendered above the bubble body.</summary>
    public WowSlot? HeaderSlot
    {
        get => GetSlot("header");
        set => SetSlot("header", value);
    }

    /// <summary>Optional named slot rendered below the bubble body.</summary>
    public WowSlot? FooterSlot
    {
        get => GetSlot("footer");
        set => SetSlot("footer", value);
    }

    /// <summary>Optional named slot overriding the default avatar badge.</summary>
    public WowSlot? AvatarSlot
    {
        get => GetSlot("avatar");
        set => SetSlot("avatar", value);
    }

    /// <summary>Mounted bubble surface body node, or <see cref="NodeId.None"/> when unmounted.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Mounted bubble text node when rendering <see cref="Content"/> without a custom <see cref="WowComponent.DefaultSlot"/>.</summary>
    public NodeId TextNode { get; private set; } = NodeId.None;

    /// <summary>Number of characters currently revealed when <see cref="Typing"/> is enabled.</summary>
    public int VisibleCharCount
    {
        get
        {
            var full = Content ?? string.Empty;
            return Typing ? Math.Clamp(_revealedLength.Value, 0, full.Length) : full.Length;
        }
    }

    /// <summary>True when all characters of <see cref="Content"/> are currently revealed.</summary>
    public bool IsTypingComplete
    {
        get
        {
            var full = Content ?? string.Empty;
            return !Typing || _revealedLength.Value >= full.Length;
        }
    }

    /// <summary>Currently visible text respecting progressive <see cref="Typing"/> reveal.</summary>
    public string DisplayedContent
    {
        get
        {
            var full = Content ?? string.Empty;
            if (!Typing)
            {
                return full;
            }
            var count = Math.Clamp(_revealedLength.Value, 0, full.Length);
            if (count > 0 && count < full.Length && char.IsHighSurrogate(full[count - 1]) && char.IsLowSurrogate(full[count]))
            {
                count++;
            }
            return count >= full.Length ? full : full[..count];
        }
    }

    private string? EffectiveAvatar
    {
        get
        {
            if (!string.IsNullOrEmpty(Avatar))
            {
                return Avatar;
            }
            if (Placement == XBubblePlacement.Start)
            {
                return ResolveAmbientXContext()?.DefaultBubbleAvatar;
            }
            return null;
        }
    }

    private bool ShowAvatar => HasSlot("avatar") || !string.IsNullOrEmpty(EffectiveAvatar);

    private bool IsUserSurface => Role == XMessageRole.User || (!Role.HasValue && Placement == XBubblePlacement.End);
    private bool IsSystemSurface => Role == XMessageRole.System;
    private bool IsAssistantSurface => !IsUserSurface && !IsSystemSurface;

    private string PlacementName => Placement == XBubblePlacement.End ? "end" : "start";

    private string VariantName => Variant switch
    {
        XBubbleVariant.Outlined => "outlined",
        XBubbleVariant.Shadow => "shadow",
        XBubbleVariant.Borderless => "borderless",
        _ => "filled"
    };

    private string ShapeName => Shape switch
    {
        XBubbleShape.Round => "round",
        XBubbleShape.Corner => "corner",
        _ => "default"
    };

    private string RoleName => (Role ?? (Placement == XBubblePlacement.End ? XMessageRole.User : XMessageRole.Assistant)) switch
    {
        XMessageRole.System => "system",
        XMessageRole.User => "user",
        XMessageRole.Tool => "tool",
        _ => "assistant"
    };

    /// <summary>
    /// Advances progressive <see cref="Typing"/> reveal by <paramref name="step"/> characters (default <see cref="TypingStep"/>).
    /// Returns <see langword="true"/> if additional characters were revealed.
    /// </summary>
    public bool AdvanceTyping(int? step = null)
    {
        var full = Content ?? string.Empty;
        if (!Typing)
        {
            return false;
        }

        var current = _revealedLength.Peek();
        if (current >= full.Length)
        {
            StopTypingTimer();
            if (!_typingCompletedNotified)
            {
                _typingCompletedNotified = true;
                OnTypingComplete?.Invoke();
            }
            return false;
        }

        var delta = Math.Max(1, step ?? TypingStep);
        var next = Math.Min(full.Length, current + delta);
        if (next > 0 && next < full.Length && char.IsHighSurrogate(full[next - 1]) && char.IsLowSurrogate(full[next]))
        {
            next++;
        }
        _revealedLength.Value = next;

        if (next >= full.Length)
        {
            StopTypingTimer();
            if (!_typingCompletedNotified)
            {
                _typingCompletedNotified = true;
                OnTypingComplete?.Invoke();
            }
        }

        return true;
    }

    /// <summary>Immediately reveals the full <see cref="Content"/> and stops any active typing timer.</summary>
    public void CompleteTyping()
    {
        var full = Content ?? string.Empty;
        StopTypingTimer();
        if (_revealedLength.Peek() < full.Length)
        {
            _revealedLength.Value = full.Length;
        }
        if (Typing && !_typingCompletedNotified)
        {
            _typingCompletedNotified = true;
            OnTypingComplete?.Invoke();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _scheduler = ReactiveScheduler.Current;
        var full = Content ?? string.Empty;
        _lastTrackedContent = full;
        _revealedLength.Value = Typing ? 0 : full.Length;
        _typingCompletedNotified = !Typing || full.Length == 0;
        _revealedLength.Attach(ref disposables, _scheduler);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var full = Content ?? string.Empty;
            var typingEnabled = Typing;
            var interval = TypingIntervalMs;

            if (!typingEnabled)
            {
                StopTypingTimer();
                _lastTrackedContent = full;
                if (_revealedLength.Peek() != full.Length)
                {
                    _revealedLength.Value = full.Length;
                }
                return;
            }

            if (!full.StartsWith(_lastTrackedContent, StringComparison.Ordinal))
            {
                _revealedLength.Value = 0;
                _typingCompletedNotified = false;
            }
            else if (full.Length > _lastTrackedContent.Length)
            {
                _typingCompletedNotified = false;
            }
            _lastTrackedContent = full;

            if (_revealedLength.Peek() < full.Length && TimeProvider is not null && interval > 0)
            {
                EnsureTypingTimer(interval);
            }
            else if (_revealedLength.Peek() >= full.Length)
            {
                StopTypingTimer();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: !string.IsNullOrEmpty(Header) ? Header : RoleName,
                value: DisplayedContent);
        }, scheduler));

        disposables.Add(new ActionDisposable(StopTypingTimer));
        BindXThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = ResolveXToken(in theme, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void OnUnmounting()
    {
        StopTypingTimer();
        BodyNode = NodeId.None;
        TextNode = NodeId.None;
        base.OnUnmounting();
    }

    private void EnsureTypingTimer(int intervalMs)
    {
        if (_typingTimer is not null || TimeProvider is null)
        {
            return;
        }
        var period = TimeSpan.FromMilliseconds(Math.Max(1, intervalMs));
        _typingTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var self = (XBubble)state!;
                var sched = self._scheduler;
                if (sched is null || sched.CheckAccess())
                {
                    _ = self.AdvanceTyping();
                }
                else
                {
                    sched.PostToFrame(() => _ = self.AdvanceTyping());
                }
            },
            this,
            period,
            period);
    }

    private void StopTypingTimer()
    {
        var timer = Interlocked.Exchange(ref _typingTimer, null);
        timer?.Dispose();
    }
}
