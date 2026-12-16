using System.Collections.ObjectModel;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Controls;

/// <summary>
/// Captures the mounted <see cref="NodeId"/> of a declarative <see cref="UiElement"/> (equivalent to <c>ref=</c>).
/// </summary>
public sealed class NodeRef
{
    /// <summary>The mounted node handle, or <see cref="NodeId.None"/> before mounting.</summary>
    public NodeId Current { get; internal set; } = NodeId.None;
}

/// <summary>
/// Fluent builder for Layer-2 inline <see cref="StyleDeclaration"/> overrides on declarative UI elements.
/// </summary>
public readonly struct InlineStyleBuilder(StyleDeclaration declaration) : IEquatable<InlineStyleBuilder>
{
    private readonly StyleDeclaration _decl = declaration ?? throw new ArgumentNullException(nameof(declaration));

    /// <summary>Underlying <see cref="StyleDeclaration"/> mutated by this builder.</summary>
    public StyleDeclaration Declaration => _decl;

    public InlineStyleBuilder FlexRow() { _decl.IsFlexRow = true; return this; }
    public InlineStyleBuilder FlexColumn() { _decl.IsFlexRow = false; return this; }
    public InlineStyleBuilder Width(float px) { _decl.Width = px; _decl.WidthLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder Width(CssLength length) { _decl.WidthLength = length; _decl.Width = Optional<float>.None; return this; }
    public InlineStyleBuilder Height(float px) { _decl.Height = px; _decl.HeightLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder Height(CssLength length) { _decl.HeightLength = length; _decl.Height = Optional<float>.None; return this; }
    public InlineStyleBuilder Gap(float px) { _decl.Gap = px; _decl.GapLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder Gap(CssLength length) { _decl.GapLength = length; _decl.Gap = Optional<float>.None; return this; }
    public InlineStyleBuilder FlexGrow(float grow) { _decl.FlexGrow = grow; return this; }
    public InlineStyleBuilder Padding(float all) { _decl.Padding = EdgeInsets.All(all); _decl.PaddingLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(float vertical, float horizontal) { _decl.Padding = EdgeInsets.Symmetric(vertical, horizontal); _decl.PaddingLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(CssLength all) { _decl.PaddingLength = CssEdgeInsets.All(all); _decl.Padding = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(CssLength vertical, CssLength horizontal) { _decl.PaddingLength = CssEdgeInsets.Symmetric(vertical, horizontal); _decl.Padding = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(CssEdgeInsets insets) { _decl.PaddingLength = insets; _decl.Padding = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(float all) { _decl.Margin = EdgeInsets.All(all); _decl.MarginLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(float vertical, float horizontal) { _decl.Margin = EdgeInsets.Symmetric(vertical, horizontal); _decl.MarginLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(CssLength all) { _decl.MarginLength = CssEdgeInsets.All(all); _decl.Margin = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(CssLength vertical, CssLength horizontal) { _decl.MarginLength = CssEdgeInsets.Symmetric(vertical, horizontal); _decl.Margin = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(CssEdgeInsets insets) { _decl.MarginLength = insets; _decl.Margin = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Border(float width, ColorRgba color) { _decl.Border = EdgeInsets.All(width); _decl.BorderLength = Optional<CssEdgeInsets>.None; _decl.BorderColor = color; return this; }
    public InlineStyleBuilder Border(CssLength width, ColorRgba color) { _decl.BorderLength = CssEdgeInsets.All(width); _decl.Border = Optional<EdgeInsets>.None; _decl.BorderColor = color; return this; }
    public InlineStyleBuilder BorderWidth(float width) { _decl.Border = EdgeInsets.All(width); _decl.BorderLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder BorderWidth(CssLength width) { _decl.BorderLength = CssEdgeInsets.All(width); _decl.Border = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Background(ColorRgba color) { _decl.Background = color; return this; }
    public InlineStyleBuilder BorderColor(ColorRgba color) { _decl.BorderColor = color; return this; }
    public InlineStyleBuilder Color(ColorRgba color) { _decl.Color = color; return this; }
    public InlineStyleBuilder BorderRadius(float px) { _decl.BorderRadius = px; _decl.BorderRadiusLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder BorderRadius(CssLength radius) { _decl.BorderRadiusLength = radius; _decl.BorderRadius = Optional<float>.None; return this; }
    public InlineStyleBuilder FontSize(float px) { _decl.FontSize = px; _decl.FontSizeLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder FontSize(CssLength fontSize) { _decl.FontSizeLength = fontSize; _decl.FontSize = Optional<float>.None; return this; }
    public InlineStyleBuilder FontWeight(int weight) { _decl.FontWeight = weight; return this; }
    public InlineStyleBuilder LineHeight(float lineHeight) { _decl.LineHeight = lineHeight; return this; }
    public InlineStyleBuilder Opacity(float alpha) { _decl.Opacity = alpha; return this; }
    public InlineStyleBuilder Translate(float x, float y) { _decl.TranslateX = x; _decl.TranslateY = y; return this; }
    public InlineStyleBuilder BoxShadow(BoxShadowToken shadow) { _decl.BoxShadow = shadow; return this; }
    public InlineStyleBuilder BoxShadow(BoxShadowLayer layer) { _decl.BoxShadow = new BoxShadowToken(layer, LayerCount: 1); return this; }
    public InlineStyleBuilder JustifyCenter() { _decl.JustifyContent = 1; return this; }
    public InlineStyleBuilder AlignCenter() { _decl.AlignItems = 2; return this; }

    public bool Equals(InlineStyleBuilder other) => ReferenceEquals(_decl, other._decl);
    public override bool Equals(object? obj) => obj is InlineStyleBuilder other && Equals(other);
    public override int GetHashCode() => _decl.GetHashCode();
    public static bool operator ==(InlineStyleBuilder left, InlineStyleBuilder right) => left.Equals(right);
    public static bool operator !=(InlineStyleBuilder left, InlineStyleBuilder right) => !left.Equals(right);
}

internal readonly struct DeclarativeMountScope(
    WowComponent? owner,
    ushort scopeId,
    ReactiveScheduler scheduler)
{
    public WowComponent? Owner { get; } = owner;
    public ushort ScopeId { get; } = scopeId;
    public ReactiveScheduler Scheduler { get; } = scheduler;
}

/// <summary>
/// Base type for pure C# declarative UI descriptors that mount directly onto <see cref="NodeArena"/>
/// using the exact same retained-tree and reactive slot primitives as Roslyn-compiled <c>.wowui</c> components.
/// </summary>
public abstract class UiNode
{
    internal abstract NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot);

    internal static void LinkPendingSlotToNode(ref ISlotAnchor? pendingSlot, NodeId nextNode)
    {
        if (pendingSlot is null || nextNode.IsNone)
        {
            return;
        }

        SetSlotTrailingNode(pendingSlot, nextNode);
        pendingSlot = null;
    }

    internal static void LinkPendingSlotToSlot(ref ISlotAnchor? pendingSlot, ISlotAnchor nextSlot)
    {
        if (pendingSlot is not null)
        {
            SetSlotTrailingSlot(pendingSlot, nextSlot);
        }
        pendingSlot = nextSlot;
    }

    internal static void MountNodeSequence(
        List<UiNode> children,
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingSlot)
    {
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child is null)
            {
                continue;
            }
            _ = child.Mount(ref ctx, parent, insertBefore, ref disposables, in scope, ref pendingSlot);
        }
    }

    internal static WowSlot CreateSlotDelegate(UiNode? node, DeclarativeMountScope capturedScope)
    {
        return (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            if (node is null)
            {
                return;
            }
            ISlotAnchor? pending = null;
            _ = node.Mount(ref ctx, parent, insertBefore, ref disposables, in capturedScope, ref pending);
        };
    }

    internal static WowSlot CreateSlotDelegate(List<UiNode> nodes, DeclarativeMountScope capturedScope)
    {
        return (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            ISlotAnchor? pending = null;
            MountNodeSequence(nodes, ref ctx, parent, insertBefore, ref disposables, in capturedScope, ref pending);
        };
    }

    private static void SetSlotTrailingNode(ISlotAnchor slot, NodeId node)
    {
        if (slot is ISlotAnchorHost host)
        {
            host.TrailingAnchor = SlotAnchor.BeforeNode(node);
        }
    }

    private static void SetSlotTrailingSlot(ISlotAnchor slot, ISlotAnchor nextSlot)
    {
        if (slot is ISlotAnchorHost host)
        {
            host.TrailingAnchor = SlotAnchor.BeforeSlot(nextSlot);
        }
    }
}

/// <summary>
/// Declarative descriptor for a concrete retained <see cref="NodeArena"/> element (e.g. <c>div</c>, <c>text</c>, <c>button</c>, <c>input</c>).
/// </summary>
public sealed class UiElement : UiNode
{
    private static readonly char[] SpaceSeparator = [' '];

    private readonly ElementTag _tag;
    private string _debugName;
    private List<ushort>? _staticClasses;
    private List<(ushort Atom, Func<bool> Condition)>? _reactiveClasses;
    private string? _staticText;
    private bool _hasStaticText;
    private Func<string?>? _reactiveText;
    private (Func<string?> Getter, Action<string> Setter)? _twoWayText;
    private List<(string Name, string? Value)>? _staticDataAttrs;
    private List<(string Name, Func<string?> ValueGetter)>? _reactiveDataAttrs;
    private StyleDeclaration? _staticInlineStyle;
    private Action<InlineStyleBuilder>? _reactiveInlineStyle;
    private Func<(float X, float Y, float Opacity)>? _reactiveTransform;
    private Action<LayoutStyleTable, NodeId>? _layoutConfigurator;
    private NodeBoundaryFlags _boundaries;
    private bool _hasBoundaries;
    private int? _tabIndex;
    private bool _hasTabIndex;
    private List<(ElementStateFlags Flag, bool Enabled)>? _staticStates;
    private List<(ElementStateFlags Flag, Func<bool> Condition)>? _reactiveStates;
    private List<(EventKind Kind, Action Handler)>? _legacyEvents;
    private List<(EventKind Kind, Action<RoutedEvent> Handler, bool UseCapture)>? _routedEvents;
    private (ICommand? Command, object? Parameter)? _staticCommand;
    private bool _hasStaticCommand;
    private (Func<ICommand?> CommandGetter, Func<object?>? ParameterGetter)? _reactiveCommand;
    private List<Action<NodeId>>? _refCallbacks;
    private List<NodeRef>? _nodeRefs;
    private List<UiNode>? _children;

    internal UiElement(ElementTag tag, string? debugName = null)
    {
        _tag = tag;
        _debugName = debugName ?? DefaultDebugName(tag);
    }

    /// <summary>Element tag created in <see cref="NodeArena"/>.</summary>
    public ElementTag Tag => _tag;

    /// <summary>Overrides the node's debug name (defaults to lowercase HTML-like tag name matching <c>.wowui</c>).</summary>
    public UiElement DebugName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        _debugName = name;
        return this;
    }

    /// <summary>Adds one or more space-separated CSS class names.</summary>
    public UiElement Class(string? classNames)
    {
        if (string.IsNullOrWhiteSpace(classNames))
        {
            return this;
        }

        _staticClasses ??= new List<ushort>(2);
        var parts = classNames.Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            _staticClasses.Add(CssAtomRegistry.Intern(parts[i]));
        }
        return this;
    }

    /// <summary>Adds a pre-interned CSS class atom.</summary>
    public UiElement Class(ushort classAtom)
    {
        if (classAtom != 0)
        {
            _staticClasses ??= new List<ushort>(2);
            _staticClasses.Add(classAtom);
        }
        return this;
    }

    /// <summary>Reactively toggles <paramref name="className"/> (equivalent to <c>class:name={condition}</c>).</summary>
    public UiElement ClassWhen(string className, Func<bool> condition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        ArgumentNullException.ThrowIfNull(condition);
        return ClassWhen(CssAtomRegistry.Intern(className), condition);
    }

    /// <summary>Reactively toggles a pre-interned <paramref name="classAtom"/>.</summary>
    public UiElement ClassWhen(ushort classAtom, Func<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _reactiveClasses ??= new List<(ushort, Func<bool>)>(2);
        _reactiveClasses.Add((classAtom, condition));
        return this;
    }

    /// <summary>Reactively toggles <paramref name="className"/> from a boolean <see cref="IReadOnlySignal{T}"/>.</summary>
    public UiElement ClassWhen(string className, IReadOnlySignal<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return ClassWhen(className, () => condition.Value);
    }

    /// <summary>Sets static text content on this element.</summary>
    public UiElement Text(string? text)
    {
        _staticText = text;
        _hasStaticText = true;
        _reactiveText = null;
        return this;
    }

    /// <summary>Binds reactive text content on this element.</summary>
    public UiElement Text(Func<string?> textGetter)
    {
        ArgumentNullException.ThrowIfNull(textGetter);
        _reactiveText = textGetter;
        _hasStaticText = false;
        return this;
    }

    /// <summary>Binds reactive text content formatted from a signal.</summary>
    public UiElement Text<T>(IReadOnlySignal<T> signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Text(() => $"{signal.Value}");
    }

    /// <summary>Binds two-way input text (<c>bind:value</c>) to a string <see cref="Signal{T}"/>.</summary>
    public UiElement BindValue(Signal<string> signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return BindValue(() => signal.Value, v => signal.Value = v);
    }

    /// <summary>Binds two-way input text (<c>bind:value</c>) using explicit getter and setter delegates.</summary>
    public UiElement BindValue(Func<string?> getter, Action<string> setter)
    {
        ArgumentNullException.ThrowIfNull(getter);
        ArgumentNullException.ThrowIfNull(setter);
        _twoWayText = (getter, setter);
        return this;
    }

    /// <summary>Sets a static <c>data-*</c> attribute (auto-prefixes <c>data-</c> if omitted).</summary>
    public UiElement Data(string name, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _staticDataAttrs ??= new List<(string, string?)>(2);
        _staticDataAttrs.Add((NormalizeDataAttrName(name), value));
        return this;
    }

    /// <summary>Binds a reactive <c>data-*</c> attribute (auto-prefixes <c>data-</c> if omitted).</summary>
    public UiElement Data(string name, Func<string?> valueGetter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(valueGetter);
        _reactiveDataAttrs ??= new List<(string, Func<string?>)>(2);
        _reactiveDataAttrs.Add((NormalizeDataAttrName(name), valueGetter));
        return this;
    }

    /// <summary>Applies a static Layer-2 inline <see cref="StyleDeclaration"/> override.</summary>
    public UiElement Style(StyleDeclaration inlineStyle)
    {
        ArgumentNullException.ThrowIfNull(inlineStyle);
        _staticInlineStyle = inlineStyle;
        return this;
    }

    /// <summary>Configures static Layer-2 inline style overrides fluently.</summary>
    public UiElement Style(Action<InlineStyleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _staticInlineStyle ??= new StyleDeclaration();
        configure(new InlineStyleBuilder(_staticInlineStyle));
        return this;
    }

    /// <summary>Binds reactive Layer-2 inline style overrides (equivalent to <c>style:prop={...}</c>).</summary>
    public UiElement StyleWhen(Action<InlineStyleBuilder> reactiveConfigure)
    {
        ArgumentNullException.ThrowIfNull(reactiveConfigure);
        if (_reactiveInlineStyle is null)
        {
            _reactiveInlineStyle = reactiveConfigure;
        }
        else
        {
            var prev = _reactiveInlineStyle;
            _reactiveInlineStyle = builder =>
            {
                prev(builder);
                reactiveConfigure(builder);
            };
        }
        return this;
    }

    /// <summary>Binds Layer-2 compositor-only transform/opacity updates without triggering layout.</summary>
    public UiElement Transform(Func<(float X, float Y, float Opacity)> reactiveTransform)
    {
        ArgumentNullException.ThrowIfNull(reactiveTransform);
        _reactiveTransform = reactiveTransform;
        return this;
    }

    /// <summary>Configures extended CSS layout properties (Grid, Positioning, Overflow) on this element's <see cref="LayoutStyleTable"/>.</summary>
    public UiElement Layout(Action<LayoutStyleTable, NodeId> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (_layoutConfigurator is null)
        {
            _layoutConfigurator = configure;
        }
        else
        {
            var prev = _layoutConfigurator;
            _layoutConfigurator = (table, id) =>
            {
                prev(table, id);
                configure(table, id);
            };
        }
        return this;
    }

    /// <summary>Sets relayout/repaint boundary flags on this element.</summary>
    public UiElement Boundary(NodeBoundaryFlags flags)
    {
        _boundaries = flags;
        _hasBoundaries = true;
        return this;
    }

    /// <summary>Sets the HTML-style <c>tabindex</c> for sequential focus navigation.</summary>
    public UiElement TabIndex(int? tabIndex)
    {
        _tabIndex = tabIndex;
        _hasTabIndex = true;
        return this;
    }

    /// <summary>Sets a static pseudo-class state flag on this element.</summary>
    public UiElement State(ElementStateFlags flag, bool enabled)
    {
        _staticStates ??= new List<(ElementStateFlags, bool)>(2);
        _staticStates.Add((flag, enabled));
        return this;
    }

    /// <summary>Reactively toggles a pseudo-class state flag on this element.</summary>
    public UiElement StateWhen(ElementStateFlags flag, Func<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _reactiveStates ??= new List<(ElementStateFlags, Func<bool>)>(2);
        _reactiveStates.Add((flag, condition));
        return this;
    }

    /// <summary>Binds a click event handler (matching <c>onClick={handler}</c> in <c>.wowui</c>).</summary>
    public UiElement OnClick(Action handler) => On(EventKind.Click, handler);

    /// <summary>Binds a 3-phase routed click event listener.</summary>
    public UiElement OnClick(Action<RoutedEvent> handler, bool useCapture = false)
        => On(EventKind.Click, handler, useCapture);

    /// <summary>Binds a simple event handler for <paramref name="kind"/>.</summary>
    public UiElement On(EventKind kind, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _legacyEvents ??= new List<(EventKind, Action)>(2);
        _legacyEvents.Add((kind, handler));
        return this;
    }

    /// <summary>Binds a 3-phase routed event listener for <paramref name="kind"/>.</summary>
    public UiElement On(EventKind kind, Action<RoutedEvent> handler, bool useCapture = false)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _routedEvents ??= new List<(EventKind, Action<RoutedEvent>, bool)>(2);
        _routedEvents.Add((kind, handler, useCapture));
        return this;
    }

    /// <summary>Binds an MVVM <see cref="ICommand"/> (equivalent to <c>command={...}</c>).</summary>
    public UiElement Command(ICommand? command, object? parameter = null)
    {
        _staticCommand = (command, parameter);
        _hasStaticCommand = true;
        _reactiveCommand = null;
        return this;
    }

    /// <summary>Binds a reactive MVVM <see cref="ICommand"/> and optional reactive parameter.</summary>
    public UiElement Command(Func<ICommand?> commandGetter, Func<object?>? parameterGetter = null)
    {
        ArgumentNullException.ThrowIfNull(commandGetter);
        _reactiveCommand = (commandGetter, parameterGetter);
        _hasStaticCommand = false;
        return this;
    }

    /// <summary>Captures the mounted <see cref="NodeId"/> into a callback.</summary>
    public UiElement Ref(Action<NodeId> onMounted)
    {
        ArgumentNullException.ThrowIfNull(onMounted);
        _refCallbacks ??= new List<Action<NodeId>>(1);
        _refCallbacks.Add(onMounted);
        return this;
    }

    /// <summary>Captures the mounted <see cref="NodeId"/> into a <see cref="NodeRef"/>.</summary>
    public UiElement Ref(NodeRef nodeRef)
    {
        ArgumentNullException.ThrowIfNull(nodeRef);
        _nodeRefs ??= new List<NodeRef>(1);
        _nodeRefs.Add(nodeRef);
        return this;
    }

    /// <summary>Appends a single child <see cref="UiNode"/>.</summary>
    public UiElement Child(UiNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        _children ??= new List<UiNode>(4);
        _children.Add(child);
        return this;
    }

    /// <summary>Appends child nodes (supports C# collection expressions: <c>.Children([a, b, c])</c>).</summary>
    public UiElement Children(params ReadOnlySpan<UiNode> children)
    {
        if (children.IsEmpty)
        {
            return this;
        }

        _children ??= new List<UiNode>(children.Length);
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is not null)
            {
                _children.Add(children[i]);
            }
        }
        return this;
    }

    /// <summary>Appends child nodes from any <see cref="IEnumerable{T}"/>.</summary>
    public UiElement AppendChildren(IEnumerable<UiNode> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        _children ??= new List<UiNode>(4);
        foreach (var child in children)
        {
            if (child is not null)
            {
                _children.Add(child);
            }
        }
        return this;
    }

    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
    {
        var arena = ctx.Arena;
        var node = ctx.CreateElement(_tag, _debugName);

        if (scope.ScopeId != 0)
        {
            StyleResolver.SetNodeScope(arena, node, scope.ScopeId);
        }

        if (!parent.IsNone)
        {
            ctx.AttachChild(parent, node, insertBefore);
            LinkPendingSlotToNode(ref pendingDynamicSlot, node);
        }

        if (_hasBoundaries)
        {
            arena.SetBoundaries(node, _boundaries);
        }

        if (_hasTabIndex)
        {
            arena.SetTabIndex(node, _tabIndex);
        }

        if (_staticClasses is not null)
        {
            for (var i = 0; i < _staticClasses.Count; i++)
            {
                arena.ToggleClass(node, _staticClasses[i], true);
            }
        }

        if (_reactiveClasses is not null)
        {
            for (var i = 0; i < _reactiveClasses.Count; i++)
            {
                var (atom, cond) = _reactiveClasses[i];
                disposables.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(node))
                    {
                        arena.ToggleClass(node, atom, cond());
                    }
                }, scope.Scheduler));
            }
        }

        if (_staticStates is not null)
        {
            for (var i = 0; i < _staticStates.Count; i++)
            {
                var (flag, enabled) = _staticStates[i];
                arena.SetStateFlag(node, flag, enabled);
            }
        }

        if (_reactiveStates is not null)
        {
            for (var i = 0; i < _reactiveStates.Count; i++)
            {
                var (flag, cond) = _reactiveStates[i];
                disposables.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(node))
                    {
                        arena.SetStateFlag(node, flag, cond());
                    }
                }, scope.Scheduler));
            }
        }

        if (_staticDataAttrs is not null)
        {
            for (var i = 0; i < _staticDataAttrs.Count; i++)
            {
                var (name, value) = _staticDataAttrs[i];
                StyleResolver.SetDataAttribute(arena, node, name, value);
            }
        }

        if (_reactiveDataAttrs is not null)
        {
            for (var i = 0; i < _reactiveDataAttrs.Count; i++)
            {
                var (name, getter) = _reactiveDataAttrs[i];
                disposables.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(node))
                    {
                        StyleResolver.SetDataAttribute(arena, node, name, getter());
                    }
                }, scope.Scheduler));
            }
        }

        if (_reactiveInlineStyle is not null)
        {
            var baseStatic = _staticInlineStyle;
            var reactiveConfig = _reactiveInlineStyle;
            disposables.Add(new ReactiveEffect(() =>
            {
                if (!arena.IsAlive(node))
                {
                    return;
                }
                var decl = CloneStyleDeclaration(baseStatic);
                reactiveConfig(new InlineStyleBuilder(decl));
                StyleResolver.SetInlineStyle(arena, node, decl);
            }, scope.Scheduler));
        }
        else if (_staticInlineStyle is not null)
        {
            StyleResolver.SetInlineStyle(arena, node, _staticInlineStyle);
        }

        if (_reactiveTransform is not null)
        {
            var transformGetter = _reactiveTransform;
            disposables.Add(new ReactiveEffect(() =>
            {
                if (!arena.IsAlive(node))
                {
                    return;
                }
                var (x, y, opacity) = transformGetter();
                StyleResolver.SetInlineTransform(arena, node, x, y, opacity);
            }, scope.Scheduler));
        }

        if (_layoutConfigurator is not null)
        {
            var table = LayoutStyleTable.For(arena);
            _layoutConfigurator(table, node);
        }

        if (_twoWayText is { } twoWay)
        {
            ReactiveSlotBindings.BindTextInputValue(arena, node, ref disposables, twoWay.Getter, twoWay.Setter, scope.Scheduler);
        }
        else if (_reactiveText is not null)
        {
            var textGetter = _reactiveText;
            disposables.Add(new ReactiveEffect(() =>
            {
                if (arena.IsAlive(node))
                {
                    arena.SetText(node, textGetter());
                }
            }, scope.Scheduler));
        }
        else if (_hasStaticText)
        {
            arena.SetText(node, _staticText);
        }

        if (_legacyEvents is not null)
        {
            for (var i = 0; i < _legacyEvents.Count; i++)
            {
                var (kind, handler) = _legacyEvents[i];
                arena.BindEvent(node, kind, handler);
            }
        }

        if (_routedEvents is not null)
        {
            for (var i = 0; i < _routedEvents.Count; i++)
            {
                var (kind, handler, useCapture) = _routedEvents[i];
                arena.AddEventListener(node, kind, handler, useCapture);
            }
        }

        if (_reactiveCommand is { } reactiveCmd)
        {
            ReactiveSlotBindings.BindCommand(arena, node, ref disposables, reactiveCmd.CommandGetter, reactiveCmd.ParameterGetter, scope.Scheduler);
        }
        else if (_hasStaticCommand && _staticCommand is { } staticCmd)
        {
            ReactiveSlotBindings.BindCommand(arena, node, ref disposables, staticCmd.Command, staticCmd.Parameter, scope.Scheduler);
        }

        if (_children is not null && _children.Count > 0)
        {
            var childCtx = ctx.ForChildContainer();
            ISlotAnchor? childPendingSlot = null;
            MountNodeSequence(_children, ref childCtx, node, NodeId.None, ref disposables, in scope, ref childPendingSlot);
        }

        if (_nodeRefs is not null)
        {
            for (var i = 0; i < _nodeRefs.Count; i++)
            {
                var nodeRef = _nodeRefs[i];
                nodeRef.Current = node;
                disposables.Add(new ActionDisposable(() =>
                {
                    if (nodeRef.Current == node)
                    {
                        nodeRef.Current = NodeId.None;
                    }
                }));
            }
        }

        if (_refCallbacks is not null)
        {
            for (var i = 0; i < _refCallbacks.Count; i++)
            {
                _refCallbacks[i](node);
            }
        }

        return node;
    }

    private static string NormalizeDataAttrName(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower.StartsWith("data-", StringComparison.Ordinal) ? lower : "data-" + lower;
    }

    private static string DefaultDebugName(ElementTag tag) => tag switch
    {
        ElementTag.Root => "root",
        ElementTag.Div => "div",
        ElementTag.Span => "span",
        ElementTag.Text => "text",
        ElementTag.Button => "button",
        ElementTag.Input => "input",
        ElementTag.Image => "img",
        ElementTag.ScrollView => "scroll-view",
        ElementTag.VirtualList => "virtual-list",
        ElementTag.Portal => "portal",
        ElementTag.Overlay => "overlay",
        _ => "div"
    };

    private static StyleDeclaration CloneStyleDeclaration(StyleDeclaration? source)
    {
        var copy = new StyleDeclaration();
        if (source is null)
        {
            return copy;
        }

        copy.IsFlexRow = source.IsFlexRow;
        copy.Width = source.Width;
        copy.WidthLength = source.WidthLength;
        copy.Height = source.Height;
        copy.HeightLength = source.HeightLength;
        copy.Gap = source.Gap;
        copy.GapLength = source.GapLength;
        copy.FlexGrow = source.FlexGrow;
        copy.Padding = source.Padding;
        copy.PaddingLength = source.PaddingLength;
        copy.Margin = source.Margin;
        copy.MarginLength = source.MarginLength;
        copy.Border = source.Border;
        copy.BorderLength = source.BorderLength;
        copy.Background = source.Background;
        copy.BorderColor = source.BorderColor;
        copy.Color = source.Color;
        copy.BorderRadius = source.BorderRadius;
        copy.BorderRadiusLength = source.BorderRadiusLength;
        copy.FontSize = source.FontSize;
        copy.FontSizeLength = source.FontSizeLength;
        copy.FontWeight = source.FontWeight;
        copy.LineHeight = source.LineHeight;
        copy.Opacity = source.Opacity;
        copy.TranslateX = source.TranslateX;
        copy.TranslateY = source.TranslateY;
        copy.JustifyContent = source.JustifyContent;
        copy.AlignItems = source.AlignItems;
        copy.BoxShadow = source.BoxShadow;
        return copy;
    }
}

/// <summary>
/// Declarative wrapper mounting a child <see cref="WowComponent"/> with typed configuration, default/named slots,
/// component refs, and deterministic scoped teardown.
/// </summary>
public sealed class UiComponentNode<TComponent> : UiNode
    where TComponent : WowComponent
{
    private readonly Func<TComponent> _factory;
    private Action<TComponent>? _configure;
    private Action<TComponent>? _onMountedRef;
    private List<UiNode>? _defaultSlotChildren;
    private Dictionary<string, List<UiNode>>? _namedSlotChildren;

    internal UiComponentNode(Func<TComponent> factory)
    {
        _factory = factory;
    }

    /// <summary>Configures component properties/parameters before mounting.</summary>
    public UiComponentNode<TComponent> Configure(Action<TComponent> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _configure = _configure is null ? configure : _configure + configure;
        return this;
    }

    /// <summary>Supplies default slot (<c>&lt;slot /&gt;</c> / React <c>children</c>) content for this child component.</summary>
    public UiComponentNode<TComponent> Children(params ReadOnlySpan<UiNode> children)
    {
        if (children.IsEmpty)
        {
            return this;
        }
        _defaultSlotChildren ??= new List<UiNode>(children.Length);
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is not null)
            {
                _defaultSlotChildren.Add(children[i]);
            }
        }
        return this;
    }

    /// <summary>Supplies named slot (<c>&lt;slot name="..." /&gt;</c>) content for this child component.</summary>
    public UiComponentNode<TComponent> Slot(string name, params ReadOnlySpan<UiNode> children)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _namedSlotChildren ??= new Dictionary<string, List<UiNode>>(StringComparer.Ordinal);
        if (!_namedSlotChildren.TryGetValue(name, out var list))
        {
            list = new List<UiNode>(children.Length);
            _namedSlotChildren[name] = list;
        }
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is not null)
            {
                list.Add(children[i]);
            }
        }
        return this;
    }

    /// <summary>Captures the mounted <typeparamref name="TComponent"/> instance (equivalent to React component <c>ref</c>).</summary>
    public UiComponentNode<TComponent> Ref(Action<TComponent> onMounted)
    {
        ArgumentNullException.ThrowIfNull(onMounted);
        _onMountedRef = _onMountedRef is null ? onMounted : _onMountedRef + onMounted;
        return this;
    }

    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
    {
        var capturedScope = scope;
        var component = _factory();
        _configure?.Invoke(component);

        if (_defaultSlotChildren is not null && _defaultSlotChildren.Count > 0)
        {
            component.DefaultSlot = CreateSlotDelegate(_defaultSlotChildren, capturedScope);
        }

        if (_namedSlotChildren is not null)
        {
            foreach (var kv in _namedSlotChildren)
            {
                component.SetSlot(kv.Key, CreateSlotDelegate(kv.Value, capturedScope));
            }
        }

        using (scope.Scheduler.EnterScope())
        {
            ctx.MountChild(component, parent, ref disposables, insertBefore);
        }

        if (!component.RootNode.IsNone)
        {
            LinkPendingSlotToNode(ref pendingDynamicSlot, component.RootNode);
        }

        _onMountedRef?.Invoke(component);
        return component.RootNode;
    }
}

/// <summary>Mounts multiple sibling <see cref="UiNode"/> instances directly into the parent without a wrapper node.</summary>
public sealed class UiFragment : UiNode
{
    private readonly List<UiNode> _children;

    internal UiFragment(ReadOnlySpan<UiNode> children)
    {
        _children = new List<UiNode>(children.Length);
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is not null)
            {
                _children.Add(children[i]);
            }
        }
    }

    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
    {
        var first = NodeId.None;
        for (var i = 0; i < _children.Count; i++)
        {
            var mounted = _children[i].Mount(ref ctx, parent, insertBefore, ref disposables, in scope, ref pendingDynamicSlot);
            if (first.IsNone && !mounted.IsNone)
            {
                first = mounted;
            }
        }
        return first;
    }
}

/// <summary>Renders the enclosing <see cref="WowComponent"/>'s default or named <c>&lt;slot&gt;</c> (or fallback content).</summary>
public sealed class UiSlotOutlet : UiNode
{
    private readonly string? _name;
    private readonly List<UiNode>? _fallback;

    internal UiSlotOutlet(string? name, ReadOnlySpan<UiNode> fallback)
    {
        _name = name;
        if (!fallback.IsEmpty)
        {
            _fallback = new List<UiNode>(fallback.Length);
            for (var i = 0; i < fallback.Length; i++)
            {
                if (fallback[i] is not null)
                {
                    _fallback.Add(fallback[i]);
                }
            }
        }
    }

    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
    {
        var owner = scope.Owner;
        if (owner is null)
        {
            return NodeId.None;
        }

        WowSlot? fallbackDelegate = _fallback is not null && _fallback.Count > 0
            ? CreateSlotDelegate(_fallback, scope)
            : null;

        var slotAnchor = new AnchorSlot(ctx.Arena, parent, ctx.GetTrailingAnchor(parent, insertBefore));
        var mounted = false;
        try
        {
            slotAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                owner.MountSlot(_name, ref sctx, sparent, ref sdisp, sbefore, fallbackDelegate);
            });
            mounted = true;
        }
        finally
        {
            if (!mounted)
            {
                slotAnchor.Dispose();
            }
        }

        disposables.Add(slotAnchor);
        ctx.RegisterNestedSlot(slotAnchor);
        LinkPendingSlotToSlot(ref pendingDynamicSlot, slotAnchor);
        return slotAnchor.FirstLiveNode;
    }
}

internal sealed class UiConditionalNode(
    Func<int> branchSelector,
    Func<int, UiNode?> branchFactory) : UiNode
{
    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
    {
        var capturedScope = scope;
        var slot = ReactiveSlotBindings.BindConditional(
            ctx.Arena,
            parent,
            ref disposables,
            branchSelector,
            branch =>
            {
                var branchNode = branchFactory(branch);
                return branchNode is null ? null : CreateSlotDelegate(branchNode, capturedScope);
            },
            trailingAnchor: ctx.GetTrailingAnchor(parent, insertBefore),
            scheduler: scope.Scheduler);

        ctx.RegisterNestedSlot(slot);
        LinkPendingSlotToSlot(ref pendingDynamicSlot, slot);
        return slot.FirstLiveNode;
    }
}

internal sealed class UiKeyedListNode<TItem, TKey>(
    Func<IEnumerable<TItem>?>? itemsGetter,
    ObservableCollection<TItem>? fixedObservable,
    Func<TItem, TKey> keySelector,
    Func<TItem, int, UiNode?> renderItem,
    IEqualityComparer<TKey>? keyComparer) : UiNode
    where TKey : notnull
{
    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
    {
        var capturedScope = scope;

        void MountItem(
            TItem item,
            int index,
            ref ComponentMountContext itemCtx,
            NodeId itemParent,
            NodeId itemBefore,
            ref DisposableBag itemDisposables)
        {
            var ui = renderItem(item, index);
            if (ui is null)
            {
                return;
            }
            ISlotAnchor? itemPending = null;
            _ = ui.Mount(ref itemCtx, itemParent, itemBefore, ref itemDisposables, in capturedScope, ref itemPending);
        }

        var anchor = ctx.GetTrailingAnchor(parent, insertBefore);
        KeyedListReconciler<TItem, TKey> reconciler = fixedObservable is not null
            ? ReactiveSlotBindings.BindObservableList(
                ctx.Arena, parent, ref disposables, fixedObservable, keySelector, MountItem,
                trailingAnchor: anchor, keyComparer: keyComparer, scheduler: scope.Scheduler)
            : ReactiveSlotBindings.BindKeyedList(
                ctx.Arena, parent, ref disposables, itemsGetter!, keySelector, MountItem,
                trailingAnchor: anchor, keyComparer: keyComparer, scheduler: scope.Scheduler);

        ctx.RegisterNestedSlot(reconciler);
        LinkPendingSlotToSlot(ref pendingDynamicSlot, reconciler);
        return reconciler.FirstLiveNode;
    }
}

/// <summary>
/// Entry point for WowUI's zero-reflection pure C# declarative UI builder API (feature-equivalent to <c>.wowui</c>).
/// </summary>
public static class Ui
{
    /// <summary>Creates an element with an arbitrary <see cref="ElementTag"/>.</summary>
    public static UiElement Element(ElementTag tag, string? debugName = null) => new(tag, debugName);

    /// <summary>Creates an empty <c>div</c> container.</summary>
    public static UiElement Div() => new(ElementTag.Div);

    /// <summary>Creates a <c>div</c> container with space-separated CSS class names.</summary>
    public static UiElement Div(string className) => new UiElement(ElementTag.Div).Class(className);

    /// <summary>Creates a <c>div</c> container populated with child nodes (supports C# collection expressions).</summary>
    public static UiElement Div(params ReadOnlySpan<UiNode> children) => new UiElement(ElementTag.Div).Children(children);

    /// <summary>Creates a <c>div</c> container with CSS class names and child nodes.</summary>
    public static UiElement Div(string className, params ReadOnlySpan<UiNode> children)
        => new UiElement(ElementTag.Div).Class(className).Children(children);

    /// <summary>Creates an empty <c>span</c> element.</summary>
    public static UiElement Span() => new(ElementTag.Span);

    /// <summary>Creates a <c>span</c> element with static text content.</summary>
    public static UiElement Span(string text) => new UiElement(ElementTag.Span).Text(text);

    /// <summary>Creates a <c>span</c> element with reactive text content.</summary>
    public static UiElement Span(Func<string?> textGetter) => new UiElement(ElementTag.Span).Text(textGetter);

    /// <summary>Creates a <c>span</c> element containing child nodes.</summary>
    public static UiElement Span(params ReadOnlySpan<UiNode> children) => new UiElement(ElementTag.Span).Children(children);

    /// <summary>Creates a <c>text</c> element with static text content.</summary>
    public static UiElement Text(string? text) => new UiElement(ElementTag.Text).Text(text);

    /// <summary>Creates a <c>text</c> element with reactive text content.</summary>
    public static UiElement Text(Func<string?> textGetter) => new UiElement(ElementTag.Text).Text(textGetter);

    /// <summary>Creates a <c>text</c> element reactively bound to a signal's formatted value.</summary>
    public static UiElement Text<T>(IReadOnlySignal<T> signal) => new UiElement(ElementTag.Text).Text(signal);

    /// <summary>Creates an empty <c>button</c> element.</summary>
    public static UiElement Button() => new(ElementTag.Button);

    /// <summary>Creates a <c>button</c> element with static label text (matching <c>&lt;button&gt;text&lt;/button&gt;</c>).</summary>
    public static UiElement Button(string text) => new UiElement(ElementTag.Button).Text(text);

    /// <summary>Creates a <c>button</c> element with reactive label text.</summary>
    public static UiElement Button(Func<string?> textGetter) => new UiElement(ElementTag.Button).Text(textGetter);

    /// <summary>Creates a <c>button</c> element containing child nodes.</summary>
    public static UiElement Button(params ReadOnlySpan<UiNode> children) => new UiElement(ElementTag.Button).Children(children);

    /// <summary>Creates an empty <c>input</c> element.</summary>
    public static UiElement Input() => new(ElementTag.Input);

    /// <summary>Creates an <c>input</c> element with two-way <c>bind:value</c> bound to <paramref name="valueSignal"/>.</summary>
    public static UiElement Input(Signal<string> valueSignal) => new UiElement(ElementTag.Input).BindValue(valueSignal);

    /// <summary>Creates an <c>input</c> element with explicit two-way getter/setter binding.</summary>
    public static UiElement Input(Func<string?> getter, Action<string> setter)
        => new UiElement(ElementTag.Input).BindValue(getter, setter);

    /// <summary>Creates an <c>img</c> element.</summary>
    public static UiElement Image(string? className = null)
        => string.IsNullOrWhiteSpace(className) ? new(ElementTag.Image) : new UiElement(ElementTag.Image).Class(className);

    /// <summary>Creates an empty <c>scroll-view</c> container.</summary>
    public static UiElement ScrollView() => new(ElementTag.ScrollView);

    /// <summary>Creates a <c>scroll-view</c> container with child nodes.</summary>
    public static UiElement ScrollView(params ReadOnlySpan<UiNode> children)
        => new UiElement(ElementTag.ScrollView).Children(children);

    /// <summary>Creates a <c>scroll-view</c> container with CSS class names and child nodes.</summary>
    public static UiElement ScrollView(string className, params ReadOnlySpan<UiNode> children)
        => new UiElement(ElementTag.ScrollView).Class(className).Children(children);

    /// <summary>Groups sibling nodes without creating a wrapper container element.</summary>
    public static UiFragment Fragment(params ReadOnlySpan<UiNode> children) => new(children);

    /// <summary>Mounts a child <see cref="WowComponent"/> created via <paramref name="factory"/> (zero-reflection AOT safe).</summary>
    public static UiComponentNode<TComponent> Component<TComponent>(Func<TComponent> factory)
        where TComponent : WowComponent
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new UiComponentNode<TComponent>(factory);
    }

    /// <summary>Mounts an already-constructed child <see cref="WowComponent"/> instance.</summary>
    public static UiComponentNode<TComponent> Component<TComponent>(TComponent instance)
        where TComponent : WowComponent
    {
        ArgumentNullException.ThrowIfNull(instance);
        return new UiComponentNode<TComponent>(() => instance);
    }

    /// <summary>Reactive conditional branch (<c>@if</c> / <c>@else</c>) backed by <see cref="ConditionalSlot"/>.</summary>
    public static UiNode If(Func<bool> condition, Func<UiNode?> whenTrue, Func<UiNode?>? whenFalse = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(whenTrue);
        return new UiConditionalNode(
            branchSelector: () => condition() ? 0 : (whenFalse is not null ? 1 : ConditionalSlot.NoBranch),
            branchFactory: branch => branch == 0 ? whenTrue() : (branch == 1 ? whenFalse?.Invoke() : null));
    }

    /// <summary>Reactive conditional branch bound directly to a boolean <see cref="IReadOnlySignal{T}"/>.</summary>
    public static UiNode If(IReadOnlySignal<bool> condition, Func<UiNode?> whenTrue, Func<UiNode?>? whenFalse = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return If(() => condition.Value, whenTrue, whenFalse);
    }

    /// <summary>Reactive multi-branch switch (<c>@switch</c> / <c>@else if</c>) backed by <see cref="ConditionalSlot"/>.</summary>
    public static UiNode Switch(Func<int> branchSelector, Func<int, UiNode?> branchFactory)
    {
        ArgumentNullException.ThrowIfNull(branchSelector);
        ArgumentNullException.ThrowIfNull(branchFactory);
        return new UiConditionalNode(branchSelector, branchFactory);
    }

    /// <summary>Reactive keyed list (<c>@for</c>) backed by O(N log N) LIS <see cref="KeyedListReconciler{TItem, TKey}"/>.</summary>
    public static UiNode For<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<TItem, int, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(itemsGetter);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(renderItem);
        return new UiKeyedListNode<TItem, TKey>(itemsGetter, null, keySelector, renderItem, keyComparer);
    }

    /// <summary>Reactive keyed list (<c>@for</c>) whose item factory does not need the index parameter.</summary>
    public static UiNode For<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<TItem, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(renderItem);
        return For(itemsGetter, keySelector, (item, _) => renderItem(item), keyComparer);
    }

    /// <summary>Incremental keyed list bound directly to an <see cref="ObservableCollection{T}"/>.</summary>
    public static UiNode For<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<TItem, int, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(renderItem);
        return new UiKeyedListNode<TItem, TKey>(null, collection, keySelector, renderItem, keyComparer);
    }

    /// <summary>Incremental keyed list bound directly to an <see cref="ObservableCollection{T}"/> without index parameter.</summary>
    public static UiNode For<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<TItem, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(renderItem);
        return For(collection, keySelector, (item, _) => renderItem(item), keyComparer);
    }

    /// <summary>Renders the enclosing component's default <c>&lt;slot /&gt;</c>.</summary>
    public static UiSlotOutlet Slot() => new(null, ReadOnlySpan<UiNode>.Empty);

    /// <summary>Renders the enclosing component's named <c>&lt;slot name="..." /&gt;</c>.</summary>
    public static UiSlotOutlet Slot(string name) => new(name, ReadOnlySpan<UiNode>.Empty);

    /// <summary>Renders the enclosing component's default <c>&lt;slot /&gt;</c>, or <paramref name="fallback"/> if absent.</summary>
    public static UiSlotOutlet Slot(params ReadOnlySpan<UiNode> fallback) => new(null, fallback);

    /// <summary>Renders the enclosing component's named <c>&lt;slot name="..." /&gt;</c>, or <paramref name="fallback"/> if absent.</summary>
    public static UiSlotOutlet Slot(string name, params ReadOnlySpan<UiNode> fallback) => new(name, fallback);

    /// <summary>Creates an inline <see cref="DeclarativeComponent"/> from a render delegate without defining a subclass.</summary>
    public static DeclarativeComponent CreateComponent(
        Func<UiNode> render,
        ComponentStyleKey styleKey = default,
        DeclarativeStyleBuilder? buildStyles = null)
    {
        ArgumentNullException.ThrowIfNull(render);
        return new InlineDeclarativeComponent(render, styleKey, buildStyles);
    }

    private sealed class InlineDeclarativeComponent(
        Func<UiNode> render,
        ComponentStyleKey styleKey,
        DeclarativeStyleBuilder? buildStyles) : DeclarativeComponent
    {
        public override ComponentStyleKey StyleKey => styleKey;
        protected override UiNode Render() => render();
        protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
            => buildStyles?.Invoke(css, in token);
    }
}

/// <summary>Delegate configuring CSS-in-C# rules against a read-only <see cref="AliasToken"/> reference.</summary>
public delegate void DeclarativeStyleBuilder(StyleSheetBuilder css, in AliasToken token);

/// <summary>
/// Base class for pure C# declarative UI components with full parity with Roslyn-compiled <c>.wowui</c> components:
/// isolated component style scopes, cached Design Token stylesheets, fine-grained reactive updates, control flow slots,
/// child component ownership, and default/named slot projection.
/// </summary>
public abstract class DeclarativeComponent : WowComponent
{
    /// <summary>Component style key identifying this component's CSS scope (default <c>0</c> = unscoped).</summary>
    public virtual ComponentStyleKey StyleKey => default;

    /// <summary>Whether stylesheets produced by <see cref="BuildStyles"/> are isolated to <see cref="StyleKey"/>.</summary>
    public virtual bool IsStyleScoped => StyleKey.ScopeId != 0;

    /// <summary>Most recently applied stylesheet for this component instance.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Returns the root <see cref="UiNode"/> tree for this component.</summary>
    protected abstract UiNode Render();

    /// <summary>Populates CSS-in-C# rules evaluated against <paramref name="token"/>.</summary>
    protected virtual void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
    }

    /// <summary>Builds a compiled <see cref="ResolvedStyleSheet"/> for <paramref name="token"/>.</summary>
    public ResolvedStyleSheet GenerateStyles(in AliasToken token)
    {
        var scopeId = IsStyleScoped ? StyleKey.ScopeId : (ushort)0;
        var css = new StyleSheetBuilder(scopeId);
        BuildStyles(css, in token);
        return css.Build();
    }

    /// <summary>Applies this component's <see cref="AliasToken"/> stylesheet via <paramref name="cache"/> and resolves styles on <see cref="WowComponent.RootNode"/>.</summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        var token = theme.Alias;
        ApplyTheme(arena, in theme, in token, cache, GenerateStyles, componentTokenHash: 0u);
    }

    /// <summary>Applies a strongly-typed token stylesheet via <paramref name="cache"/> and resolves styles on <see cref="WowComponent.RootNode"/>.</summary>
    public void ApplyTheme<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        in TToken token,
        StyleSheetCache cache,
        TokenStyleFactory<TToken> factory,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(factory);

        var handle = cache.GetOrCreate(theme, StyleKey, in token, componentTokenHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            if (IsStyleScoped && sheet.ScopeId != 0)
            {
                StyleResolver.RegisterScopedStyleSheet(arena, sheet);
                StyleResolver.ResolveTree(arena, RootNode);
            }
            else
            {
                StyleResolver.ApplyStyleTree(arena, RootNode, sheet);
            }
        }
    }

    /// <inheritdoc />
    protected sealed override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var rootDescriptor = Render()
            ?? throw new InvalidOperationException($"{GetType().Name}.Render() returned null.");

        var scope = new DeclarativeMountScope(
            owner: this,
            scopeId: StyleKey.ScopeId,
            scheduler: ReactiveScheduler.Current);

        ISlotAnchor? pendingSlot = null;
        return rootDescriptor.Mount(ref ctx, NodeId.None, NodeId.None, ref disposables, in scope, ref pendingSlot);
    }
}
