using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Hierarchical option node for <see cref="ArcCascader"/>.</summary>
public sealed record ArcCascaderNode(
    string Value,
    string Label,
    IReadOnlyList<ArcCascaderNode>? Children = null,
    bool Disabled = false);

/// <summary>
/// Multi-level hierarchical cascading picker (<c>ArcCascader.wowui</c> + <c>ArcCascader.wowui.cs</c>)
/// rendering side-by-side cascading option columns and formatting selected paths with <see cref="Separator"/>.
/// </summary>
public partial class ArcCascader
{
    internal sealed record CascaderItemEntry(ArcCascaderNode Node, bool IsActive, bool HasChildren);
    internal sealed record CascaderColumnEntry(int Level, IReadOnlyList<CascaderItemEntry> Items);

    private readonly ArcScopedState<IReadOnlyList<string>> _expandedPath = new([]);
    private readonly ArcPopupPortalHost _popupHost = new("ArcCascaderPopup")
    {
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        EstimatedWidth = 300f,
        EstimatedHeight = 220f
    };
    private NodeId _popupNode = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Preferred anchor placement for the cascader popup (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Placeholder text displayed when no path is selected.</summary>
    public string Placeholder { get; set; } = "Select path...";

    /// <summary>When true, displays a clear button on the trigger when a path is selected.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>When true, clicking any intermediate parent node also commits the selection immediately.</summary>
    public bool ChangeOnSelect { get; set; }

    /// <summary>Callback invoked when the cascading popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Trigger node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>True when a non-empty path is selected.</summary>
    public bool HasSelection => SelectedPath is { Count: > 0 };

    /// <summary>Formatted selected label path joined by <see cref="Separator"/>, or <see cref="Placeholder"/>.</summary>
    public string DisplayText
    {
        get
        {
            var path = SelectedPath;
            if (path is null || path.Count == 0) return Placeholder;
            var labels = ResolveLabels(Options, path);
            return string.Join(Separator ?? " / ", labels);
        }
    }

    internal IReadOnlyList<CascaderColumnEntry> ActiveColumns
    {
        get
        {
            var rootOptions = Options;
            if (rootOptions is null || rootOptions.Count == 0) return [];

            var activePath = _expandedPath.Value.Count > 0 ? _expandedPath.Value : (SelectedPath ?? []);
            var columns = new List<CascaderColumnEntry>();
            var currentList = rootOptions;
            var level = 0;

            while (currentList is { Count: > 0 })
            {
                var selectedAtLevel = level < activePath.Count ? activePath[level] : null;
                var items = new CascaderItemEntry[currentList.Count];
                IReadOnlyList<ArcCascaderNode>? nextChildren = null;

                for (var i = 0; i < currentList.Count; i++)
                {
                    var node = currentList[i];
                    var isActive = selectedAtLevel is not null && string.Equals(node.Value, selectedAtLevel, StringComparison.Ordinal);
                    var hasChildren = node.Children is { Count: > 0 };
                    items[i] = new CascaderItemEntry(node, isActive, hasChildren);
                    if (isActive && hasChildren)
                    {
                        nextChildren = node.Children;
                    }
                }

                columns.Add(new CascaderColumnEntry(level, items));
                currentList = nextChildren;
                level++;
            }

            return columns;
        }
    }

    /// <summary>Programmatically selects <paramref name="path"/> and notifies <see cref="OnChange"/>.</summary>
    public void SelectPath(IReadOnlyList<string> path)
    {
        if (Disabled) return;
        var next = path ?? [];
        _expandedPath.Value = next;
        SelectedPath = next;
        Open = false;
        OnOpenChange?.Invoke(false);
        OnChange?.Invoke(next);
    }

    /// <summary>Clears the active selection path.</summary>
    public void Clear()
    {
        if (Disabled) return;
        _expandedPath.Value = [];
        SelectedPath = [];
        OnChange?.Invoke([]);
    }

    /// <summary>Toggles the cascading popup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled) return;
        var next = !Open;
        if (next)
        {
            _expandedPath.Value = SelectedPath ?? [];
        }
        Open = next;
        OnOpenChange?.Invoke(next);
    }

    private void HandleNodeClick(int level, ArcCascaderNode node)
    {
        if (Disabled || node.Disabled) return;
        var current = _expandedPath.Peek();
        var nextPath = new List<string>(level + 1);
        for (var i = 0; i < level && i < current.Count; i++)
        {
            nextPath.Add(current[i]);
        }
        nextPath.Add(node.Value);
        _expandedPath.Value = nextPath;

        var isLeaf = node.Children is null || node.Children.Count == 0;
        if (isLeaf || ChangeOnSelect)
        {
            SelectedPath = nextPath;
            OnChange?.Invoke(nextPath);
            if (isLeaf)
            {
                Open = false;
                OnOpenChange?.Invoke(false);
            }
        }
    }

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled) return;
        evt.StopPropagation();
        ToggleOpen();
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && Open)
        {
            Open = false;
            OnOpenChange?.Invoke(false);
            evt.PreventDefault();
        }
    }

    private static List<string> ResolveLabels(IReadOnlyList<ArcCascaderNode>? roots, IReadOnlyList<string> path)
    {
        var labels = new List<string>(path.Count);
        var current = roots;
        for (var i = 0; i < path.Count; i++)
        {
            var key = path[i];
            ArcCascaderNode? matched = null;
            if (current is not null)
            {
                for (var j = 0; j < current.Count; j++)
                {
                    if (string.Equals(current[j].Value, key, StringComparison.Ordinal))
                    {
                        matched = current[j];
                        break;
                    }
                }
            }
            labels.Add(matched is not null ? matched.Label : key);
            current = matched?.Children;
        }
        return labels;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _expandedPath.Value = SelectedPath ?? [];
        _expandedPath.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => Open,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => TriggerNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: (a, popup) =>
            {
                var theme = CurrentTheme;
                var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
                var token = ArcSelectToken.FromGlobal(in globalToken);
                ApplyExtendedLayoutTree(a, popup, in token);
                StyleResolver.ResolveTree(a, popup);
            },
            onDismissed: () =>
            {
                if (Open)
                {
                    Open = false;
                    OnOpenChange?.Invoke(false);
                }
            },
            isBlocked: () => Disabled || AmbientDisabled);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: Placeholder,
                value: HasSelection ? DisplayText : string.Empty,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }
}
