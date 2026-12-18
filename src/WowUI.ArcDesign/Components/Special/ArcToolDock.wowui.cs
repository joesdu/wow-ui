using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact vertical/horizontal floating tool palette (<c>ArcToolDock.wowui</c> + <c>ArcToolDock.wowui.cs</c>)
/// with frosted raised surface, active accent edge indicator, badge pills, and orientation-aware keyboard control.
/// </summary>
public partial class ArcToolDock
{
    internal readonly record struct ToolDockView(int Index, bool Active, ArcDockIconItem Item);

    /// <summary>Effective selected tool key.</summary>
    public string? EffectiveActiveToolKey
    {
        get
        {
            var tools = Tools;
            if (tools is null || tools.Count == 0) return null;
            if (!string.IsNullOrEmpty(ActiveToolKey))
            {
                for (var i = 0; i < tools.Count; i++)
                {
                    if (string.Equals(tools[i].Key, ActiveToolKey, StringComparison.Ordinal))
                    {
                        return tools[i].Key;
                    }
                }
            }
            return null;
        }
    }

    internal ToolDockView[] ToolViews
    {
        get
        {
            var tools = Tools;
            if (tools is null || tools.Count == 0) return Array.Empty<ToolDockView>();
            var active = ActiveToolKey;
            var arr = new ToolDockView[tools.Count];
            for (var i = 0; i < tools.Count; i++)
            {
                arr[i] = new ToolDockView(i, string.Equals(tools[i].Key, active, StringComparison.Ordinal), tools[i]);
            }
            return arr;
        }
    }

    /// <summary>Activates the enabled tool matching <paramref name="key"/> and invokes <see cref="OnToolSelect"/>.</summary>
    public bool SelectTool(string key)
    {
        var tools = Tools;
        if (tools is null || string.IsNullOrEmpty(key)) return false;

        for (var i = 0; i < tools.Count; i++)
        {
            if (string.Equals(tools[i].Key, key, StringComparison.Ordinal))
            {
                if (tools[i].Disabled) return false;
                ActiveToolKey = key;
                OnToolSelect?.Invoke(key);
                return true;
            }
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Tools;
            _ = ActiveToolKey;
            _ = Vertical;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Tool Dock",
            value: ActiveToolKey,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var tools = Tools;
        if (tools is null || tools.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var step = Vertical
            ? key switch { VirtualKey.Down => 1, VirtualKey.Up => -1, _ => 0 }
            : key switch { VirtualKey.Right => 1, VirtualKey.Left => -1, _ => 0 };
        if (step == 0) return;

        var cur = -1;
        for (var i = 0; i < tools.Count; i++)
        {
            if (string.Equals(tools[i].Key, ActiveToolKey, StringComparison.Ordinal))
            {
                cur = i;
                break;
            }
        }

        var start = cur < 0 ? (step > 0 ? 0 : tools.Count - 1) : (cur + step + tools.Count) % tools.Count;
        for (var attempt = 0; attempt < tools.Count; attempt++)
        {
            var idx = (start + attempt * step + tools.Count * 2) % tools.Count;
            if (!tools[idx].Disabled)
            {
                _ = SelectTool(tools[idx].Key);
                evt.PreventDefault();
                return;
            }
        }
    }
}
