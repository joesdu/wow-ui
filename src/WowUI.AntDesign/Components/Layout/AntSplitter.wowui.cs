using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Splitter (<c>AntSplitter.wowui</c> + <c>AntSplitter.wowui.cs</c>)
/// providing horizontal or vertical draggable resizable split panes with min/max clamping and collapsible toggles.
/// </summary>
public partial class AntSplitter
{
    private readonly List<AntSplitterPanel> _panels = [];
    private readonly List<NodeId> _barNodes = [];
    private float[] _sizes = [];
    private float[] _savedBeforeCollapse = [];
    private int _capturedPointerId = -1;
    private float _dragStartCoord;
    private float _dragStartA;
    private float _dragStartB;

    /// <summary>Root container node of the splitter.</summary>
    public NodeId ContainerNode { get; private set; } = NodeId.None;

    /// <summary>Ordered list of panels managed by this splitter (populate before mounting).</summary>
    public IList<AntSplitterPanel> Panels => _panels;

    /// <summary>Current computed logical sizes (in px) of all panels.</summary>
    public IReadOnlyList<float> PanelSizes => _sizes;

    /// <summary>Index of the split bar currently being dragged, or <c>-1</c> when idle.</summary>
    public int ActiveDragBarIndex { get; private set; } = -1;

    /// <summary>Begins dragging the split bar between panel <paramref name="barIndex"/> and <paramref name="barIndex"/> + 1.</summary>
    public bool BeginDrag(int barIndex, float pointerCoord)
    {
        if (barIndex < 0 || barIndex >= _panels.Count - 1) return false;
        if (!_panels[barIndex].Resizable || !_panels[barIndex + 1].Resizable) return false;

        ActiveDragBarIndex = barIndex;
        _dragStartCoord = pointerCoord;
        _dragStartA = _sizes[barIndex];
        _dragStartB = _sizes[barIndex + 1];
        OnResizeStart?.Invoke((float[])_sizes.Clone());
        return true;
    }

    /// <summary>Updates the active drag operation to <paramref name="pointerCoord"/>, clamping both panes to Min/Max.</summary>
    public void UpdateDrag(float pointerCoord)
    {
        if (ActiveDragBarIndex < 0 || ActiveDragBarIndex >= _panels.Count - 1) return;

        var delta = pointerCoord - _dragStartCoord;
        var a = _panels[ActiveDragBarIndex];
        var b = _panels[ActiveDragBarIndex + 1];
        var total = _dragStartA + _dragStartB;

        var minA = MathF.Max(0f, a.Min);
        var maxA = MathF.Min(total - MathF.Max(0f, b.Min), a.Max);
        var minB = MathF.Max(0f, b.Min);
        var maxB = MathF.Min(total - minA, b.Max);

        // Enforce both pane A [minA, maxA] and pane B [minB, maxB] (i.e. nextA >= total - maxB)
        var effectiveMinA = MathF.Max(minA, total - maxB);
        var effectiveMaxA = MathF.Max(effectiveMinA, MathF.Min(maxA, total - minB));
        var nextA = Math.Clamp(_dragStartA + delta, effectiveMinA, effectiveMaxA);
        var nextB = MathF.Max(0f, total - nextA);

        _sizes[ActiveDragBarIndex] = nextA;
        _sizes[ActiveDragBarIndex + 1] = nextB;

        if (!Lazy)
        {
            ApplyPanelSizesToArena();
        }
        OnResize?.Invoke((float[])_sizes.Clone());
    }

    /// <summary>Ends the active drag operation and commits final pane sizes.</summary>
    public void EndDrag()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !ContainerNode.IsNone && arena.IsAlive(ContainerNode))
        {
            arena.ReleasePointerCapture(ContainerNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        if (ActiveDragBarIndex < 0) return;
        ActiveDragBarIndex = -1;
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
        _barNodes.Clear();

        var mountedFromSlot = false;
        if (_panels.Count == 0 && HasSlot())
        {
            mountedFromSlot = true;
            void OnSlotComponentMounted(NodeArena _, WowComponent comp)
            {
                if (comp is AntSplitterPanel panel &&
                    !panel.RootNode.IsNone &&
                    arena.GetTopology(panel.RootNode).Parent == rootNode)
                {
                    _panels.Add(panel);
                }
            }

            arena.ComponentMounted += OnSlotComponentMounted;
            try
            {
                var slotCtx = ctx.ForChildContainer();
                MountSlot(ref slotCtx, rootNode, ref disposables);
            }
            finally
            {
                arena.ComponentMounted -= OnSlotComponentMounted;
            }
            InitializePanelSizes();
            // Slot panels belong to this mount only: drop them on unmount so a remount renders the slot again
            // instead of re-adopting panels that were already disposed.
            disposables.Add(new ActionDisposable(() =>
            {
                _panels.Clear();
                _barNodes.Clear();
                _sizes = [];
                _savedBeforeCollapse = [];
                ActiveDragBarIndex = -1;
            }));
        }

        for (var i = 0; i < _panels.Count; i++)
        {
            if (!mountedFromSlot)
            {
                ctx.MountChild(_panels[i], rootNode, ref disposables);
            }

            if (i < _panels.Count - 1)
            {
                var barIndex = i;
                var barNode = ctx.CreateElement(ElementTag.Div, "ant-splitter-bar");
                StyleResolver.SetNodeScope(arena, barNode, StyleKey.ScopeId);
                arena.ToggleClass(barNode, barClass, true);
                if (mountedFromSlot)
                {
                    ctx.AttachChild(rootNode, barNode, _panels[i + 1].RootNode);
                }
                else
                {
                    arena.AppendChild(rootNode, barNode);
                }
                _barNodes.Add(barNode);

                var isVertical = Layout == AntSplitterLayout.Vertical;
                StyleResolver.SetInlineStyle(
                    arena,
                    barNode,
                    isVertical ? new StyleDeclaration { Height = 6f } : new StyleDeclaration { Width = 6f });
                ref var barLayout = ref arena.GetLayoutSpec(barNode);
                barLayout.Width = isVertical ? 0f : 6f;
                barLayout.Height = isVertical ? 6f : 0f;
                barLayout.HasExplicitWidth = !isVertical;
                barLayout.HasExplicitHeight = isVertical;

                void OnBarDown(RoutedEvent evt)
                {
                    SyncSizesFromLayoutIfNeeded(arena);
                    var coord = Layout == AntSplitterLayout.Vertical ? evt.PointerY : evt.PointerX;
                    if (BeginDrag(barIndex, coord) && !ContainerNode.IsNone && arena.IsAlive(ContainerNode))
                    {
                        _capturedPointerId = evt.PointerId;
                        arena.SetPointerCapture(ContainerNode, evt.PointerId);
                    }
                }

                arena.AddEventListener(barNode, EventKind.PointerDown, OnBarDown);
                disposables.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(barNode))
                    {
                        arena.RemoveEventListener(barNode, EventKind.PointerDown, OnBarDown);
                    }
                }));

                void AddCollapseButton(ref ComponentMountContext cRef, ref DisposableBag dRef, int targetIdx, string glyph)
                {
                    var btnNode = cRef.CreateElement(ElementTag.Button, $"ant-splitter-collapse-btn-{targetIdx}");
                    StyleResolver.SetNodeScope(arena, btnNode, StyleKey.ScopeId);
                    arena.ToggleClass(btnNode, collapseBtnClass, true);
                    arena.SetText(btnNode, glyph);
                    arena.AppendChild(barNode, btnNode);

                    void OnBtnDown(RoutedEvent evt) => evt.StopPropagation();
                    void OnToggle(RoutedEvent evt)
                    {
                        evt.StopPropagation();
                        ToggleCollapse(targetIdx);
                    }
                    arena.AddEventListener(btnNode, EventKind.PointerDown, OnBtnDown);
                    arena.AddEventListener(btnNode, EventKind.Click, OnToggle);
                    dRef.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(btnNode))
                        {
                            arena.RemoveEventListener(btnNode, EventKind.PointerDown, OnBtnDown);
                            arena.RemoveEventListener(btnNode, EventKind.Click, OnToggle);
                        }
                    }));
                }

                if (_panels[barIndex].Collapsible)
                {
                    AddCollapseButton(ref ctx, ref disposables, barIndex, isVertical ? "▲" : "‹");
                }
                if (_panels[barIndex + 1].Collapsible)
                {
                    AddCollapseButton(ref ctx, ref disposables, barIndex + 1, isVertical ? "▼" : "›");
                }
            }
        }

        if (!ContainerNode.IsNone && arena.IsAlive(ContainerNode))
        {
            var container = ContainerNode;
            void OnLostCapture(RoutedEvent _) => EndDrag();
            arena.AddEventListener(container, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(container)) arena.RemoveEventListener(container, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        ApplyPanelSizesToArena();
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void SyncSizesFromLayoutIfNeeded(NodeArena arena)
    {
        if (ContainerNode.IsNone || !arena.IsAlive(ContainerNode) || _panels.Count == 0) return;
        var isVertical = Layout == AntSplitterLayout.Vertical;
        var measuredTotal = isVertical
            ? arena.GetBoxModel(ContainerNode).ContentBox.Height
            : arena.GetBoxModel(ContainerNode).ContentBox.Width;
        if (measuredTotal <= 1f) return;

        var barTotal = 0f;
        for (var i = 0; i < _barNodes.Count; i++)
        {
            var bn = _barNodes[i];
            if (!bn.IsNone && arena.IsAlive(bn))
            {
                ref var barBox = ref arena.GetBoxModel(bn);
                var extent = isVertical
                    ? barBox.BorderBox.Height + barBox.Margin.Vertical
                    : barBox.BorderBox.Width + barBox.Margin.Horizontal;
                barTotal += extent > 0f ? extent : 6f;
            }
            else
            {
                barTotal += 6f;
            }
        }
        if (_barNodes.Count == 0)
        {
            barTotal = MathF.Max(0, _panels.Count - 1) * 6f;
        }
        var available = measuredTotal - barTotal;
        if (available <= 1f) return;

        var currentSum = 0f;
        for (var i = 0; i < _sizes.Length; i++) currentSum += _sizes[i];
        if (currentSum > 1f && MathF.Abs(currentSum - available) > 2f)
        {
            var scale = available / currentSum;
            for (var i = 0; i < _sizes.Length; i++)
            {
                _sizes[i] = Math.Clamp(_sizes[i] * scale, MathF.Max(0f, _panels[i].Min), _panels[i].Max);
            }
        }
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
            StyleResolver.SetInlineStyle(
                arena,
                node,
                isVertical ? new StyleDeclaration { Height = _sizes[i] } : new StyleDeclaration { Width = _sizes[i] });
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
        if (ActiveDragBarIndex < 0) return;
        var coord = Layout == AntSplitterLayout.Vertical ? evt.PointerY : evt.PointerX;
        UpdateDrag(coord);
    }

    private void HandlePointerUp(RoutedEvent evt) => EndDrag();
}
