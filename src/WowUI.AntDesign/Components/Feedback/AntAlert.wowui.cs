using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Semantic severity variant of <see cref="AntAlert"/>.</summary>
public enum AntAlertType : byte
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

/// <summary>Ant Design v5 Alert (<c>AntAlert.wowui</c> + <c>AntAlert.wowui.cs</c>).</summary>
public partial class AntAlert
{
    private readonly ScopedState<bool> _closed = new(false);

    /// <summary>True once the alert has been closed.</summary>
    public bool IsClosed => _closed.Value;

    private AntAlertType EffectiveType => Banner && Type == AntAlertType.Info ? AntAlertType.Warning : Type;
    private bool EffectiveShowIcon => ShowIcon || Banner;

    private AntIconName EffectiveIcon
    {
        get
        {
            if (Icon.HasValue) return Icon.Value;
            return EffectiveType switch
            {
                AntAlertType.Success => AntIconName.CheckCircleFilled,
                AntAlertType.Warning => AntIconName.ExclamationCircleFilled,
                AntAlertType.Error => AntIconName.CloseCircleFilled,
                _ => AntIconName.InfoCircleFilled
            };
        }
    }

    /// <summary>Closes the alert programmatically and raises <see cref="OnClose"/> / <see cref="AfterClose"/>.</summary>
    public void Close()
    {
        if (_closed.Peek()) return;
        OnClose?.Invoke();
        _closed.Value = true;
        AfterClose?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _closed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: !string.IsNullOrEmpty(Message) ? Message : EffectiveType.ToString(),
                helpText: Description,
                isHidden: _closed.Value ? true : null);
        }, scheduler));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = AlertToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleClose() => Close();
}
