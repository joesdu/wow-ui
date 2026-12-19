using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Rate star-rating control supporting half-star precision, clear-on-retap, and read-only display.
/// </summary>
public sealed class AdmRate : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmRate"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmRate");

    private int _count = 5;
    private Signal<int>? _countSig;

    private float _value;
    private Signal<float>? _valueSig;

    private bool _allowHalf;
    private Signal<bool>? _allowHalfSig;

    private bool _allowClear = true;
    private Signal<bool>? _allowClearSig;

    private bool _readOnly;
    private Signal<bool>? _readOnlySig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Total number of stars (default <c>5</c>).</summary>
    public int Count
    {
        get => _countSig is not null ? _countSig.Value : _count;
        set
        {
            var safe = Math.Clamp(value, 1, 20);
            if (_countSig is not null) _countSig.Value = safe;
            _count = safe;
        }
    }

    /// <summary>Current rating value in <c>[0, Count]</c>.</summary>
    public float Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var clamped = NormalizeValue(value);
            if (_valueSig is not null) _valueSig.Value = clamped;
            _value = clamped;
        }
    }

    /// <summary>Allows 0.5-star increments when true.</summary>
    public bool AllowHalf
    {
        get => _allowHalfSig is not null ? _allowHalfSig.Value : _allowHalf;
        set
        {
            if (_allowHalfSig is not null) _allowHalfSig.Value = value;
            _allowHalf = value;
        }
    }

    /// <summary>When true, tapping the currently selected star value resets rating to <c>0</c>.</summary>
    public bool AllowClear
    {
        get => _allowClearSig is not null ? _allowClearSig.Value : _allowClear;
        set
        {
            if (_allowClearSig is not null) _allowClearSig.Value = value;
            _allowClear = value;
        }
    }

    /// <summary>When true, disables interactive rating updates.</summary>
    public bool ReadOnly
    {
        get => _readOnlySig is not null ? _readOnlySig.Value : _readOnly;
        set
        {
            if (_readOnlySig is not null) _readOnlySig.Value = value;
            _readOnly = value;
        }
    }

    /// <summary>Raised whenever <see cref="Value"/> changes interactively.</summary>
    public Action<float>? OnChange { get; set; }

    /// <summary>Applies a user tap selection for <paramref name="starValue"/> honoring <see cref="AllowHalf"/> and <see cref="AllowClear"/>.</summary>
    public void SelectValue(float starValue)
    {
        if (ReadOnly) return;

        var normalized = NormalizeValue(starValue);
        if (AllowClear && MathF.Abs(Value - normalized) < 0.001f)
        {
            normalized = 0f;
        }

        if (MathF.Abs(Value - normalized) < 0.001f)
        {
            return;
        }

        Value = normalized;
        OnChange?.Invoke(normalized);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-rate")
           .FlexRow()
           .AlignCenter()
           .Gap(4f);

        css.Rule(".adm-rate-star")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(28f)
           .Height(28f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorLight);

        css.Rule(".adm-rate-star-active")
           .Color(ColorRgba.FromHex("#FFD21E"));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _countSig = new Signal<int>(_count, scheduler);
        _valueSig = new Signal<float>(_value, scheduler);
        _allowHalfSig = new Signal<bool>(_allowHalf, scheduler);
        _allowClearSig = new Signal<bool>(_allowClear, scheduler);
        _readOnlySig = new Signal<bool>(_readOnly, scheduler);

        var root = Ui.Div("adm-rate", b =>
        {
            b.Dynamic(inner =>
            {
                var count = Count;
                var val = Value;
                var halfEnabled = AllowHalf;
                inner.Repeat(count, i =>
                {
                    var starNumber = i + 1;
                    var isFull = val >= starNumber - 0.001f;
                    var isHalf = halfEnabled && !isFull && val >= starNumber - 0.5f;
                    var btnRef = new NodeRef();
                    var btn = Ui.Button()
                        .Ref(btnRef)
                        .Class(isFull ? "adm-rate-star adm-rate-star-active" : "adm-rate-star")
                        .OnClick((RoutedEvent evt) =>
                        {
                            if (halfEnabled && MountedArena is { } arena && !btnRef.Current.IsNone && arena.IsAlive(btnRef.Current) && evt.PointerX > 0f)
                            {
                                var box = OverlayPositioner.ComputeNodeViewportRect(arena, btnRef.Current);
                                if (box.Width > 1f && evt.PointerX < box.X + box.Width * 0.5f)
                                {
                                    SelectValue(starNumber - 0.5f);
                                    return;
                                }
                            }
                            SelectValue(starNumber);
                        });

                    if (isHalf)
                    {
                        btn.Child(Ui.Component(() => new AdmHalfStarIcon()));
                    }
                    else
                    {
                        btn.Child(Ui.Component(() => new AdmIcon
                        {
                            Name = isFull ? AdmIconName.StarFill : AdmIconName.StarOutline,
                            Size = 22f
                        }));
                    }

                    return btn;
                });
            });
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => "Rate",
            valueGetter: () => Value.ToString("0.#", CultureInfo.InvariantCulture));
    }

    private float NormalizeValue(float raw)
    {
        if (!float.IsFinite(raw)) return 0f;
        var clamped = Math.Clamp(raw, 0f, Count);
        return AllowHalf
            ? MathF.Round(clamped * 2f, MidpointRounding.AwayFromZero) * 0.5f
            : MathF.Round(clamped, MidpointRounding.AwayFromZero);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _countSig = null;
        _valueSig = null;
        _allowHalfSig = null;
        _allowClearSig = null;
        _readOnlySig = null;
    }

    /// <summary>Half-star composite icon overlaying a left-clipped gold <see cref="AdmIconName.StarFill"/> onto a muted <see cref="AdmIconName.StarOutline"/>.</summary>
    private sealed class AdmHalfStarIcon : AdmComponentBase
    {
        public static readonly ComponentStyleKey HalfStarKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmHalfStarIcon");

        private readonly NodeRef _clipRef = new();

        public override ComponentStyleKey StyleKey => HalfStarKey;

        protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
        {
            css.Rule(".adm-rate-half-wrap")
               .FlexRow()
               .AlignCenter()
               .JustifyCenter()
               .Width(22f)
               .Height(22f)
               .Color(token.ColorLight);

            css.Rule(".adm-rate-half-clip")
               .FlexRow()
               .AlignCenter()
               .Width(11f)
               .Height(22f)
               .Color(ColorRgba.FromHex("#FFD21E"));
        }

        protected override UiNode Render()
        {
            var root = Ui.Div("adm-rate-half-wrap", b =>
            {
                b.Component(() => new AdmIcon { Name = AdmIconName.StarOutline, Size = 22f });
                b.Div("adm-rate-half-clip", clip =>
                {
                    clip.Component(() => new AdmIcon { Name = AdmIconName.StarFill, Size = 22f })
                        .Bind(_ => { });
                }).Ref(_clipRef);
            });
            return ConfigureRoot(root, defaultRole: SemanticsRole.None);
        }

        protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
        {
            if (arena.IsAlive(rootNode))
            {
                LayoutStyleTable.Edit(arena, rootNode).Position = PositionType.Relative;
            }
            var clip = _clipRef.Current;
            if (!clip.IsNone && arena.IsAlive(clip))
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, clip);
                ext.Position = PositionType.Absolute;
                ext.InsetLeft = LayoutLength.Px(0f);
                ext.InsetTop = LayoutLength.Px(0f);
                ext.SetOverflow(OverflowMode.Hidden);
                var fillChild = arena.GetTopology(clip).FirstChild;
                if (!fillChild.IsNone && arena.IsAlive(fillChild))
                {
                    ref var fExt = ref LayoutStyleTable.Edit(arena, fillChild);
                    fExt.HasFlexShrink = true;
                    fExt.FlexShrink = 0f;
                }
            }
        }
    }
}
