using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Lucide.Icons;

/// <summary>
/// Base reactive GPU vector icon component (<see cref="ElementTag.Path"/>) shared by all generated Lucide icon
/// classes and <see cref="LucideIcon"/>. Uses mount-scoped lazy <see cref="Signal{T}"/> backing so instances can be
/// constructed and configured safely before entering a <see cref="ReactiveScheduler"/> scope, and references zero
/// central icon catalogs so ILLink / Native AOT trims unreferenced icons completely.
/// </summary>
public abstract class LucideIconBase : WowComponent
{
    private static readonly ushort s_lucideClassAtom = CssAtomRegistry.Intern("lucide");

    private static readonly KeyframeAnimation SpinKeyframes = new(
        "lucide-icon-spin",
        [
            new KeyframeStop(0f) { RotationDeg = 0f },
            new KeyframeStop(1f) { RotationDeg = 360f }
        ]);

    private float? _size;
    private Signal<float?>? _sizeSig;

    private float? _width;
    private Signal<float?>? _widthSig;

    private float? _height;
    private Signal<float?>? _heightSig;

    private ColorRgba? _color;
    private Signal<ColorRgba?>? _colorSig;

    private ColorRgba? _fill;
    private Signal<ColorRgba?>? _fillSig;

    private float? _strokeWidth;
    private Signal<float?>? _strokeWidthSig;

    private bool? _absoluteStrokeWidth;
    private Signal<bool?>? _absoluteStrokeWidthSig;

    private VectorStrokeCap? _strokeCap;
    private Signal<VectorStrokeCap?>? _strokeCapSig;

    private VectorStrokeJoin? _strokeJoin;
    private Signal<VectorStrokeJoin?>? _strokeJoinSig;

    private float _rotate;
    private Signal<float>? _rotateSig;

    private bool _spin;
    private Signal<bool>? _spinSig;

    private AnimationController? _animations;
    private Signal<AnimationController?>? _animationsSig;

    private LucideIconConfig? _config;
    private Signal<LucideIconConfig?>? _configSig;

    private IReadOnlySignal<ResolvedTheme>? _theme;
    private Signal<IReadOnlySignal<ResolvedTheme>?>? _themeSig;

    private LucideIconTokenPatch? _tokenPatch;
    private Signal<LucideIconTokenPatch?>? _tokenPatchSig;

    private string? _className;
    private Signal<string?>? _classNameSig;

    private Action? _onClick;
    private Signal<Action?>? _onClickSig;

    /// <summary>
    /// Geometry descriptor rendered by this icon component, or <see langword="null"/> to render an empty placeholder.
    /// </summary>
    protected abstract LucideIconData? IconData { get; }

    /// <summary>
    /// Optional explicit square icon size in logical pixels. When <see langword="null"/>, falls back through
    /// <see cref="TokenPatch"/>, <see cref="Config"/>, <see cref="Theme"/>, and <see cref="LucideIconDefaults.Size"/> (<c>24</c>).
    /// </summary>
    public float? Size
    {
        get => _sizeSig is not null ? _sizeSig.Value : _size;
        set
        {
            if (_sizeSig is not null)
            {
                _sizeSig.Value = value;
            }
            _size = value;
        }
    }

    /// <summary>
    /// Optional explicit width override in logical pixels (also sets height proportionally when <see cref="Height"/> is <see langword="null"/>).
    /// </summary>
    public float? Width
    {
        get => _widthSig is not null ? _widthSig.Value : _width;
        set
        {
            if (_widthSig is not null)
            {
                _widthSig.Value = value;
            }
            _width = value;
        }
    }

    /// <summary>
    /// Optional explicit height override in logical pixels (also sets width proportionally when <see cref="Width"/> is <see langword="null"/>).
    /// </summary>
    public float? Height
    {
        get => _heightSig is not null ? _heightSig.Value : _height;
        set
        {
            if (_heightSig is not null)
            {
                _heightSig.Value = value;
            }
            _height = value;
        }
    }

    /// <summary>
    /// Optional stroke/foreground CSS <c>color</c> override used by <c>currentColor</c> layers.
    /// When <see langword="null"/>, inherits CSS <c>color</c> from ancestor styles.
    /// </summary>
    public ColorRgba? Color
    {
        get => _colorSig is not null ? _colorSig.Value : _color;
        set
        {
            if (_colorSig is not null)
            {
                _colorSig.Value = value;
            }
            _color = value;
        }
    }

    /// <summary>
    /// Optional fill color applied to the primary stroked geometry layer (default <see langword="null"/> = <c>"none"</c>).
    /// </summary>
    public ColorRgba? Fill
    {
        get => _fillSig is not null ? _fillSig.Value : _fill;
        set
        {
            if (_fillSig is not null)
            {
                _fillSig.Value = value;
            }
            _fill = value;
        }
    }

    /// <summary>
    /// Optional stroke width in 24x24 viewBox units (or logical pixels when <see cref="AbsoluteStrokeWidth"/> is <see langword="true"/>).
    /// When <see langword="null"/>, falls back through <see cref="TokenPatch"/>, <see cref="Config"/>, <see cref="Theme"/>,
    /// and <see cref="LucideIconDefaults.StrokeWidth"/> (<c>2</c>).
    /// </summary>
    public float? StrokeWidth
    {
        get => _strokeWidthSig is not null ? _strokeWidthSig.Value : _strokeWidth;
        set
        {
            if (_strokeWidthSig is not null)
            {
                _strokeWidthSig.Value = value;
            }
            _strokeWidth = value;
        }
    }

    /// <summary>
    /// When <see langword="true"/>, normalizes stroke width by <c>24 / max(1, min(width, height))</c> so rendered
    /// stroke thickness remains visually constant regardless of icon size.
    /// </summary>
    public bool? AbsoluteStrokeWidth
    {
        get => _absoluteStrokeWidthSig is not null ? _absoluteStrokeWidthSig.Value : _absoluteStrokeWidth;
        set
        {
            if (_absoluteStrokeWidthSig is not null)
            {
                _absoluteStrokeWidthSig.Value = value;
            }
            _absoluteStrokeWidth = value;
        }
    }

    /// <summary>Optional stroke line cap override (defaults to <see cref="LucideIconDefaults.StrokeCap"/> = <see cref="VectorStrokeCap.Round"/>).</summary>
    public VectorStrokeCap? StrokeCap
    {
        get => _strokeCapSig is not null ? _strokeCapSig.Value : _strokeCap;
        set
        {
            if (_strokeCapSig is not null)
            {
                _strokeCapSig.Value = value;
            }
            _strokeCap = value;
        }
    }

    /// <summary>Optional stroke line join override (defaults to <see cref="LucideIconDefaults.StrokeJoin"/> = <see cref="VectorStrokeJoin.Round"/>).</summary>
    public VectorStrokeJoin? StrokeJoin
    {
        get => _strokeJoinSig is not null ? _strokeJoinSig.Value : _strokeJoin;
        set
        {
            if (_strokeJoinSig is not null)
            {
                _strokeJoinSig.Value = value;
            }
            _strokeJoin = value;
        }
    }

    /// <summary>Optional clockwise rotation angle in degrees (default <c>0</c>).</summary>
    public float Rotate
    {
        get => _rotateSig is not null ? _rotateSig.Value : _rotate;
        set
        {
            if (_rotateSig is not null)
            {
                _rotateSig.Value = value;
            }
            _rotate = value;
        }
    }

    /// <summary>
    /// Enables a continuous 360-degree / 1000ms linear spin keyframe animation via <see cref="AnimationController"/>,
    /// respecting <see cref="SeedToken.Motion"/> when <see cref="Theme"/> or <see cref="Config"/> is bound.
    /// </summary>
    public bool Spin
    {
        get => _spinSig is not null ? _spinSig.Value : _spin;
        set
        {
            if (_spinSig is not null)
            {
                _spinSig.Value = value;
            }
            _spin = value;
        }
    }

    /// <summary>
    /// Optional <see cref="AnimationController"/> driving <see cref="Spin"/> rotation
    /// (falls back to <see cref="StyleResolver.GetAnimationController(NodeArena)"/> when <see langword="null"/>).
    /// </summary>
    public AnimationController? Animations
    {
        get => _animationsSig is not null ? _animationsSig.Value : _animations;
        set
        {
            if (_animationsSig is not null)
            {
                _animationsSig.Value = value;
            }
            _animations = value;
        }
    }

    /// <summary>
    /// Optional reactive <see cref="LucideIconConfig"/> supplying a shared <see cref="ResolvedTheme"/> signal
    /// and <see cref="LucideIconTokenPatch"/> overrides.
    /// </summary>
    public LucideIconConfig? Config
    {
        get => _configSig is not null ? _configSig.Value : _config;
        set
        {
            if (_configSig is not null)
            {
                _configSig.Value = value;
            }
            _config = value;
        }
    }

    /// <summary>
    /// Optional reactive <see cref="ResolvedTheme"/> signal (for example Ant Design's <c>configProvider.Theme</c>)
    /// used to derive <see cref="LucideIconToken"/> defaults and observe <see cref="SeedToken.Motion"/>.
    /// Takes precedence over <see cref="LucideIconConfig.Theme"/> when both are supplied.
    /// </summary>
    public IReadOnlySignal<ResolvedTheme>? Theme
    {
        get => _themeSig is not null ? _themeSig.Value : _theme;
        set
        {
            if (_themeSig is not null)
            {
                _themeSig.Value = value;
            }
            _theme = value;
        }
    }

    /// <summary>
    /// Optional per-component <see cref="LucideIconTokenPatch"/> override taking precedence over <see cref="Config"/>
    /// and <see cref="Theme"/> while yielding to explicit component properties (<see cref="Size"/>, <see cref="StrokeWidth"/>,
    /// <see cref="AbsoluteStrokeWidth"/>).
    /// </summary>
    public LucideIconTokenPatch? TokenPatch
    {
        get => _tokenPatchSig is not null ? _tokenPatchSig.Value : _tokenPatch;
        set
        {
            if (_tokenPatchSig is not null)
            {
                _tokenPatchSig.Value = value;
            }
            _tokenPatch = value;
        }
    }

    /// <summary>
    /// Optional space-separated CSS class names applied alongside the automatic <c>lucide</c>
    /// and <c>lucide-{name}</c> classes on the rendered <see cref="ElementTag.Path"/> node.
    /// </summary>
    public string? ClassName
    {
        get => _classNameSig is not null ? _classNameSig.Value : _className;
        set
        {
            if (_classNameSig is not null)
            {
                _classNameSig.Value = value;
            }
            _className = value;
        }
    }

    /// <summary>Optional synchronous click handler invoked when the icon receives an <see cref="EventKind.Click"/> event.</summary>
    public Action? OnClick
    {
        get => _onClickSig is not null ? _onClickSig.Value : _onClick;
        set
        {
            if (_onClickSig is not null)
            {
                _onClickSig.Value = value;
            }
            _onClick = value;
        }
    }

    /// <inheritdoc />
    protected sealed override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        InitializeSignals(scheduler);

        var initialData = IconData;
        var node = ctx.CreateElement(ElementTag.Path, initialData is not null ? initialData.Name : "LucideIcon");

        // Register signal teardown first so LIFO disposal tears down all effects before detaching signals.
        disposables.Add(new ActionDisposable(ClearSignals));

        // Register VectorPathTable & spin animation cleanup before sync effects so LIFO disposal stops effects first.
        AnimationController? activeSpinController = null;
        disposables.Add(new ActionDisposable(() =>
        {
            if (activeSpinController is not null)
            {
                activeSpinController.CancelAnimation(node, SpinKeyframes.Name);
                activeSpinController = null;
            }

            if (arena.IsAlive(node))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
            }
        }));

        // Reactive inline style (dimensions, optional color override, optional rotation).
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(node))
            {
                return;
            }

            ResolveDimensions(out var resolvedW, out var resolvedH);
            var decl = new StyleDeclaration
            {
                Width = resolvedW,
                Height = resolvedH
            };

            var color = Color;
            if (color.HasValue)
            {
                decl.Color = color.Value;
            }

            var rotate = Rotate;
            if (float.IsFinite(rotate) && rotate != 0f)
            {
                decl.RotationDeg = rotate;
            }

            StyleResolver.SetInlineStyle(arena, node, decl);
        }, scheduler));

        // Reactive vector path geometry sync (reuses zero-allocation DefaultSpec when defaults match).
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(node))
            {
                return;
            }

            var data = IconData;
            if (data is null)
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                return;
            }

            ResolveStrokeSettings(out var baseStrokeWidth, out var absoluteStrokeWidth);
            var safeBaseStrokeWidth = float.IsFinite(baseStrokeWidth) && baseStrokeWidth >= 0f
                ? baseStrokeWidth
                : LucideIconData.DefaultStrokeWidth;

            float effectiveStrokeWidth;
            if (absoluteStrokeWidth)
            {
                ResolveDimensions(out var resolvedW, out var resolvedH);
                effectiveStrokeWidth = safeBaseStrokeWidth * LucideIconData.ViewBoxSize / MathF.Max(1f, MathF.Min(resolvedW, resolvedH));
            }
            else
            {
                effectiveStrokeWidth = safeBaseStrokeWidth;
            }

            var strokeCap = StrokeCap ?? LucideIconDefaults.StrokeCap;
            var strokeJoin = StrokeJoin ?? LucideIconDefaults.StrokeJoin;
            var fill = Fill;

            // Color is set via CSS inline `color` (or inherited from ancestors), keeping strokeColor null
            // so DefaultSpec is reused with zero allocation whenever stroke/fill/cap/join match defaults.
            var spec = data.BuildSpec(
                strokeWidth: effectiveStrokeWidth,
                strokeColor: null,
                fillColor: fill,
                strokeCap: strokeCap,
                strokeJoin: strokeJoin);

            if (spec.Layers.Length > 0)
            {
                VectorPathTable.For(arena).Set(arena, node, spec);
            }
            else
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
            }
        }, scheduler));

        // Reactive spin keyframe animation respecting SeedToken.Motion.
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(node))
            {
                return;
            }

            var controller = Animations ?? StyleResolver.GetAnimationController(arena);
            if (activeSpinController is not null && !ReferenceEquals(activeSpinController, controller))
            {
                activeSpinController.CancelAnimation(node, SpinKeyframes.Name);
                activeSpinController = null;
            }

            if (Spin)
            {
                var themeSignal = Theme ?? Config?.Theme;
                var motionAllowed = themeSignal is null || themeSignal.Value.Alias.Map.Seed.Motion;

                if (motionAllowed && controller is not null)
                {
                    var spec = new AnimationSpec(
                        SpinKeyframes.Name,
                        durationMs: 1000f,
                        delayMs: 0f,
                        easing: CssEasing.Linear,
                        iterationCount: float.PositiveInfinity);
                    controller.StartAnimation(arena, node, SpinKeyframes, spec);
                    activeSpinController = controller;
                    return;
                }
            }

            if (controller is not null)
            {
                controller.CancelAnimation(node, SpinKeyframes.Name);
                if (ReferenceEquals(activeSpinController, controller))
                {
                    activeSpinController = null;
                }
            }
        }, scheduler));

        // Reactive CSS class sync: always maintains `lucide`, `lucide-{name}`, and dynamic user ClassName atoms.
        ushort prevIconClassAtom = 0;
        ushort[]? prevUserClasses = null;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(node))
            {
                return;
            }

            if (prevUserClasses is not null)
            {
                for (var i = 0; i < prevUserClasses.Length; i++)
                {
                    arena.ToggleClass(node, prevUserClasses[i], false);
                }
                prevUserClasses = null;
            }

            if (prevIconClassAtom != 0)
            {
                arena.ToggleClass(node, prevIconClassAtom, false);
                prevIconClassAtom = 0;
            }

            arena.ToggleClass(node, s_lucideClassAtom, true);

            var data = IconData;
            if (data is not null)
            {
                var iconAtom = data.CssClassAtom;
                prevIconClassAtom = iconAtom;
                arena.ToggleClass(node, iconAtom, true);
            }

            var cls = ClassName;
            if (string.IsNullOrWhiteSpace(cls))
            {
                return;
            }

            var parts = cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return;
            }

            prevUserClasses = new ushort[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                var atom = CssAtomRegistry.Intern(parts[i]);
                prevUserClasses[i] = atom;
                arena.ToggleClass(node, atom, true);
            }
        }, scheduler));

        // Reactive click listener binding (LIFO: listener detachment registered before sync effect).
        Action<RoutedEvent> clickWrapper = _ => InvokeOnClick();
        var clickAttached = false;
        disposables.Add(new ActionDisposable(() =>
        {
            if (clickAttached && arena.IsAlive(node))
            {
                arena.RemoveEventListener(node, EventKind.Click, clickWrapper);
                clickAttached = false;
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(node))
            {
                return;
            }

            var hasClick = OnClick is not null;
            if (hasClick && !clickAttached)
            {
                arena.AddEventListener(node, EventKind.Click, clickWrapper);
                clickAttached = true;
            }
            else if (!hasClick && clickAttached)
            {
                arena.RemoveEventListener(node, EventKind.Click, clickWrapper);
                clickAttached = false;
            }
        }, scheduler));

        return node;
    }

    /// <summary>
    /// Initializes mount-scoped reactive signals for this icon instance.
    /// Derived types with additional reactive properties should override and call <c>base.InitializeSignals(scheduler)</c>.
    /// </summary>
    protected virtual void InitializeSignals(ReactiveScheduler scheduler)
    {
        _sizeSig = new Signal<float?>(_size, scheduler);
        _widthSig = new Signal<float?>(_width, scheduler);
        _heightSig = new Signal<float?>(_height, scheduler);
        _colorSig = new Signal<ColorRgba?>(_color, scheduler);
        _fillSig = new Signal<ColorRgba?>(_fill, scheduler);
        _strokeWidthSig = new Signal<float?>(_strokeWidth, scheduler);
        _absoluteStrokeWidthSig = new Signal<bool?>(_absoluteStrokeWidth, scheduler);
        _strokeCapSig = new Signal<VectorStrokeCap?>(_strokeCap, scheduler);
        _strokeJoinSig = new Signal<VectorStrokeJoin?>(_strokeJoin, scheduler);
        _rotateSig = new Signal<float>(_rotate, scheduler);
        _spinSig = new Signal<bool>(_spin, scheduler);
        _animationsSig = new Signal<AnimationController?>(_animations, scheduler);
        _configSig = new Signal<LucideIconConfig?>(_config, scheduler);
        _themeSig = new Signal<IReadOnlySignal<ResolvedTheme>?>(_theme, scheduler);
        _tokenPatchSig = new Signal<LucideIconTokenPatch?>(_tokenPatch, scheduler);
        _classNameSig = new Signal<string?>(_className, scheduler);
        _onClickSig = new Signal<Action?>(_onClick, scheduler);
    }

    /// <summary>
    /// Detaches mount-scoped reactive signals while preserving plain backing field values.
    /// Derived types overriding <see cref="InitializeSignals"/> should override and call <c>base.ClearSignals()</c>.
    /// </summary>
    protected virtual void ClearSignals()
    {
        _sizeSig = null;
        _widthSig = null;
        _heightSig = null;
        _colorSig = null;
        _fillSig = null;
        _strokeWidthSig = null;
        _absoluteStrokeWidthSig = null;
        _strokeCapSig = null;
        _strokeJoinSig = null;
        _rotateSig = null;
        _spinSig = null;
        _animationsSig = null;
        _configSig = null;
        _themeSig = null;
        _tokenPatchSig = null;
        _classNameSig = null;
        _onClickSig = null;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                ClearSignals();
            }
        }
    }

    private void ResolveDimensions(out float width, out float height)
    {
        var explicitWidth = Width;
        var explicitHeight = Height;
        var hasW = explicitWidth.HasValue && float.IsFinite(explicitWidth.Value) && explicitWidth.Value >= 0f;
        var hasH = explicitHeight.HasValue && float.IsFinite(explicitHeight.Value) && explicitHeight.Value >= 0f;

        if (hasW && hasH)
        {
            width = explicitWidth!.Value;
            height = explicitHeight!.Value;
            return;
        }

        if (hasW)
        {
            width = explicitWidth!.Value;
            height = width;
            return;
        }

        if (hasH)
        {
            height = explicitHeight!.Value;
            width = height;
            return;
        }

        var rawSize = ResolveSize();
        var safeSize = float.IsFinite(rawSize) && rawSize >= 0f ? rawSize : LucideIconData.ViewBoxSize;
        width = safeSize;
        height = safeSize;
    }

    private float ResolveSize()
    {
        var explicitSize = Size;
        if (explicitSize.HasValue)
        {
            return explicitSize.Value;
        }

        ResolveTokenSources(out var localPatch, out var configPatch, out var hasThemeToken, out var themeToken);
        if (localPatch.Size.HasValue)
        {
            return localPatch.Size.Value;
        }
        if (configPatch.Size.HasValue)
        {
            return configPatch.Size.Value;
        }
        if (hasThemeToken)
        {
            return themeToken.Size;
        }
        return LucideIconDefaults.Size;
    }

    private void ResolveStrokeSettings(out float strokeWidth, out bool absoluteStrokeWidth)
    {
        var explicitStrokeWidth = StrokeWidth;
        var explicitAbsolute = AbsoluteStrokeWidth;

        if (explicitStrokeWidth.HasValue && explicitAbsolute.HasValue)
        {
            strokeWidth = explicitStrokeWidth.Value;
            absoluteStrokeWidth = explicitAbsolute.Value;
            return;
        }

        ResolveTokenSources(out var localPatch, out var configPatch, out var hasThemeToken, out var themeToken);

        if (explicitStrokeWidth.HasValue)
        {
            strokeWidth = explicitStrokeWidth.Value;
        }
        else if (localPatch.StrokeWidth.HasValue)
        {
            strokeWidth = localPatch.StrokeWidth.Value;
        }
        else if (configPatch.StrokeWidth.HasValue)
        {
            strokeWidth = configPatch.StrokeWidth.Value;
        }
        else if (hasThemeToken)
        {
            strokeWidth = themeToken.StrokeWidth;
        }
        else
        {
            strokeWidth = LucideIconDefaults.StrokeWidth;
        }

        if (explicitAbsolute.HasValue)
        {
            absoluteStrokeWidth = explicitAbsolute.Value;
        }
        else if (localPatch.AbsoluteStrokeWidth.HasValue)
        {
            absoluteStrokeWidth = localPatch.AbsoluteStrokeWidth.Value;
        }
        else if (configPatch.AbsoluteStrokeWidth.HasValue)
        {
            absoluteStrokeWidth = configPatch.AbsoluteStrokeWidth.Value;
        }
        else if (hasThemeToken)
        {
            absoluteStrokeWidth = themeToken.AbsoluteStrokeWidth;
        }
        else
        {
            absoluteStrokeWidth = LucideIconDefaults.AbsoluteStrokeWidth;
        }
    }

    private void ResolveTokenSources(
        out LucideIconTokenPatch localPatch,
        out LucideIconTokenPatch configPatch,
        out bool hasThemeToken,
        out LucideIconToken themeToken)
    {
        var lp = TokenPatch;
        localPatch = lp.GetValueOrDefault();

        var cfg = Config;
        configPatch = cfg is not null ? cfg.Patch.Value : default;

        var themeSig = Theme ?? cfg?.Theme;
        if (themeSig is not null)
        {
            var alias = themeSig.Value.Alias;
            themeToken = LucideIconToken.FromAlias(in alias);
            hasThemeToken = true;
        }
        else
        {
            themeToken = default;
            hasThemeToken = false;
        }
    }

    private void InvokeOnClick() => _onClick?.Invoke();
}
