using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.Search (<c>AntInputSearch.wowui</c> + <c>AntInputSearch.wowui.cs</c>).</summary>
public partial class AntInputSearch
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private NodeId _inputNode = NodeId.None;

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
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            SubmitSearch();
        }
        else if (key == VirtualKey.Backspace)
        {
            var cur = Query;
            if (cur.Length > 0) Query = cur[..^1];
            evt.PreventDefault();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_inputNode.IsNone)
        {
            var inputNode = _inputNode;
            var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                var display = string.IsNullOrEmpty(Query) ? (Placeholder ?? string.Empty) : Query;
                if (arena.IsAlive(inputNode)) arena.SetText(inputNode, display);
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                Query += evt.Text;
                evt.PreventDefault();
            }
            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(inputNode)) arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            }));
        }
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
