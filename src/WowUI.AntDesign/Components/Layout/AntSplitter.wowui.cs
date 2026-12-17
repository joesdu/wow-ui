using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Splitter (<c>AntSplitter.wowui</c> + <c>AntSplitter.wowui.cs</c>)
/// providing horizontal or vertical draggable resizable split panes with min/max clamping and collapsible toggles.
/// </summary>
public partial class AntSplitter
{
    private NodeId _containerNode = NodeId.None;
    private readonly List<AntSplitterPanel> _panels = new();
    private float[] _sizes = Array.Empty<float>();
    private float[] _savedBeforeCollapse = Array.Empty<float>();
    private int _draggingBarIndex = -1;
    private float _dragStartCoord;
    private float _dragStartA;
    private float _dragStartB;

    /// <summary>Root container node of the splitter.</summary>
    public NodeId ContainerNode => _containerNode;

    /// <summary>Ordered list of panels managed by this splitter (populate before mounting).</summary>
    public IList<AntSplitterPanel> Panels => _panels;

    /// <summary>Current computed logical sizes (in px) of all panels.</summary>
    public IReadOnlyList<float> PanelSizes => _sizes;

    /// <summary>Index of the split bar currently being dragged, or <c>-1</c> when idle.</summary>
    public int ActiveDragBarIndex => _draggingBarIndex;

    /// <summary>Begins dragging the split bar between panel <paramref name="barIndex"/> and <paramref name="barIndex"/> + 1.</summary>
    public bool BeginDrag(int barIndex, float pointerCoord)
    {
        if (barIndex < 0 || barIndex >= _panels.Count - 1) return false;
        if (!_panels[barIndex].Resizable || !_panels[barIndex + 1].Resizable) return false;

        _draggingBarIndex = barIndex;
        _dragStartCoord = pointerCoord;
        _dragStartA = _sizes[barIndex];
        _dragStartB = _sizes[barIndex + 1];
        OnResizeStart?.Invoke((float[])_sizes.Clone());
        return true;
    }

    /// <summary>Updates the active drag operation to <paramref name="pointerCoord"/>, clamping both panes to Min/Max.</summary>
    public void UpdateDrag(float pointerCoord)
    {
        if (_draggingBarIndex < 0 || _draggingBarIndex >= _panels.Count - 1) return;

        var delta = pointerCoord - _dragStartCoord;
        var a = _panels[_draggingBarIndex];
        var b = _panels[_draggingBarIndex + 1];
        var total = _dragStartA + _dragStartB;

        var minA = MathF.Max(0f, a.Min);
        var maxA = MathF.Min(total - MathF.Max(0f, b.Min), a.Max);
        var minB = MathF.Max(0f, b.Min);
        var maxB = MathF.Min(total - minA, b.Max);

        var nextA = Math.Clamp(_dragStartA + delta, minA, MathF.Max(minA, maxA));
        var nextB = Math.Clamp(total - nextA, minB, MathF.Max(minB, maxB));
        nextA = total - nextB;

        _sizes[_draggingBarIndex] = nextA;
        _sizes[_draggingBarIndex + 1] = nextB;

        if (!Lazy)
        {
            ApplyPanelSizesToArena();
        }
        OnResize?.Invoke((float[])_sizes.Clone());
    }

    /// <summary>Ends the active drag operation and commits final pane sizes.</summary>
    public void EndDrag()
    {
        if (_draggingBarIndex < 0) return;
        _draggingBarIndex = -1;
        ApplyPanelSizesToArena();
        OnResizeEnd?.Invoke((float[])_sizes.Clone());
    }

    /// <summary>Toggles collapse/expand on panel <paramref name="panelIndex"/> transferring its space to its neighbor.</summary>
    public void ToggleCollapse(int panelIndex)
    {
        if (panelIndex < 0 || panelIndex >= _panels.Count || _panels.Count < 2) return;
        if (!_panels[panelIndex].Collapsible) return;

        var neighborIndex = panelIndex + 1 < _panels.Count ? panelIndex + 1 : panelIndex - 1;
        if (_sizes[panelIndex] > 0.5f)
        {
            _savedBeforeCollapse[panelIndex] = _sizes[panelIndex];
            _sizes[neighborIndex] += _sizes[panelIndex];
            _sizes[panelIndex] = 0f;
        }
        else
        {
            var restore = _savedBeforeCollapse[panelIndex] > 0f
                ? MathF.Min(_savedBeforeCollapse[panelIndex], _sizes[neighborIndex])
                : _sizes[neighborIndex] * 0.5f;
            _sizes[panelIndex] = restore;
            _sizes[neighborIndex] = MathF.Max(0f, _sizes[neighborIndex] - restore);
        }

        ApplyPanelSizesToArena();
        OnResize?.Invoke((float[])_sizes.Clone());
        OnResizeEnd?.Invoke((float[])_sizes.Clone());
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        InitializePanelSizes();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var barClass = CssAtomRegistry.Intern("ant-splitter-bar");
        var collapseBtnClass = CssAtomRegistry.Intern("ant-splitter-collapse-btn");

        for (var i = 0; i < _panels.Count; i++)
        {
            ctx.MountChild(_panels[i], rootNode, ref disposables);

            if (i < _panels.Count - 1)
            {
                var barIndex = i;
                var barNode = ctx.CreateElement(ElementTag.Div, "ant-splitter-bar");
                StyleResolver.SetNodeScope(arena, barNode, StyleKey.ScopeId);
                arena.ToggleClass(barNode, barClass, true);
                arena.AppendChild(rootNode, barNode);

                var isVertical = Layout == AntSplitterLayout.Vertical;
                ref var barLayout = ref arena.GetLayoutSpec(barNode);
                barLayout.Width = isVertical ? 0f : 6f;
                barLayout.Height = isVertical ? 6f : 0f;
                barLayout.HasExplicitWidth = !isVertical;
                barLayout.HasExplicitHeight = isVertical;

                void OnBarDown(RoutedEvent evt)
                {
                    var coord = Layout == AntSplitterLayout.Vertical ? evt.PointerY : evt.PointerX;
                    BeginDrag(barIndex, coord);
                }

                arena.AddEventListener(barNode, EventKind.PointerDown, OnBarDown);
                disposables.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(barNode))
                    {
                        arena.RemoveEventListener(barNode, EventKind.PointerDown, OnBarDown);
                    }
                }));

                if (_panels[barIndex].Collapsible || _panels[barIndex + 1].Collapsible)
                {
                    var targetIdx = _panels[barIndex].Collapsible ? barIndex : barIndex + 1;
                    var btnNode = ctx.CreateElement(ElementTag.Button, "ant-splitter-collapse-btn");
                    StyleResolver.SetNodeScope(arena, btnNode, StyleKey.ScopeId);
                    arena.ToggleClass(btnNode, collapseBtnClass, true);
                    arena.AppendChild(barNode, btnNode);
                    void OnToggle(RoutedEvent evt)
                    {
                        evt.StopPropagation();
                        ToggleCollapse(targetIdx);
                    }
                    arena.AddEventListener(btnNode, EventKind.Click, OnToggle);
                    disposables.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(btnNode))
                        {
                            arena.RemoveEventListener(btnNode, EventKind.Click, OnToggle);
                        }
                    }));
                }
            }
        }

        ApplyPanelSizesToArena();
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = SplitterToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void InitializePanelSizes()
    {
        var count = _panels.Count;
        _sizes = new float[count];
        _savedBeforeCollapse = new float[count];
        if (count == 0) return;

        var barTotal = MathF.Max(0, count - 1) * 6f;
        var available = MathF.Max(0f, ContainerSize - barTotal);
        var assigned = 0f;
        var autoCount = 0;

        for (var i = 0; i < count; i++)
        {
            var explicitSize = _panels[i].Size ?? _panels[i].DefaultSize;
            if (explicitSize.HasValue)
            {
                _sizes[i] = Math.Clamp(explicitSize.Value, MathF.Max(0f, _panels[i].Min), _panels[i].Max);
                assigned += _sizes[i];
            }
            else
            {
                _sizes[i] = -1f;
                autoCount++;
            }
        }

        var remaining = MathF.Max(0f, available - assigned);
        var eachAuto = autoCount > 0 ? remaining / autoCount : 0f;
        for (var i = 0; i < count; i++)
        {
            if (_sizes[i] < 0f)
            {
                _sizes[i] = Math.Clamp(eachAuto, MathF.Max(0f, _panels[i].Min), _panels[i].Max);
            }
        }
    }

    private void ApplyPanelSizesToArena()
    {
        if (MountedArena is not { } arena) return;
        var isVertical = Layout == AntSplitterLayout.Vertical;
        for (var i = 0; i < _panels.Count && i < _sizes.Length; i++)
        {
            var node = _panels[i].RootNode;
            if (node.IsNone || !arena.IsAlive(node)) continue;
            ref var layout = ref arena.GetLayoutSpec(node);
            if (isVertical)
            {
                layout.Height = _sizes[i];
                layout.HasExplicitHeight = true;
                layout.HasExplicitWidth = false;
            }
            else
            {
                layout.Width = _sizes[i];
                layout.HasExplicitWidth = true;
                layout.HasExplicitHeight = false;
            }
            arena.MarkDirty(node, DirtyFlags.Layout);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (_draggingBarIndex < 0) return;
        var coord = Layout == AntSplitterLayout.Vertical ? evt.PointerY : evt.PointerX;
        UpdateDrag(coord);
    }

    private void HandlePointerUp(RoutedEvent evt) => EndDrag();
}
