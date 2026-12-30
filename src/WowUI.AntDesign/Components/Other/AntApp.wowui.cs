using System.Runtime.CompilerServices;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Semantic icon type for contextual <see cref="AntAppModalApi"/> confirmation dialogs.</summary>
public enum AntModalDialogType : byte
{
    Confirm = 0,
    Info = 1,
    Success = 2,
    Warning = 3,
    Error = 4
}

/// <summary>Configuration options for <see cref="AntAppModalApi.Confirm"/> / <c>Info</c> / <c>Success</c> / <c>Warning</c> / <c>Error</c>.</summary>
public sealed class AntModalDialogOptions
{
    public string Title { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public string? OkText { get; init; }
    public string? CancelText { get; init; }
    public bool ShowCancel { get; init; } = true;
    public bool Closable { get; init; }
    public bool MaskClosable { get; init; }
    public float Width { get; init; } = 416f;
    public Action? OnOk { get; init; }
    public Action? OnCancel { get; init; }
}

/// <summary>Handle returned by <see cref="AntAppModalApi"/> allowing programmatic dismissal or inspection.</summary>
public sealed class AntModalDialogHandle : IDisposable
{
    private readonly Action _close;
    private bool _closed;

    internal AntModalDialogHandle(AntModal modal, Action close)
    {
        Modal = modal;
        _close = close;
    }

    /// <summary>Underlying mounted <see cref="AntModal"/> instance.</summary>
    public AntModal Modal { get; }

    /// <summary>True while this dialog remains open.</summary>
    public bool IsOpen => !_closed && Modal.Open;

    /// <summary>Closes and disposes this dialog.</summary>
    public void Destroy()
    {
        if (_closed) return;
        _closed = true;
        _close();
    }

    public void Dispose() => Destroy();
}

/// <summary>
/// Contextual imperative Modal API exposed by <see cref="AntAppContext.Modal"/> (Ant Design v5 <c>App.useApp().modal</c>).
/// </summary>
public sealed class AntAppModalApi
{
    private readonly AntApp _owner;

    internal AntAppModalApi(AntApp owner) => _owner = owner;

    public AntModalDialogHandle Confirm(AntModalDialogOptions options) => _owner.ShowDialog(AntModalDialogType.Confirm, options);
    public AntModalDialogHandle Info(AntModalDialogOptions options) => _owner.ShowDialog(AntModalDialogType.Info, options);
    public AntModalDialogHandle Success(AntModalDialogOptions options) => _owner.ShowDialog(AntModalDialogType.Success, options);
    public AntModalDialogHandle Warning(AntModalDialogOptions options) => _owner.ShowDialog(AntModalDialogType.Warning, options);
    public AntModalDialogHandle Error(AntModalDialogOptions options) => _owner.ShowDialog(AntModalDialogType.Error, options);

    public AntModalDialogHandle Confirm(string title, string content, Action? onOk = null, Action? onCancel = null)
        => Confirm(new AntModalDialogOptions { Title = title, Content = content, ShowCancel = true, OnOk = onOk, OnCancel = onCancel });

    public AntModalDialogHandle Info(string title, string content, Action? onOk = null)
        => Info(new AntModalDialogOptions { Title = title, Content = content, ShowCancel = false, OnOk = onOk });

    public AntModalDialogHandle Success(string title, string content, Action? onOk = null)
        => Success(new AntModalDialogOptions { Title = title, Content = content, ShowCancel = false, OnOk = onOk });

    public AntModalDialogHandle Warning(string title, string content, Action? onOk = null)
        => Warning(new AntModalDialogOptions { Title = title, Content = content, ShowCancel = false, OnOk = onOk });

    public AntModalDialogHandle Error(string title, string content, Action? onOk = null)
        => Error(new AntModalDialogOptions { Title = title, Content = content, ShowCancel = false, OnOk = onOk });
}

/// <summary>
/// Contextual imperative feedback bundle provided by <see cref="AntApp"/> (<c>AntAppContext.UseApp(arena)</c>),
/// equivalent to Ant Design v5 <c>const { message, notification, modal } = App.useApp()</c>.
/// </summary>
public sealed class AntAppContext
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<AntAppContext>> ArenaStacks = [];

    public AntMessage Message { get; }
    public AntNotification Notification { get; }
    public AntAppModalApi Modal { get; }
    public PortalOverlayManager Overlays { get; }

    internal AntAppContext(
        AntMessage message,
        AntNotification notification,
        AntAppModalApi modal,
        PortalOverlayManager overlays)
    {
        Message = message;
        Notification = notification;
        Modal = modal;
        Overlays = overlays;
    }

    /// <summary>Retrieves the active <see cref="AntAppContext"/> mounted in <paramref name="arena"/>, or throws if none is mounted.</summary>
    public static AntAppContext UseApp(NodeArena arena)
        => TryUseApp(arena) ?? throw new InvalidOperationException("No AntApp component is currently mounted in the supplied NodeArena.");

    /// <summary>Retrieves the active <see cref="AntAppContext"/> mounted in <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static AntAppContext? TryUseApp(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return ArenaStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    internal static IDisposable Push(NodeArena arena, AntAppContext context)
    {
        var stack = ArenaStacks.GetValue(arena, static _ => new Stack<AntAppContext>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<AntAppContext>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, context)) temp.Add(item);
                }
                for (var i = temp.Count - 1; i >= 0; i--) stack.Push(temp[i]);
            }
        });
    }
}

/// <summary>
/// Ant Design v5 <c>&lt;App&gt;</c> wrapper component (<c>AntApp.wowui</c> + <c>AntApp.wowui.cs</c>)
/// automatically mounting contextual <see cref="AntMessageHost"/>, <see cref="AntNotificationHost"/>, and
/// imperative <see cref="AntAppModalApi"/> inheriting the active <see cref="ConfigProvider"/> theme.
/// </summary>
public partial class AntApp
{
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedOverlayRoot = NodeId.None;
    private readonly List<AntModal> _activeDialogs = [];

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; when omitted, an overlay host is created automatically.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Controllable <see cref="TimeProvider"/> forwarded to contextual Message and Notification hosts.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>The active <see cref="AntAppContext"/> (<c>Message</c>, <c>Notification</c>, <c>Modal</c>).</summary>
    public AntAppContext? Context { get; private set; }

    /// <summary>Mounted contextual <see cref="AntMessageHost"/>.</summary>
    public AntMessageHost? MessageHost { get; private set; }

    /// <summary>Mounted contextual <see cref="AntNotificationHost"/>.</summary>
    public AntNotificationHost? NotificationHost { get; private set; }

    /// <summary>Number of currently open imperative modal dialogs.</summary>
    public int ActiveDialogCount => _activeDialogs.Count;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        Config ??= AntConfigContext.TryGetCurrent(ctx.Arena)?.Provider;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;

        if (OverlayManager is not null)
        {
            _activeOverlays = OverlayManager;
        }
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays)
        {
            _activeOverlays = ambientOverlays;
        }
        else
        {
            _ownedOverlayRoot = arena.CreateNode(ElementTag.Portal, "ant-app-portal-root");
            arena.AppendChild(rootNode, _ownedOverlayRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedOverlayRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        MessageHost = new AntMessageHost
        {
            OverlayManager = _activeOverlays,
            TimeProvider = TimeProvider
        };
        ctx.MountChild(MessageHost, rootNode, ref disposables);

        NotificationHost = new AntNotificationHost
        {
            OverlayManager = _activeOverlays,
            TimeProvider = TimeProvider
        };
        ctx.MountChild(NotificationHost, rootNode, ref disposables);

        Context = new AntAppContext(
            new AntMessage(MessageHost),
            new AntNotification(NotificationHost),
            new AntAppModalApi(this),
            _activeOverlays);
        disposables.Add(AntAppContext.Push(arena, Context));

        disposables.Add(new ActionDisposable(() =>
        {
            for (var i = _activeDialogs.Count - 1; i >= 0; i--)
            {
                _activeDialogs[i].Open = false;
                _activeDialogs[i].Unmount(arena);
            }
            _activeDialogs.Clear();
            Context = null;
            MessageHost = null;
            NotificationHost = null;
            _activeOverlays = null;
            _ownedOverlayRoot = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    internal AntModalDialogHandle ShowDialog(AntModalDialogType dialogType, AntModalDialogOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!IsMountedAlive || MountedArena is not { } arena || _activeOverlays is null)
        {
            throw new InvalidOperationException("AntApp must be mounted before opening modal dialogs.");
        }

        var locale = AntConfigContext.GetLocale(arena);
        var modal = new AntModal
        {
            OverlayManager = _activeOverlays,
            Title = options.Title,
            OkText = options.OkText ?? locale.OkText,
            CancelText = options.CancelText ?? locale.CancelText,
            ShowCancel = options.ShowCancel,
            Closable = options.Closable,
            MaskClosable = options.MaskClosable,
            Width = options.Width,
            DefaultSlot = (ref ComponentMountContext c, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                var row = c.CreateElement(ElementTag.Div, "ant-modal-confirm-body");
                c.AttachChild(parent, row, before);
                var iconName = dialogType switch
                {
                    AntModalDialogType.Info => AntIconName.InfoCircleFilled,
                    AntModalDialogType.Success => AntIconName.CheckCircleFilled,
                    AntModalDialogType.Warning => AntIconName.ExclamationCircleFilled,
                    AntModalDialogType.Error => AntIconName.CloseCircleFilled,
                    _ => AntIconName.ExclamationCircleFilled
                };
                var iconColor = dialogType switch
                {
                    AntModalDialogType.Info => CurrentTheme.Alias.ColorInfo,
                    AntModalDialogType.Success => CurrentTheme.Alias.ColorSuccess,
                    AntModalDialogType.Error => CurrentTheme.Alias.ColorError,
                    _ => CurrentTheme.Alias.ColorWarning
                };
                var icon = new AntIcon { Name = iconName, Size = 20f, Color = iconColor };
                c.MountChild(icon, row, ref d);
                _ = c.CreateText(row, options.Content, "ant-modal-confirm-text");
            }
        };

        void CloseModal()
        {
            if (_activeDialogs.Remove(modal))
            {
                modal.Open = false;
                if (!modal.RootNode.IsNone && arena.IsAlive(modal.RootNode))
                {
                    modal.Unmount(arena);
                }
            }
        }

        modal.OnOk = () =>
        {
            options.OnOk?.Invoke();
            CloseModal();
        };
        modal.OnCancel = () =>
        {
            options.OnCancel?.Invoke();
            CloseModal();
        };

        modal.Mount(arena, RootNode);
        _activeDialogs.Add(modal);

        var cache = ResolveStyleCache();
        var theme = CurrentTheme;
        modal.ApplyTheme(arena, in theme, cache);
        modal.Open = true;

        return new AntModalDialogHandle(modal, CloseModal);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);

        for (var i = 0; i < _activeDialogs.Count; i++)
        {
            _activeDialogs[i].ApplyTheme(arena, in theme, cache);
        }
    }
}
