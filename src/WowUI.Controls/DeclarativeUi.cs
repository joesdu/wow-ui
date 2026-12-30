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
    /// <summary>Underlying <see cref="StyleDeclaration"/> mutated by this builder.</summary>
    public StyleDeclaration Declaration { get; } = declaration ?? throw new ArgumentNullException(nameof(declaration));

    public InlineStyleBuilder FlexRow() { Declaration.IsFlexRow = true; return this; }
    public InlineStyleBuilder FlexColumn() { Declaration.IsFlexRow = false; return this; }
    public InlineStyleBuilder Width(float px) { Declaration.Width = px; Declaration.WidthLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder Width(CssLength length) { Declaration.WidthLength = length; Declaration.Width = Optional<float>.None; return this; }
    public InlineStyleBuilder Height(float px) { Declaration.Height = px; Declaration.HeightLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder Height(CssLength length) { Declaration.HeightLength = length; Declaration.Height = Optional<float>.None; return this; }
    public InlineStyleBuilder Gap(float px) { Declaration.Gap = px; Declaration.GapLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder Gap(CssLength length) { Declaration.GapLength = length; Declaration.Gap = Optional<float>.None; return this; }
    public InlineStyleBuilder FlexGrow(float grow) { Declaration.FlexGrow = grow; return this; }
    public InlineStyleBuilder Padding(float all) { Declaration.Padding = EdgeInsets.All(all); Declaration.PaddingLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(float vertical, float horizontal) { Declaration.Padding = EdgeInsets.Symmetric(vertical, horizontal); Declaration.PaddingLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(CssLength all) { Declaration.PaddingLength = CssEdgeInsets.All(all); Declaration.Padding = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(CssLength vertical, CssLength horizontal) { Declaration.PaddingLength = CssEdgeInsets.Symmetric(vertical, horizontal); Declaration.Padding = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Padding(CssEdgeInsets insets) { Declaration.PaddingLength = insets; Declaration.Padding = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(float all) { Declaration.Margin = EdgeInsets.All(all); Declaration.MarginLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(float vertical, float horizontal) { Declaration.Margin = EdgeInsets.Symmetric(vertical, horizontal); Declaration.MarginLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(CssLength all) { Declaration.MarginLength = CssEdgeInsets.All(all); Declaration.Margin = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(CssLength vertical, CssLength horizontal) { Declaration.MarginLength = CssEdgeInsets.Symmetric(vertical, horizontal); Declaration.Margin = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Margin(CssEdgeInsets insets) { Declaration.MarginLength = insets; Declaration.Margin = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Border(float width, ColorRgba color) { Declaration.Border = EdgeInsets.All(width); Declaration.BorderLength = Optional<CssEdgeInsets>.None; Declaration.BorderColor = color; return this; }
    public InlineStyleBuilder Border(CssLength width, ColorRgba color) { Declaration.BorderLength = CssEdgeInsets.All(width); Declaration.Border = Optional<EdgeInsets>.None; Declaration.BorderColor = color; return this; }
    public InlineStyleBuilder BorderWidth(float width) { Declaration.Border = EdgeInsets.All(width); Declaration.BorderLength = Optional<CssEdgeInsets>.None; return this; }
    public InlineStyleBuilder BorderWidth(CssLength width) { Declaration.BorderLength = CssEdgeInsets.All(width); Declaration.Border = Optional<EdgeInsets>.None; return this; }
    public InlineStyleBuilder Background(ColorRgba color) { Declaration.Background = color; return this; }
    public InlineStyleBuilder BorderColor(ColorRgba color) { Declaration.BorderColor = color; return this; }
    public InlineStyleBuilder Color(ColorRgba color) { Declaration.Color = color; return this; }
    public InlineStyleBuilder BorderRadius(float px) { Declaration.BorderRadius = px; Declaration.BorderRadiusLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder BorderRadius(CssLength radius) { Declaration.BorderRadiusLength = radius; Declaration.BorderRadius = Optional<float>.None; return this; }
    public InlineStyleBuilder FontSize(float px) { Declaration.FontSize = px; Declaration.FontSizeLength = Optional<CssLength>.None; return this; }
    public InlineStyleBuilder FontSize(CssLength fontSize) { Declaration.FontSizeLength = fontSize; Declaration.FontSize = Optional<float>.None; return this; }
    public InlineStyleBuilder FontWeight(int weight) { Declaration.FontWeight = weight; return this; }
    public InlineStyleBuilder LineHeight(float lineHeight) { Declaration.LineHeight = lineHeight; return this; }

    /// <summary>Sets the inherited CSS <c>font-family</c> stack (interned via <see cref="FontFamilyAtomRegistry"/>).</summary>
    public InlineStyleBuilder FontFamily(string? fontFamily) { Declaration.FontFamily = fontFamily; return this; }

    public InlineStyleBuilder Opacity(float alpha) { Declaration.Opacity = alpha; return this; }
    public InlineStyleBuilder Translate(float x, float y) { Declaration.TranslateX = x; Declaration.TranslateY = y; return this; }
    public InlineStyleBuilder BoxShadow(BoxShadowToken shadow) { Declaration.BoxShadow = shadow; return this; }
    public InlineStyleBuilder BoxShadow(BoxShadowLayer layer) { Declaration.BoxShadow = new BoxShadowToken(layer, LayerCount: 1); return this; }
    public InlineStyleBuilder JustifyCenter() { Declaration.JustifyContent = 1; return this; }
    public InlineStyleBuilder AlignCenter() { Declaration.AlignItems = 2; return this; }

    /// <summary>Sets the inherited CSS <c>direction</c> (<see cref="LayoutDirection.Ltr"/> or <see cref="LayoutDirection.Rtl"/>).</summary>
    public InlineStyleBuilder Direction(LayoutDirection direction) { Declaration.Direction = direction; return this; }

    /// <summary>Sets the inherited CSS <c>direction: rtl</c>.</summary>
    public InlineStyleBuilder Rtl() { Declaration.Direction = LayoutDirection.Rtl; return this; }

    /// <summary>Sets the inherited CSS <c>direction: ltr</c>.</summary>
    public InlineStyleBuilder Ltr() { Declaration.Direction = LayoutDirection.Ltr; return this; }

    public bool Equals(InlineStyleBuilder other) => ReferenceEquals(Declaration, other.Declaration);
    public override bool Equals(object? obj) => obj is InlineStyleBuilder other && Equals(other);
    public override int GetHashCode() => Declaration.GetHashCode();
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

internal delegate void UiElementMountHook(
    NodeArena arena,
    NodeId node,
    ref DisposableBag disposables,
    ReactiveScheduler scheduler);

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
/// Singleton empty <see cref="UiNode"/> that mounts nothing and returns <see cref="NodeId.None"/> without allocations.
/// </summary>
public sealed class UiEmptyNode : UiNode
{
    /// <summary>Shared singleton instance.</summary>
    public static UiEmptyNode Instance { get; } = new();

    private UiEmptyNode()
    {
    }

    internal override NodeId Mount(
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables,
        in DeclarativeMountScope scope,
        ref ISlotAnchor? pendingDynamicSlot)
        => NodeId.None;
}

/// <summary>
/// Declarative descriptor for a concrete retained <see cref="NodeArena"/> element (e.g. <c>div</c>, <c>text</c>, <c>button</c>, <c>input</c>).
/// </summary>
public sealed class UiElement : UiNode
{
    private static readonly char[] SpaceSeparator = [' '];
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
    private List<UiElementMountHook>? _mountHooks;
    private List<UiNode>? _children;

    internal UiElement(ElementTag tag, string? debugName = null)
    {
        Tag = tag;
        _debugName = debugName ?? DefaultDebugName(tag);
    }

    /// <summary>Element tag created in <see cref="NodeArena"/>.</summary>
    public ElementTag Tag { get; }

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

        _staticClasses ??= [with(2)];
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
            _staticClasses ??= [with(2)];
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
        _reactiveClasses ??= [with(2)];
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
        _staticDataAttrs ??= [with(2)];
        _staticDataAttrs.Add((NormalizeDataAttrName(name), value));
        return this;
    }

    /// <summary>Binds a reactive <c>data-*</c> attribute (auto-prefixes <c>data-</c> if omitted).</summary>
    public UiElement Data(string name, Func<string?> valueGetter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(valueGetter);
        _reactiveDataAttrs ??= [with(2)];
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
        _staticStates ??= [with(2)];
        _staticStates.Add((flag, enabled));
        return this;
    }

    /// <summary>Reactively toggles a pseudo-class state flag on this element.</summary>
    public UiElement StateWhen(ElementStateFlags flag, Func<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _reactiveStates ??= [with(2)];
        _reactiveStates.Add((flag, condition));
        return this;
    }

    /// <summary>Reactively toggles a pseudo-class state flag on this element from a boolean <see cref="IReadOnlySignal{T}"/>.</summary>
    public UiElement StateWhen(ElementStateFlags flag, IReadOnlySignal<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return StateWhen(flag, () => condition.Value);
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
        _legacyEvents ??= [with(2)];
        _legacyEvents.Add((kind, handler));
        return this;
    }

    /// <summary>Binds a 3-phase routed event listener for <paramref name="kind"/>.</summary>
    public UiElement On(EventKind kind, Action<RoutedEvent> handler, bool useCapture = false)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _routedEvents ??= [with(2)];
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
        _refCallbacks ??= [with(1)];
        _refCallbacks.Add(onMounted);
        return this;
    }

    /// <summary>Captures the mounted <see cref="NodeId"/> into a <see cref="NodeRef"/>.</summary>
    public UiElement Ref(NodeRef nodeRef)
    {
        ArgumentNullException.ThrowIfNull(nodeRef);
        _nodeRefs ??= [with(1)];
        _nodeRefs.Add(nodeRef);
        return this;
    }

    internal UiElement OnMount(UiElementMountHook hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _mountHooks ??= [with(1)];
        _mountHooks.Add(hook);
        return this;
    }

    /// <summary>Prepends a single child <see cref="UiNode"/> at index 0, silently ignoring <see langword="null"/>.</summary>
    public UiElement PrependChild(UiNode? child)
    {
        if (child is null)
        {
            return this;
        }

        _children ??= [with(4)];
        _children.Insert(0, child);
        return this;
    }

    /// <summary>Appends a single child <see cref="UiNode"/>, silently ignoring <see langword="null"/>.</summary>
    public UiElement Child(UiNode? child)
    {
        if (child is null)
        {
            return this;
        }

        _children ??= [with(4)];
        _children.Add(child);
        return this;
    }

    /// <summary>
    /// Appends child nodes, silently skipping <see langword="null"/> entries
    /// (supports C# collection expressions: <c>.Children([a, b, c])</c>).
    /// </summary>
    public UiElement Children(params ReadOnlySpan<UiNode?> children)
    {
        if (children.IsEmpty)
        {
            return this;
        }

        _children ??= [with(children.Length)];
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is { } child)
            {
                _children.Add(child);
            }
        }
        return this;
    }

    /// <summary>Appends child nodes using a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public UiElement Children(Action<UiChildrenBuilder> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        _children ??= [with(4)];
        build(new UiChildrenBuilder(_children));
        return this;
    }

    /// <summary>Appends child nodes from any <see cref="IEnumerable{T}"/>, silently skipping <see langword="null"/> entries.</summary>
    public UiElement AppendChildren(IEnumerable<UiNode?> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        _children ??= [with(4)];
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
        var node = ctx.CreateElement(Tag, _debugName);

        if (scope.ScopeId != 0)
        {
            StyleResolver.SetNodeScope(arena, node, scope.ScopeId);
        }

        if (!parent.IsNone)
        {
            ctx.AttachChild(parent, node, insertBefore);
            LinkPendingSlotToNode(ref pendingDynamicSlot, node);
        }

        if (_mountHooks is not null)
        {
            for (var i = 0; i < _mountHooks.Count; i++)
            {
                _mountHooks[i](arena, node, ref disposables, scope.Scheduler);
            }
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
        ElementTag.Path => "path",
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
        copy.FontFamilyAtom = source.FontFamilyAtom;
        copy.Opacity = source.Opacity;
        copy.TranslateX = source.TranslateX;
        copy.TranslateY = source.TranslateY;
        copy.ScaleX = source.ScaleX;
        copy.ScaleY = source.ScaleY;
        copy.RotationDeg = source.RotationDeg;
        copy.JustifyContent = source.JustifyContent;
        copy.AlignItems = source.AlignItems;
        copy.Direction = source.Direction;
        copy.BoxShadow = source.BoxShadow;
        copy.Transitions = source.Transitions;
        copy.Animation = source.Animation;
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
    private Action<TComponent>? _bindParameters;
    private Action<TComponent>? _onMountedRef;
    private List<UiNode>? _defaultSlotChildren;
    private Dictionary<string, List<UiNode>>? _namedSlotChildren;

    internal UiComponentNode(Func<TComponent> factory)
    {
        _factory = factory;
    }

    /// <summary>Configures component properties/parameters once before mounting.</summary>
    public UiComponentNode<TComponent> Configure(Action<TComponent> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _configure = _configure is null ? configure : _configure + configure;
        return this;
    }

    /// <summary>
    /// Reactively binds component parameters before mounting and re-applies them whenever tracked signals change,
    /// invoking <see cref="WowComponent.OnParametersUpdated"/> (untracked) on subsequent updates while mounted.
    /// </summary>
    public UiComponentNode<TComponent> Bind(Action<TComponent> applyParameters)
    {
        ArgumentNullException.ThrowIfNull(applyParameters);
        _bindParameters = _bindParameters is null ? applyParameters : _bindParameters + applyParameters;
        return this;
    }

    /// <summary>
    /// Supplies default slot (<c>&lt;slot /&gt;</c> / React <c>children</c>) content for this child component,
    /// silently skipping <see langword="null"/> entries.
    /// </summary>
    public UiComponentNode<TComponent> Children(params ReadOnlySpan<UiNode?> children)
    {
        if (children.IsEmpty)
        {
            return this;
        }
        _defaultSlotChildren ??= [with(children.Length)];
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is { } child)
            {
                _defaultSlotChildren.Add(child);
            }
        }
        return this;
    }

    /// <summary>Supplies default slot (<c>&lt;slot /&gt;</c>) content using a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public UiComponentNode<TComponent> Children(Action<UiChildrenBuilder> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        _defaultSlotChildren ??= [with(4)];
        build(new UiChildrenBuilder(_defaultSlotChildren));
        return this;
    }

    /// <summary>
    /// Supplies named slot (<c>&lt;slot name="..." /&gt;</c>) content for this child component,
    /// silently skipping <see langword="null"/> entries.
    /// </summary>
    public UiComponentNode<TComponent> Slot(string name, params ReadOnlySpan<UiNode?> children)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _namedSlotChildren ??= [with(StringComparer.Ordinal)];
        if (!_namedSlotChildren.TryGetValue(name, out var list))
        {
            list = [with(children.Length)];
            _namedSlotChildren[name] = list;
        }
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is { } child)
            {
                list.Add(child);
            }
        }
        return this;
    }

    /// <summary>Supplies named slot (<c>&lt;slot name="..." /&gt;</c>) content using a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public UiComponentNode<TComponent> Slot(string name, Action<UiChildrenBuilder> build)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(build);
        _namedSlotChildren ??= [with(StringComparer.Ordinal)];
        if (!_namedSlotChildren.TryGetValue(name, out var list))
        {
            list = [with(4)];
            _namedSlotChildren[name] = list;
        }
        build(new UiChildrenBuilder(list));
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
            var isMounted = false;
            if (_bindParameters is { } bindParameters)
            {
                ReactiveEffect? bindEffect = null;
                bindEffect = new ReactiveEffect(() =>
                {
                    if (isMounted && component.RootNode.IsNone)
                    {
                        bindEffect?.Dispose();
                        return;
                    }

                    bindParameters(component);
                    if (isMounted && !component.RootNode.IsNone)
                    {
                        ReactiveScheduler.RunUntracked(() =>
                        {
                            component.OnParametersUpdated();
                            return 0;
                        });
                    }
                }, scope.Scheduler);
                disposables.Add(bindEffect);
            }

            ctx.MountChild(component, parent, ref disposables, insertBefore);
            isMounted = true;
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
    private static readonly List<UiNode> EmptyList = [];
    private readonly List<UiNode> _children;

    internal UiFragment(ReadOnlySpan<UiNode?> children)
    {
        if (children.IsEmpty)
        {
            _children = EmptyList;
            return;
        }

        _children = [with(children.Length)];
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is { } child)
            {
                _children.Add(child);
            }
        }
    }

    internal UiFragment(IEnumerable<UiNode?> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        _children = [with(children is IReadOnlyCollection<UiNode?> col ? col.Count : 4)];
        foreach (var child in children)
        {
            if (child is not null)
            {
                _children.Add(child);
            }
        }
    }

    internal UiFragment(List<UiNode> ownedChildren)
    {
        _children = ownedChildren.Count == 0 ? EmptyList : ownedChildren;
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

    internal UiSlotOutlet(string? name, ReadOnlySpan<UiNode?> fallback)
    {
        _name = name;
        if (!fallback.IsEmpty)
        {
            _fallback = [with(fallback.Length)];
            for (var i = 0; i < fallback.Length; i++)
            {
                if (fallback[i] is { } node)
                {
                    _fallback.Add(node);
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

/// <summary>
/// Statement-block child builder enabling standard C# <c>if</c>, <c>for</c>, <c>foreach</c>, <c>switch</c>,
/// and local variables directly inside a declarative UI tree while preserving fluent chaining on added nodes.
/// </summary>
public sealed class UiChildrenBuilder
{
    private readonly List<UiNode> _children;

    internal UiChildrenBuilder(List<UiNode> children)
    {
        _children = children;
    }

    /// <summary>Number of non-null child nodes appended to this builder so far.</summary>
    public int Count => _children.Count;

    /// <summary>Appends a single child <see cref="UiNode"/>, silently ignoring <see langword="null"/>.</summary>
    public UiChildrenBuilder Add(UiNode? node)
    {
        if (node is not null)
        {
            _children.Add(node);
        }
        return this;
    }

    /// <summary>Appends child nodes from any <see cref="IEnumerable{T}"/>, silently skipping <see langword="null"/> entries.</summary>
    public UiChildrenBuilder AddRange(IEnumerable<UiNode?> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        foreach (var node in nodes)
        {
            if (node is not null)
            {
                _children.Add(node);
            }
        }
        return this;
    }

    /// <summary>Appends and returns an element with an arbitrary <see cref="ElementTag"/>.</summary>
    public UiElement Element(ElementTag tag, string? debugName = null) => Append(Ui.Element(tag, debugName));

    /// <summary>Appends and returns an empty <c>div</c> container.</summary>
    public UiElement Div() => Append(Ui.Div());

    /// <summary>Appends and returns a <c>div</c> container with space-separated CSS class names.</summary>
    public UiElement Div(string className) => Append(Ui.Div(className));

    /// <summary>Appends and returns a <c>div</c> container populated with child nodes.</summary>
    public UiElement Div(params ReadOnlySpan<UiNode?> children) => Append(Ui.Div(children));

    /// <summary>Appends and returns a <c>div</c> container with CSS class names and child nodes.</summary>
    public UiElement Div(string className, params ReadOnlySpan<UiNode?> children) => Append(Ui.Div(className, children));

    /// <summary>Appends and returns a <c>div</c> container populated via a nested statement-block builder.</summary>
    public UiElement Div(Action<UiChildrenBuilder> build) => Append(Ui.Div(build));

    /// <summary>Appends and returns a <c>div</c> container with CSS class names populated via a nested statement-block builder.</summary>
    public UiElement Div(string className, Action<UiChildrenBuilder> build) => Append(Ui.Div(className, build));

    /// <summary>Appends and returns an empty <c>span</c> element.</summary>
    public UiElement Span() => Append(Ui.Span());

    /// <summary>Appends and returns a <c>span</c> element with static text content.</summary>
    public UiElement Span(string text) => Append(Ui.Span(text));

    /// <summary>Appends and returns a <c>span</c> element with reactive text content.</summary>
    public UiElement Span(Func<string?> textGetter) => Append(Ui.Span(textGetter));

    /// <summary>Appends and returns a <c>span</c> element containing child nodes.</summary>
    public UiElement Span(params ReadOnlySpan<UiNode?> children) => Append(Ui.Span(children));

    /// <summary>Appends and returns a <c>span</c> element populated via a nested statement-block builder.</summary>
    public UiElement Span(Action<UiChildrenBuilder> build) => Append(Ui.Span(build));

    /// <summary>Appends and returns a <c>text</c> element with static text content.</summary>
    public UiElement Text(string? text) => Append(Ui.Text(text));

    /// <summary>Appends and returns a <c>text</c> element with reactive text content.</summary>
    public UiElement Text(Func<string?> textGetter) => Append(Ui.Text(textGetter));

    /// <summary>Appends and returns a <c>text</c> element reactively bound to a signal's formatted value.</summary>
    public UiElement Text<T>(IReadOnlySignal<T> signal) => Append(Ui.Text(signal));

    /// <summary>Appends and returns an empty <c>button</c> element.</summary>
    public UiElement Button() => Append(Ui.Button());

    /// <summary>Appends and returns a <c>button</c> element with static label text.</summary>
    public UiElement Button(string text) => Append(Ui.Button(text));

    /// <summary>Appends and returns a <c>button</c> element with reactive label text.</summary>
    public UiElement Button(Func<string?> textGetter) => Append(Ui.Button(textGetter));

    /// <summary>Appends and returns a <c>button</c> element containing child nodes.</summary>
    public UiElement Button(params ReadOnlySpan<UiNode?> children) => Append(Ui.Button(children));

    /// <summary>Appends and returns a <c>button</c> element populated via a nested statement-block builder.</summary>
    public UiElement Button(Action<UiChildrenBuilder> build) => Append(Ui.Button(build));

    /// <summary>Appends and returns an empty <c>input</c> element.</summary>
    public UiElement Input() => Append(Ui.Input());

    /// <summary>Appends and returns an <c>input</c> element with two-way <c>bind:value</c> bound to <paramref name="valueSignal"/>.</summary>
    public UiElement Input(Signal<string> valueSignal) => Append(Ui.Input(valueSignal));

    /// <summary>Appends and returns an <c>input</c> element with explicit two-way getter/setter binding.</summary>
    public UiElement Input(Func<string?> getter, Action<string> setter) => Append(Ui.Input(getter, setter));

    /// <summary>Appends and returns an <c>img</c> element.</summary>
    public UiElement Image(string? className = null) => Append(Ui.Image(className));

    /// <summary>Appends and returns a <c>text</c> element configured to render an icon font glyph.</summary>
    public UiElement FontIcon(string fontFamily, string glyph, float size = 16f, ColorRgba? color = null)
        => Append(Ui.FontIcon(fontFamily, glyph, size, color));

    /// <summary>Appends and returns a <c>text</c> element configured to render a reactive icon font glyph.</summary>
    public UiElement FontIcon(string fontFamily, Func<string?> glyphGetter, float size = 16f, ColorRgba? color = null)
        => Append(Ui.FontIcon(fontFamily, glyphGetter, size, color));

    /// <summary>Appends and returns a <c>path</c> element rendering a pre-built <see cref="NodeVectorPathSpec"/>.</summary>
    public UiElement Svg(NodeVectorPathSpec spec, float size = 24f, ColorRgba? color = null)
        => Append(Ui.Svg(spec, size, color));

    /// <summary>Appends and returns a <c>path</c> element parsed from runtime SVG XML.</summary>
    public UiElement Svg(string svgXml, float size = 24f, ColorRgba? color = null)
        => Append(Ui.Svg(svgXml, size, color));

    /// <summary>Appends and returns an empty <c>scroll-view</c> container.</summary>
    public UiElement ScrollView() => Append(Ui.ScrollView());

    /// <summary>Appends and returns a <c>scroll-view</c> container with child nodes.</summary>
    public UiElement ScrollView(params ReadOnlySpan<UiNode?> children) => Append(Ui.ScrollView(children));

    /// <summary>Appends and returns a <c>scroll-view</c> container with CSS class names and child nodes.</summary>
    public UiElement ScrollView(string className, params ReadOnlySpan<UiNode?> children) => Append(Ui.ScrollView(className, children));

    /// <summary>Appends and returns a <c>scroll-view</c> container populated via a nested statement-block builder.</summary>
    public UiElement ScrollView(Action<UiChildrenBuilder> build) => Append(Ui.ScrollView(build));

    /// <summary>Appends and returns a <c>scroll-view</c> container with CSS class names populated via a nested statement-block builder.</summary>
    public UiElement ScrollView(string className, Action<UiChildrenBuilder> build) => Append(Ui.ScrollView(className, build));

    /// <summary>Appends and returns a child <see cref="WowComponent"/> created via <paramref name="factory"/>.</summary>
    public UiComponentNode<TComponent> Component<TComponent>(Func<TComponent> factory)
        where TComponent : WowComponent
        => Append(Ui.Component(factory));

    /// <summary>Appends and returns an already-constructed child <see cref="WowComponent"/> instance.</summary>
    public UiComponentNode<TComponent> Component<TComponent>(TComponent instance)
        where TComponent : WowComponent
        => Append(Ui.Component(instance));

    /// <summary>Appends and returns the enclosing component's default <c>&lt;slot /&gt;</c>.</summary>
    public UiNode Slot() => Append(Ui.Slot());

    /// <summary>Appends and returns the enclosing component's named <c>&lt;slot name="..." /&gt;</c>.</summary>
    public UiNode Slot(string name) => Append(Ui.Slot(name));

    /// <summary>Appends and returns the enclosing component's default <c>&lt;slot /&gt;</c> with fallback nodes.</summary>
    public UiNode Slot(params ReadOnlySpan<UiNode?> fallback) => Append(Ui.Slot(fallback));

    /// <summary>Appends and returns the enclosing component's named <c>&lt;slot name="..." /&gt;</c> with fallback nodes.</summary>
    public UiNode Slot(string name, params ReadOnlySpan<UiNode?> fallback) => Append(Ui.Slot(name, fallback));

    /// <summary>Appends and returns a reactive conditional branch (<c>@if</c> / <c>@else</c>).</summary>
    public UiNode If(Func<bool> condition, Func<UiNode?> whenTrue, Func<UiNode?>? whenFalse = null)
        => Append(Ui.If(condition, whenTrue, whenFalse));

    /// <summary>Appends and returns a reactive conditional branch bound to a boolean <see cref="IReadOnlySignal{T}"/>.</summary>
    public UiNode If(IReadOnlySignal<bool> condition, Func<UiNode?> whenTrue, Func<UiNode?>? whenFalse = null)
        => Append(Ui.If(condition, whenTrue, whenFalse));

    /// <summary>Appends and returns a reactive conditional branch whose bodies use <see cref="UiChildrenBuilder"/> blocks.</summary>
    public UiNode If(Func<bool> condition, Action<UiChildrenBuilder> whenTrue, Action<UiChildrenBuilder>? whenFalse = null)
        => Append(Ui.If(condition, whenTrue, whenFalse));

    /// <summary>Appends and returns a reactive conditional branch bound to a signal whose bodies use <see cref="UiChildrenBuilder"/> blocks.</summary>
    public UiNode If(IReadOnlySignal<bool> condition, Action<UiChildrenBuilder> whenTrue, Action<UiChildrenBuilder>? whenFalse = null)
        => Append(Ui.If(condition, whenTrue, whenFalse));

    /// <summary>Appends and returns a reactive integer multi-branch switch (<c>@switch</c>).</summary>
    public UiNode Switch(Func<int> branchSelector, Func<int, UiNode?> branchFactory)
        => Append(Ui.Switch(branchSelector, branchFactory));

    /// <summary>Appends and returns a reactive generic multi-branch switch keyed by <typeparamref name="TValue"/> equality.</summary>
    public UiNode Switch<TValue>(
        Func<TValue> valueGetter,
        Func<TValue, UiNode?> branchFactory,
        IEqualityComparer<TValue>? comparer = null)
        => Append(Ui.Switch(valueGetter, branchFactory, comparer));

    /// <summary>Appends and returns a reactive generic multi-branch switch bound directly to an <see cref="IReadOnlySignal{T}"/>.</summary>
    public UiNode Switch<TValue>(
        IReadOnlySignal<TValue> signal,
        Func<TValue, UiNode?> branchFactory,
        IEqualityComparer<TValue>? comparer = null)
        => Append(Ui.Switch(signal, branchFactory, comparer));

    /// <summary>Appends and returns a reactive keyed list (<c>@for</c>).</summary>
    public UiNode For<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<TItem, int, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.For(itemsGetter, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns a reactive keyed list (<c>@for</c>) without an index parameter.</summary>
    public UiNode For<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<TItem, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.For(itemsGetter, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns an incremental keyed list bound directly to an <see cref="ObservableCollection{T}"/>.</summary>
    public UiNode For<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<TItem, int, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.For(collection, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns an incremental keyed list bound directly to an <see cref="ObservableCollection{T}"/> without an index parameter.</summary>
    public UiNode For<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<TItem, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.For(collection, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns a reactive keyed list with per-key <see cref="IReadOnlySignal{T}"/> item and index bindings.</summary>
    public UiNode ForReactive<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, IReadOnlySignal<int>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.ForReactive(itemsGetter, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns a reactive keyed list with per-key <see cref="IReadOnlySignal{T}"/> item bindings.</summary>
    public UiNode ForReactive<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.ForReactive(itemsGetter, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns an incremental keyed list with per-key <see cref="IReadOnlySignal{T}"/> item and index bindings.</summary>
    public UiNode ForReactive<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, IReadOnlySignal<int>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.ForReactive(collection, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns an incremental keyed list with per-key <see cref="IReadOnlySignal{T}"/> item bindings.</summary>
    public UiNode ForReactive<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
        => Append(Ui.ForReactive(collection, keySelector, renderItem, keyComparer));

    /// <summary>Appends and returns a locally reactive escape-hatch region that re-renders whenever signals read in <paramref name="render"/> change.</summary>
    public UiNode Dynamic(Func<UiNode?> render) => Append(Ui.Dynamic(render));

    /// <summary>Appends and returns a locally reactive escape-hatch region populated via a statement-block builder.</summary>
    public UiNode Dynamic(Action<UiChildrenBuilder> build) => Append(Ui.Dynamic(build));

    /// <summary>Appends <paramref name="count"/> statically generated child nodes (no-op when <paramref name="count"/> &lt;= 0).</summary>
    public UiChildrenBuilder Repeat(int count, Func<int, UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(render);
        for (var i = 0; i < count; i++)
        {
            var node = render(i);
            if (node is not null)
            {
                _children.Add(node);
            }
        }
        return this;
    }

    /// <summary>Invokes <paramref name="build"/> <paramref name="count"/> times against this builder (no-op when <paramref name="count"/> &lt;= 0).</summary>
    public UiChildrenBuilder Repeat(int count, Action<UiChildrenBuilder, int> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        for (var i = 0; i < count; i++)
        {
            build(this, i);
        }
        return this;
    }

    /// <summary>Appends statically generated child nodes for each element in <paramref name="items"/>.</summary>
    public UiChildrenBuilder Each<T>(IEnumerable<T> items, Func<T, UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(render);
        foreach (var item in items)
        {
            var node = render(item);
            if (node is not null)
            {
                _children.Add(node);
            }
        }
        return this;
    }

    /// <summary>Appends statically generated child nodes with zero-based index for each element in <paramref name="items"/>.</summary>
    public UiChildrenBuilder Each<T>(IEnumerable<T> items, Func<T, int, UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(render);
        var index = 0;
        foreach (var item in items)
        {
            var node = render(item, index++);
            if (node is not null)
            {
                _children.Add(node);
            }
        }
        return this;
    }

    /// <summary>Invokes <paramref name="build"/> for each element and zero-based index in <paramref name="items"/>.</summary>
    public UiChildrenBuilder Each<T>(IEnumerable<T> items, Action<UiChildrenBuilder, T, int> build)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(build);
        var index = 0;
        foreach (var item in items)
        {
            build(this, item, index++);
        }
        return this;
    }

    internal static UiNode? BuildNode(Action<UiChildrenBuilder> build)
    {
        var list = new List<UiNode>(4);
        build(new UiChildrenBuilder(list));
        return list.Count switch
        {
            0 => null,
            1 => list[0],
            _ => new UiFragment(list)
        };
    }

    private TNode Append<TNode>(TNode node) where TNode : UiNode
    {
        _children.Add(node);
        return node;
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
                return branchNode is null or UiEmptyNode
                    ? null
                    : CreateSlotDelegate(branchNode, capturedScope);
            },
            trailingAnchor: ctx.GetTrailingAnchor(parent, insertBefore),
            scheduler: scope.Scheduler);

        ctx.RegisterNestedSlot(slot);
        LinkPendingSlotToSlot(ref pendingDynamicSlot, slot);
        return slot.FirstLiveNode;
    }
}

internal sealed class UiTypedSwitchNode<TValue>(
    Func<TValue> valueGetter,
    Func<TValue, UiNode?> branchFactory,
    IEqualityComparer<TValue>? comparer) : UiNode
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
        var eq = comparer ?? EqualityComparer<TValue>.Default;
        var slot = new AnchorSlot(ctx.Arena, parent, ctx.GetTrailingAnchor(parent, insertBefore));
        var hasMounted = false;
        TValue currentValue = default!;

        ReactiveEffect? effect = null;
        var initialized = false;
        try
        {
            effect = new ReactiveEffect(() =>
            {
                var nextValue = valueGetter();
                if (hasMounted && eq.Equals(currentValue, nextValue))
                {
                    return;
                }

                // Isolate branch construction and mounting from the outer switch dependency tracker while keeping the owning scheduler scoped.
                using var schedulerScope = capturedScope.Scheduler.EnterScope();
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    var branchNode = branchFactory(nextValue);
                    hasMounted = false;
                    currentValue = default!;
                    if (branchNode is null or UiEmptyNode)
                    {
                        slot.Clear();
                    }
                    else
                    {
                        slot.Mount(CreateSlotDelegate(branchNode, capturedScope));
                    }
                    currentValue = nextValue;
                    hasMounted = true;
                    return (byte)0;
                });
            }, capturedScope.Scheduler);
            initialized = true;
        }
        finally
        {
            if (!initialized)
            {
                effect?.Dispose();
                slot.Dispose();
            }
        }

        // Register slot before effect so LIFO disposal tears down the effect before destroying the slot.
        disposables.Add(slot);
        disposables.Add(effect);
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
            if (ui is null or UiEmptyNode)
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

internal sealed class UiReactiveKeyedListNode<TItem, TKey>(
    Func<IEnumerable<TItem>?>? itemsGetter,
    ObservableCollection<TItem>? fixedObservable,
    Func<TItem, TKey> keySelector,
    Func<IReadOnlySignal<TItem>, IReadOnlySignal<int>, UiNode?> renderItem,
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
        var itemSignals = new Dictionary<TKey, (Signal<TItem> Item, Signal<int> Index)>(
            keyComparer ?? EqualityComparer<TKey>.Default);

        void MountItem(
            TItem initialItem,
            int initialIndex,
            ref ComponentMountContext itemCtx,
            NodeId itemParent,
            NodeId itemBefore,
            ref DisposableBag itemDisposables)
        {
            var key = keySelector(initialItem);
            var itemSig = new Signal<TItem>(initialItem, capturedScope.Scheduler);
            var idxSig = new Signal<int>(initialIndex, capturedScope.Scheduler);
            itemSignals[key] = (itemSig, idxSig);
            itemDisposables.Add(new ActionDisposable(() =>
            {
                if (itemSignals.TryGetValue(key, out var existing) && ReferenceEquals(existing.Item, itemSig))
                {
                    itemSignals.Remove(key);
                }
            }));

            var ui = renderItem(itemSig, idxSig);
            if (ui is null or UiEmptyNode)
            {
                return;
            }

            ISlotAnchor? itemPending = null;
            _ = ui.Mount(ref itemCtx, itemParent, itemBefore, ref itemDisposables, in capturedScope, ref itemPending);
        }

        void UpdateItem(TItem updatedItem, int updatedIndex, ReadOnlySpan<NodeId> _)
        {
            var key = keySelector(updatedItem);
            if (itemSignals.TryGetValue(key, out var pair))
            {
                pair.Item.Value = updatedItem;
                pair.Index.Value = updatedIndex;
            }
        }

        var anchor = ctx.GetTrailingAnchor(parent, insertBefore);
        KeyedListReconciler<TItem, TKey> reconciler = fixedObservable is not null
            ? ReactiveSlotBindings.BindObservableList(
                ctx.Arena, parent, ref disposables, fixedObservable, keySelector, MountItem, UpdateItem,
                trailingAnchor: anchor, keyComparer: keyComparer, scheduler: scope.Scheduler)
            : ReactiveSlotBindings.BindKeyedList(
                ctx.Arena, parent, ref disposables, itemsGetter!, keySelector, MountItem, UpdateItem,
                trailingAnchor: anchor, keyComparer: keyComparer, scheduler: scope.Scheduler);

        ctx.RegisterNestedSlot(reconciler);
        LinkPendingSlotToSlot(ref pendingDynamicSlot, reconciler);
        return reconciler.FirstLiveNode;
    }
}

internal sealed class UiDynamicNode(Func<UiNode?> render) : UiNode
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
        var slot = new AnchorSlot(ctx.Arena, parent, ctx.GetTrailingAnchor(parent, insertBefore));
        ReactiveEffect? effect = null;
        var initialized = false;
        try
        {
            effect = new ReactiveEffect(() =>
            {
                using var schedulerScope = capturedScope.Scheduler.EnterScope();
                // Evaluate render() WITH reactive tracking active so signals read in user control flow subscribe this slot.
                var rendered = render();
                // Mount untracked so fine-grained child effects inside rendered nodes do not trigger outer remounts.
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    if (rendered is null or UiEmptyNode)
                    {
                        slot.Clear();
                    }
                    else
                    {
                        slot.Mount(CreateSlotDelegate(rendered, capturedScope));
                    }
                    return (byte)0;
                });
            }, capturedScope.Scheduler);
            initialized = true;
        }
        finally
        {
            if (!initialized)
            {
                effect?.Dispose();
                slot.Dispose();
            }
        }

        // Register slot before effect so LIFO disposal tears down the effect before destroying the slot.
        disposables.Add(slot);
        disposables.Add(effect);
        ctx.RegisterNestedSlot(slot);
        LinkPendingSlotToSlot(ref pendingDynamicSlot, slot);
        return slot.FirstLiveNode;
    }
}

/// <summary>
/// Entry point for WowUI's zero-reflection pure C# declarative UI builder API (feature-equivalent to <c>.wowui</c>).
/// </summary>
public static class Ui
{
    /// <summary>Singleton empty <see cref="UiNode"/> that mounts nothing without allocations.</summary>
    public static UiEmptyNode Empty => UiEmptyNode.Instance;

    /// <summary>Returns the singleton empty <see cref="UiNode"/> that mounts nothing without allocations.</summary>
    public static UiEmptyNode Nothing() => UiEmptyNode.Instance;

    /// <summary>Creates an element with an arbitrary <see cref="ElementTag"/>.</summary>
    public static UiElement Element(ElementTag tag, string? debugName = null) => new(tag, debugName);

    /// <summary>Creates an empty <c>div</c> container.</summary>
    public static UiElement Div() => new(ElementTag.Div);

    /// <summary>Creates a <c>div</c> container with space-separated CSS class names.</summary>
    public static UiElement Div(string className) => new UiElement(ElementTag.Div).Class(className);

    /// <summary>Creates a <c>div</c> container populated with child nodes, skipping <see langword="null"/> entries (supports C# collection expressions).</summary>
    public static UiElement Div(params ReadOnlySpan<UiNode?> children) => new UiElement(ElementTag.Div).Children(children);

    /// <summary>Creates a <c>div</c> container with CSS class names and child nodes, skipping <see langword="null"/> entries.</summary>
    public static UiElement Div(string className, params ReadOnlySpan<UiNode?> children)
        => new UiElement(ElementTag.Div).Class(className).Children(children);

    /// <summary>Creates a <c>div</c> container populated via a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public static UiElement Div(Action<UiChildrenBuilder> build) => new UiElement(ElementTag.Div).Children(build);

    /// <summary>Creates a <c>div</c> container with CSS class names populated via a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public static UiElement Div(string className, Action<UiChildrenBuilder> build)
        => new UiElement(ElementTag.Div).Class(className).Children(build);

    /// <summary>Creates an empty <c>span</c> element.</summary>
    public static UiElement Span() => new(ElementTag.Span);

    /// <summary>Creates a <c>span</c> element with static text content.</summary>
    public static UiElement Span(string text) => new UiElement(ElementTag.Span).Text(text);

    /// <summary>Creates a <c>span</c> element with reactive text content.</summary>
    public static UiElement Span(Func<string?> textGetter) => new UiElement(ElementTag.Span).Text(textGetter);

    /// <summary>Creates a <c>span</c> element containing child nodes, skipping <see langword="null"/> entries.</summary>
    public static UiElement Span(params ReadOnlySpan<UiNode?> children) => new UiElement(ElementTag.Span).Children(children);

    /// <summary>Creates a <c>span</c> element populated via a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public static UiElement Span(Action<UiChildrenBuilder> build) => new UiElement(ElementTag.Span).Children(build);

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

    /// <summary>Creates a <c>button</c> element containing child nodes, skipping <see langword="null"/> entries.</summary>
    public static UiElement Button(params ReadOnlySpan<UiNode?> children) => new UiElement(ElementTag.Button).Children(children);

    /// <summary>Creates a <c>button</c> element populated via a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public static UiElement Button(Action<UiChildrenBuilder> build) => new UiElement(ElementTag.Button).Children(build);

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

    /// <summary>
    /// Creates a <c>text</c> element configured to render an icon font glyph with inline
    /// <c>font-family</c>, <c>font-size</c>, <c>line-height</c>, <c>width</c>, <c>height</c>, and optional <c>color</c>.
    /// </summary>
    public static UiElement FontIcon(string fontFamily, string glyph, float size = 16f, ColorRgba? color = null)
    {
        var resolvedFamily = !string.IsNullOrWhiteSpace(fontFamily)
            ? fontFamily
            : global::WowUI.Controls.FontIcon.DefaultFontFamily;
        var resolvedSize = float.IsFinite(size) && size >= 0f ? size : 16f;
        return new UiElement(ElementTag.Text)
            .Text(glyph ?? string.Empty)
            .Style(s =>
            {
                if (!string.IsNullOrWhiteSpace(resolvedFamily))
                {
                    s.FontFamily(resolvedFamily);
                }
                s.FontSize(resolvedSize)
                 .LineHeight(1f)
                 .Width(resolvedSize)
                 .Height(resolvedSize);
                if (color.HasValue)
                {
                    s.Color(color.Value);
                }
            });
    }

    /// <summary>
    /// Creates a <c>text</c> element configured to render a reactive icon font glyph with inline
    /// <c>font-family</c>, <c>font-size</c>, <c>line-height</c>, <c>width</c>, <c>height</c>, and optional <c>color</c>.
    /// </summary>
    public static UiElement FontIcon(string fontFamily, Func<string?> glyphGetter, float size = 16f, ColorRgba? color = null)
    {
        ArgumentNullException.ThrowIfNull(glyphGetter);
        var resolvedFamily = !string.IsNullOrWhiteSpace(fontFamily)
            ? fontFamily
            : global::WowUI.Controls.FontIcon.DefaultFontFamily;
        var resolvedSize = float.IsFinite(size) && size >= 0f ? size : 16f;
        return new UiElement(ElementTag.Text)
            .Text(glyphGetter)
            .Style(s =>
            {
                if (!string.IsNullOrWhiteSpace(resolvedFamily))
                {
                    s.FontFamily(resolvedFamily);
                }
                s.FontSize(resolvedSize)
                 .LineHeight(1f)
                 .Width(resolvedSize)
                 .Height(resolvedSize);
                if (color.HasValue)
                {
                    s.Color(color.Value);
                }
            });
    }

    /// <summary>
    /// Creates a <c>path</c> element that attaches <paramref name="spec"/> to <see cref="VectorPathTable"/> on mount,
    /// clears it on dispose, preserves viewBox aspect ratio for <paramref name="size"/>, and applies optional <paramref name="color"/>.
    /// </summary>
    public static UiElement Svg(NodeVectorPathSpec spec, float size = 24f, ColorRgba? color = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        SvgIcon.ResolveDimensions(size, explicitWidth: null, explicitHeight: null, spec, out var width, out var height);
        var element = new UiElement(ElementTag.Path)
            .Style(s =>
            {
                s.Width(width).Height(height);
                if (color.HasValue)
                {
                    s.Color(color.Value);
                }
            });

        if (spec.Layers.Length > 0)
        {
            element.OnMount((NodeArena arena, NodeId node, ref DisposableBag disposables, ReactiveScheduler _) =>
            {
                VectorPathTable.For(arena).Set(arena, node, spec);
                disposables.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(node))
                    {
                        VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                    }
                }));
            });
        }

        return element;
    }

    /// <summary>
    /// Creates a <c>path</c> element by parsing <paramref name="svgXml"/> via <see cref="SvgDocumentParser"/>
    /// (backed by a bounded LRU cache). Invalid or empty SVG XML mounts an empty <c>path</c> element safely without throwing.
    /// </summary>
    public static UiElement Svg(string svgXml, float size = 24f, ColorRgba? color = null)
    {
        if (SvgIcon.TryGetOrParseCached(svgXml, out var spec) && spec is not null)
        {
            return Svg(spec, size, color);
        }

        var safeSize = float.IsFinite(size) && size >= 0f ? size : 24f;
        return new UiElement(ElementTag.Path)
            .Style(s =>
            {
                s.Width(safeSize).Height(safeSize);
                if (color.HasValue)
                {
                    s.Color(color.Value);
                }
            });
    }

    /// <summary>Creates an empty <c>scroll-view</c> container.</summary>
    public static UiElement ScrollView() => new(ElementTag.ScrollView);

    /// <summary>Creates a <c>scroll-view</c> container with child nodes, skipping <see langword="null"/> entries.</summary>
    public static UiElement ScrollView(params ReadOnlySpan<UiNode?> children)
        => new UiElement(ElementTag.ScrollView).Children(children);

    /// <summary>Creates a <c>scroll-view</c> container with CSS class names and child nodes, skipping <see langword="null"/> entries.</summary>
    public static UiElement ScrollView(string className, params ReadOnlySpan<UiNode?> children)
        => new UiElement(ElementTag.ScrollView).Class(className).Children(children);

    /// <summary>Creates a <c>scroll-view</c> container populated via a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public static UiElement ScrollView(Action<UiChildrenBuilder> build)
        => new UiElement(ElementTag.ScrollView).Children(build);

    /// <summary>Creates a <c>scroll-view</c> container with CSS class names populated via a statement-block <see cref="UiChildrenBuilder"/>.</summary>
    public static UiElement ScrollView(string className, Action<UiChildrenBuilder> build)
        => new UiElement(ElementTag.ScrollView).Class(className).Children(build);

    /// <summary>Groups sibling nodes without creating a wrapper container element, skipping <see langword="null"/> entries.</summary>
    public static UiFragment Fragment(params ReadOnlySpan<UiNode?> children) => new(children);

    /// <summary>Groups sibling nodes from any <see cref="IEnumerable{T}"/> without creating a wrapper container element, skipping <see langword="null"/> entries.</summary>
    public static UiFragment Fragment(IEnumerable<UiNode?> children) => new(children);

    /// <summary>Groups sibling nodes populated via a statement-block <see cref="UiChildrenBuilder"/> without creating a wrapper container element.</summary>
    public static UiFragment Fragment(Action<UiChildrenBuilder> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var list = new List<UiNode>(4);
        build(new UiChildrenBuilder(list));
        return new UiFragment(list);
    }

    /// <summary>Statically repeats <paramref name="render"/> <paramref name="count"/> times into a <see cref="UiFragment"/> (returns an empty fragment when <paramref name="count"/> &lt;= 0).</summary>
    public static UiFragment Repeat(int count, Func<int, UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(render);
        if (count <= 0)
        {
            return new UiFragment(ReadOnlySpan<UiNode?>.Empty);
        }

        var list = new List<UiNode>(count);
        for (var i = 0; i < count; i++)
        {
            var node = render(i);
            if (node is not null)
            {
                list.Add(node);
            }
        }
        return new UiFragment(list);
    }

    /// <summary>Statically repeats <paramref name="build"/> <paramref name="count"/> times into a <see cref="UiFragment"/> (returns an empty fragment when <paramref name="count"/> &lt;= 0).</summary>
    public static UiFragment Repeat(int count, Action<UiChildrenBuilder, int> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        if (count <= 0)
        {
            return new UiFragment(ReadOnlySpan<UiNode?>.Empty);
        }

        var list = new List<UiNode>(count);
        var builder = new UiChildrenBuilder(list);
        for (var i = 0; i < count; i++)
        {
            build(builder, i);
        }
        return new UiFragment(list);
    }

    /// <summary>Statically maps each item in <paramref name="items"/> into a <see cref="UiFragment"/>, skipping <see langword="null"/> results.</summary>
    public static UiFragment Each<T>(IEnumerable<T> items, Func<T, UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(render);
        var list = new List<UiNode>(items is IReadOnlyCollection<T> col ? col.Count : 4);
        foreach (var item in items)
        {
            var node = render(item);
            if (node is not null)
            {
                list.Add(node);
            }
        }
        return new UiFragment(list);
    }

    /// <summary>Statically maps each item and its zero-based index in <paramref name="items"/> into a <see cref="UiFragment"/>, skipping <see langword="null"/> results.</summary>
    public static UiFragment Each<T>(IEnumerable<T> items, Func<T, int, UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(render);
        var list = new List<UiNode>(items is IReadOnlyCollection<T> col ? col.Count : 4);
        var index = 0;
        foreach (var item in items)
        {
            var node = render(item, index++);
            if (node is not null)
            {
                list.Add(node);
            }
        }
        return new UiFragment(list);
    }

    /// <summary>Statically invokes <paramref name="build"/> for each item and zero-based index in <paramref name="items"/> into a <see cref="UiFragment"/>.</summary>
    public static UiFragment Each<T>(IEnumerable<T> items, Action<UiChildrenBuilder, T, int> build)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(build);
        var list = new List<UiNode>(items is IReadOnlyCollection<T> col ? col.Count : 4);
        var builder = new UiChildrenBuilder(list);
        var index = 0;
        foreach (var item in items)
        {
            build(builder, item, index++);
        }
        return new UiFragment(list);
    }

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

    /// <summary>Reactive conditional branch (<c>@if</c> / <c>@else</c>) whose branches are populated via statement-block <see cref="UiChildrenBuilder"/> delegates.</summary>
    public static UiNode If(
        Func<bool> condition,
        Action<UiChildrenBuilder> whenTrue,
        Action<UiChildrenBuilder>? whenFalse = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(whenTrue);
        return new UiConditionalNode(
            branchSelector: () => condition() ? 0 : (whenFalse is not null ? 1 : ConditionalSlot.NoBranch),
            branchFactory: branch => branch == 0
                ? UiChildrenBuilder.BuildNode(whenTrue)
                : (branch == 1 && whenFalse is not null ? UiChildrenBuilder.BuildNode(whenFalse) : null));
    }

    /// <summary>Reactive conditional branch bound directly to a boolean <see cref="IReadOnlySignal{T}"/> whose branches use <see cref="UiChildrenBuilder"/> blocks.</summary>
    public static UiNode If(
        IReadOnlySignal<bool> condition,
        Action<UiChildrenBuilder> whenTrue,
        Action<UiChildrenBuilder>? whenFalse = null)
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

    /// <summary>
    /// Reactive generic multi-branch switch (<c>@switch</c>) that preserves the mounted branch whenever
    /// <paramref name="valueGetter"/> produces an equal <typeparamref name="TValue"/> according to <paramref name="comparer"/>.
    /// </summary>
    public static UiNode Switch<TValue>(
        Func<TValue> valueGetter,
        Func<TValue, UiNode?> branchFactory,
        IEqualityComparer<TValue>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(valueGetter);
        ArgumentNullException.ThrowIfNull(branchFactory);
        return new UiTypedSwitchNode<TValue>(valueGetter, branchFactory, comparer);
    }

    /// <summary>
    /// Reactive generic multi-branch switch (<c>@switch</c>) bound directly to an <see cref="IReadOnlySignal{T}"/>.
    /// </summary>
    public static UiNode Switch<TValue>(
        IReadOnlySignal<TValue> signal,
        Func<TValue, UiNode?> branchFactory,
        IEqualityComparer<TValue>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Switch(() => signal.Value, branchFactory, comparer);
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

    /// <summary>
    /// Reactive keyed list (<c>@for</c>) with per-key <see cref="IReadOnlySignal{T}"/> item and index signals,
    /// updating retained item bindings in place without recreating nodes when item values or indices change.
    /// </summary>
    public static UiNode ForReactive<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, IReadOnlySignal<int>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(itemsGetter);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(renderItem);
        return new UiReactiveKeyedListNode<TItem, TKey>(itemsGetter, null, keySelector, renderItem, keyComparer);
    }

    /// <summary>
    /// Reactive keyed list (<c>@for</c>) with per-key <see cref="IReadOnlySignal{T}"/> item signals (without the index signal).
    /// </summary>
    public static UiNode ForReactive<TItem, TKey>(
        Func<IEnumerable<TItem>?> itemsGetter,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(renderItem);
        return ForReactive(itemsGetter, keySelector, (item, _) => renderItem(item), keyComparer);
    }

    /// <summary>
    /// Incremental keyed list bound directly to an <see cref="ObservableCollection{T}"/> with per-key
    /// <see cref="IReadOnlySignal{T}"/> item and index signals.
    /// </summary>
    public static UiNode ForReactive<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, IReadOnlySignal<int>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(renderItem);
        return new UiReactiveKeyedListNode<TItem, TKey>(null, collection, keySelector, renderItem, keyComparer);
    }

    /// <summary>
    /// Incremental keyed list bound directly to an <see cref="ObservableCollection{T}"/> with per-key
    /// <see cref="IReadOnlySignal{T}"/> item signals (without the index signal).
    /// </summary>
    public static UiNode ForReactive<TItem, TKey>(
        ObservableCollection<TItem> collection,
        Func<TItem, TKey> keySelector,
        Func<IReadOnlySignal<TItem>, UiNode?> renderItem,
        IEqualityComparer<TKey>? keyComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(renderItem);
        return ForReactive(collection, keySelector, (item, _) => renderItem(item), keyComparer);
    }

    /// <summary>
    /// Local reactive escape hatch that tracks signals read while evaluating <paramref name="render"/> and
    /// replaces its anchored subtree whenever those dependencies change, while keeping inner fine-grained effects isolated.
    /// </summary>
    public static UiNode Dynamic(Func<UiNode?> render)
    {
        ArgumentNullException.ThrowIfNull(render);
        return new UiDynamicNode(render);
    }

    /// <summary>
    /// Local reactive escape hatch populated via a statement-block <see cref="UiChildrenBuilder"/>, tracking signals
    /// read inside <paramref name="build"/> while keeping inner fine-grained effects isolated.
    /// </summary>
    public static UiNode Dynamic(Action<UiChildrenBuilder> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return new UiDynamicNode(() => UiChildrenBuilder.BuildNode(build));
    }

    /// <summary>Renders the enclosing component's default <c>&lt;slot /&gt;</c>.</summary>
    public static UiSlotOutlet Slot() => new(null, []);

    /// <summary>Renders the enclosing component's named <c>&lt;slot name="..." /&gt;</c>.</summary>
    public static UiSlotOutlet Slot(string name) => new(name, []);

    /// <summary>Renders the enclosing component's default <c>&lt;slot /&gt;</c>, or <paramref name="fallback"/> if absent.</summary>
    public static UiSlotOutlet Slot(params ReadOnlySpan<UiNode?> fallback) => new(null, fallback);

    /// <summary>Renders the enclosing component's named <c>&lt;slot name="..." /&gt;</c>, or <paramref name="fallback"/> if absent.</summary>
    public static UiSlotOutlet Slot(string name, params ReadOnlySpan<UiNode?> fallback) => new(name, fallback);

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
public abstract class DeclarativeComponent : WowComponent, IThemeableComponent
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
            else if (sheet.Rules.Count == 0)
            {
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
