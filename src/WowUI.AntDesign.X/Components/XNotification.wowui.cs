using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X AI status notification banner/host (<c>XNotification.wowui</c> + <c>XNotification.wowui.cs</c>)
/// supporting semantic status presets, optional <see cref="ExtraSlot"/>, and dismissible close workflow.
/// </summary>
public partial class XNotification
{
    private readonly ScopedState<bool> _closed = new(false);
    private NodeId _closeBtnNode = NodeId.None;

    /// <summary>Optional named slot rendered before the close button.</summary>
    public WowSlot? ExtraSlot
    {
        get => GetSlot("extra");
        set => SetSlot("extra", value);
    }

    /// <summary>Close button node when visible and <see cref="Closeable"/> is true.</summary>
    public NodeId CloseButtonNode => _closeBtnNode;

    /// <summary>True once the notification has been dismissed via <see cref="Close"/>.</summary>
    public bool IsClosed => _closed.Value;

    private string StatusName => Status switch
    {
        XNotificationStatus.Success => "success",
        XNotificationStatus.Warning => "warning",
        XNotificationStatus.Error => "error",
        XNotificationStatus.Loading => "loading",
        _ => "info"
    };

    private string StatusGlyph => Status switch
    {
        XNotificationStatus.Success => "v",
        XNotificationStatus.Warning => "!",
        XNotificationStatus.Error => "x",
        XNotificationStatus.Loading => "*",
        _ => "i"
    };

    /// <summary>Dismisses the notification and raises <see cref="OnClose"/> once.</summary>
    public void Close()
    {
        if (_closed.Peek())
        {
            return;
        }
        _closed.Value = true;
        OnClose?.Invoke();
    }

    /// <summary>Restores a previously dismissed notification back to visible state.</summary>
    public void Reopen()
    {
        _closed.Value = false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _closed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: !string.IsNullOrEmpty(Title) ? Title : StatusName,
                helpText: Description,
                isHidden: _closed.Value ? true : null);
        }, scheduler));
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
        _closeBtnNode = NodeId.None;
        base.OnUnmounting();
    }
}
