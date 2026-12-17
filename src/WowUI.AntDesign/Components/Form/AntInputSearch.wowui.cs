using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.Search (<c>AntInputSearch.wowui</c> + <c>AntInputSearch.wowui.cs</c>).</summary>
public partial class AntInputSearch
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);

    public string Query
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled) return;
            var next = value ?? string.Empty;
            if (Value is null) _uncontrolled.Value = next;
            OnChange?.Invoke(next);
        }
    }

    public void SubmitSearch()
    {
        if (Disabled || Loading) return;
        OnSearch?.Invoke(Query);
    }

    public void Clear()
    {
        Query = string.Empty;
        OnSearch?.Invoke(string.Empty);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if ((VirtualKey)evt.KeyCode == VirtualKey.Enter)
        {
            evt.PreventDefault();
            SubmitSearch();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
