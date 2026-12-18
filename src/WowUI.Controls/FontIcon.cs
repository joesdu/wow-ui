using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Controls;

/// <summary>
/// Declarative icon-font glyph component (<see cref="ElementTag.Text"/>) compatible with both
/// <c>.wowui</c> templates (<c>&lt;FontIcon FontFamily="FluentIcons" Glyph="\uE74E" Size={18} /&gt;</c>)
/// and pure C# declarative trees (<see cref="Ui.Component{TComponent}(Func{TComponent})"/>).
/// All visual parameters use mount-scoped lazy <see cref="Signal{T}"/> backing so instances can be
/// constructed and initialized safely before entering a <see cref="ReactiveScheduler"/> scope.
/// </summary>
public sealed class FontIcon : DeclarativeComponent
{
    private static string? s_defaultFontFamily;

    private string? _fontFamily;
    private Signal<string?>? _fontFamilySig;

    private string _glyph = string.Empty;
    private Signal<string>? _glyphSig;

    private float _size = 16f;
    private Signal<float>? _sizeSig;

    private ColorRgba? _color;
    private Signal<ColorRgba?>? _colorSig;

    private int _fontWeight = 400;
    private Signal<int>? _fontWeightSig;

    private float _rotate;
    private Signal<float>? _rotateSig;

    private string? _className;
    private Signal<string?>? _classNameSig;

    private Action? _onClick;
    private Signal<Action?>? _onClickSig;

    /// <summary>
    /// Thread-safe global fallback CSS <c>font-family</c> applied when an instance's <see cref="FontFamily"/>
    /// is <see langword="null"/> or whitespace.
    /// </summary>
    public static string? DefaultFontFamily
    {
        get => Volatile.Read(ref s_defaultFontFamily);
        set => Volatile.Write(ref s_defaultFontFamily, value);
    }

    /// <summary>
    /// CSS <c>font-family</c> used to shape <see cref="Glyph"/>. Falls back to <see cref="DefaultFontFamily"/>
    /// when <see langword="null"/> or whitespace, or inherits CSS <c>font-family</c> when both are unset.
    /// </summary>
    public string? FontFamily
    {
        get => _fontFamilySig is not null ? _fontFamilySig.Value : _fontFamily;
        set
        {
            if (_fontFamilySig is not null)
            {
                _fontFamilySig.Value = value;
            }
            _fontFamily = value;
        }
    }

    /// <summary>Unicode glyph string rendered from the icon font (e.g. <c>"\uE74E"</c>).</summary>
    public string Glyph
    {
        get => _glyphSig is not null ? _glyphSig.Value : _glyph;
        set
        {
            var normalized = value ?? string.Empty;
            if (_glyphSig is not null)
            {
                _glyphSig.Value = normalized;
            }
            _glyph = normalized;
        }
    }

    /// <summary>Icon size in logical pixels applied to font-size, width, and height (default <c>16</c>).</summary>
    public float Size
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

    /// <summary>Optional foreground color override; when <see langword="null"/>, inherits ancestor CSS <c>color</c>.</summary>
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

    /// <summary>CSS font-weight (100..900, default <c>400</c>).</summary>
    public int FontWeight
    {
        get => _fontWeightSig is not null ? _fontWeightSig.Value : _fontWeight;
        set
        {
            if (_fontWeightSig is not null)
            {
                _fontWeightSig.Value = value;
            }
            _fontWeight = value;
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

    /// <summary>Optional space-separated CSS class names applied to the rendered icon element.</summary>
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

    /// <summary>Optional click callback invoked when the icon receives an <see cref="EventKind.Click"/> event.</summary>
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
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        InitializeSignals(scheduler);

        return Ui.Element(ElementTag.Text, "FontIcon")
            .Text(() => Glyph)
            .StyleWhen(s =>
            {
                var explicitFamily = FontFamily;
                var resolvedFamily = !string.IsNullOrWhiteSpace(explicitFamily) ? explicitFamily : DefaultFontFamily;
                if (!string.IsNullOrWhiteSpace(resolvedFamily))
                {
                    s.FontFamily(resolvedFamily);
                }

                var rawSize = Size;
                var resolvedSize = float.IsFinite(rawSize) && rawSize >= 0f ? rawSize : 16f;
                s.FontSize(resolvedSize)
                 .FontWeight(FontWeight)
                 .LineHeight(1f)
                 .Width(resolvedSize)
                 .Height(resolvedSize);

                var color = Color;
                if (color.HasValue)
                {
                    s.Color(color.Value);
                }

                var rotate = Rotate;
                if (float.IsFinite(rotate) && rotate != 0f)
                {
                    s.Declaration.RotationDeg = rotate;
                }
            })
            .OnMount((NodeArena arena, NodeId node, ref DisposableBag disposables, ReactiveScheduler mountScheduler) =>
            {
                // Register signal teardown first so LIFO disposal tears down effects before detaching signals.
                disposables.Add(new ActionDisposable(ClearSignals));

                BindDynamicClassName(arena, node, ref disposables, mountScheduler, () => ClassName);
                BindDynamicClick(arena, node, ref disposables, mountScheduler, () => OnClick, InvokeOnClick);
            });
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

    private void InitializeSignals(ReactiveScheduler scheduler)
    {
        _fontFamilySig = new Signal<string?>(_fontFamily, scheduler);
        _glyphSig = new Signal<string>(_glyph, scheduler);
        _sizeSig = new Signal<float>(_size, scheduler);
        _colorSig = new Signal<ColorRgba?>(_color, scheduler);
        _fontWeightSig = new Signal<int>(_fontWeight, scheduler);
        _rotateSig = new Signal<float>(_rotate, scheduler);
        _classNameSig = new Signal<string?>(_className, scheduler);
        _onClickSig = new Signal<Action?>(_onClick, scheduler);
    }

    private void ClearSignals()
    {
        _fontFamilySig = null;
        _glyphSig = null;
        _sizeSig = null;
        _colorSig = null;
        _fontWeightSig = null;
        _rotateSig = null;
        _classNameSig = null;
        _onClickSig = null;
    }

    private void InvokeOnClick() => _onClick?.Invoke();

    internal static void BindDynamicClassName(
        NodeArena arena,
        NodeId node,
        ref DisposableBag disposables,
        ReactiveScheduler scheduler,
        Func<string?> classNameGetter)
    {
        ushort[]? prevClasses = null;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(node))
            {
                return;
            }

            if (prevClasses is not null)
            {
                for (var i = 0; i < prevClasses.Length; i++)
                {
                    arena.ToggleClass(node, prevClasses[i], false);
                }
                prevClasses = null;
            }

            var cls = classNameGetter();
            if (string.IsNullOrWhiteSpace(cls))
            {
                return;
            }

            var parts = cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return;
            }

            prevClasses = new ushort[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                var atom = CssAtomRegistry.Intern(parts[i]);
                prevClasses[i] = atom;
                arena.ToggleClass(node, atom, true);
            }
        }, scheduler));
    }

    internal static void BindDynamicClick(
        NodeArena arena,
        NodeId node,
        ref DisposableBag disposables,
        ReactiveScheduler scheduler,
        Func<Action?> onClickGetter,
        Action invokeCurrent)
    {
        Action<RoutedEvent> clickWrapper = _ => invokeCurrent();
        var clickAttached = false;

        // Register listener detachment before the effect so LIFO disposal stops the effect first.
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

            var hasClick = onClickGetter() is not null;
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
    }
}
