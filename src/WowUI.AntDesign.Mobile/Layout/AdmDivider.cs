using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Horizontal placement of optional label text within <see cref="AdmDivider"/>.</summary>
public enum AdmDividerContentPosition : byte
{
    /// <summary>Centered between equal left and right hairline segments.</summary>
    Center = 0,

    /// <summary>Anchored near the left edge.</summary>
    Left = 1,

    /// <summary>Anchored near the right edge.</summary>
    Right = 2
}

/// <summary>Axis orientation of <see cref="AdmDivider"/>.</summary>
public enum AdmDividerDirection : byte
{
    /// <summary>Full-width horizontal hairline divider.</summary>
    Horizontal = 0,

    /// <summary>Inline vertical hairline divider.</summary>
    Vertical = 1
}

/// <summary>
/// Ant Design Mobile v5 Divider component supporting horizontal/vertical orientation and
/// left/center/right positioned label content.
/// </summary>
public sealed class AdmDivider : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmDivider"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmDivider");

    private AdmDividerContentPosition _contentPosition = AdmDividerContentPosition.Center;
    private Signal<AdmDividerContentPosition>? _positionSig;

    private AdmDividerDirection _direction = AdmDividerDirection.Horizontal;
    private Signal<AdmDividerDirection>? _directionSig;

    private string? _text;
    private Signal<string?>? _textSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Alignment of optional content text along a horizontal divider.</summary>
    public AdmDividerContentPosition ContentPosition
    {
        get => _positionSig is not null ? _positionSig.Value : _contentPosition;
        set
        {
            if (_positionSig is not null) _positionSig.Value = value;
            _contentPosition = value;
        }
    }

    /// <summary>Horizontal or vertical divider orientation.</summary>
    public AdmDividerDirection Direction
    {
        get => _directionSig is not null ? _directionSig.Value : _direction;
        set
        {
            if (_directionSig is not null) _directionSig.Value = value;
            _direction = value;
        }
    }

    /// <summary>Optional label text displayed inside a horizontal divider.</summary>
    public string? Text
    {
        get => _textSig is not null ? _textSig.Value : _text;
        set
        {
            if (_textSig is not null) _textSig.Value = value;
            _text = value;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-divider-horizontal")
           .FlexRow()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Margin(12f, 0f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-divider-line")
           .Height(token.HairlineWidth)
           .Background(token.ColorBorder)
           .FlexGrow(1f);

        css.Rule(".adm-divider-line-short")
           .Height(token.HairlineWidth)
           .Background(token.ColorBorder)
           .Width(24f);

        css.Rule(".adm-divider-content")
           .Padding(0f, 12f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-divider-vertical")
           .Width(token.HairlineWidth)
           .Height(14f)
           .Margin(0f, 8f)
           .Background(token.ColorBorder);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _positionSig = new Signal<AdmDividerContentPosition>(_contentPosition, scheduler);
        _directionSig = new Signal<AdmDividerDirection>(_direction, scheduler);
        _textSig = new Signal<string?>(_text, scheduler);

        var root = Ui.Div("adm-divider-root")
            .ClassWhen("adm-divider-horizontal", () => Direction == AdmDividerDirection.Horizontal)
            .ClassWhen("adm-divider-vertical", () => Direction == AdmDividerDirection.Vertical)
            .Children(b =>
            {
                b.Dynamic(inner =>
                {
                    if (Direction == AdmDividerDirection.Vertical)
                    {
                        return;
                    }

                    var hasContent = !string.IsNullOrEmpty(Text) || HasSlot();
                    if (!hasContent)
                    {
                        inner.Div("adm-divider-line");
                        return;
                    }

                    var pos = ContentPosition;
                    inner.Div(pos == AdmDividerContentPosition.Left ? "adm-divider-line-short" : "adm-divider-line");
                    inner.Div("adm-divider-content", content =>
                    {
                        if (!string.IsNullOrEmpty(Text))
                        {
                            content.Text(() => Text);
                        }
                        content.Slot();
                    });
                    inner.Div(pos == AdmDividerContentPosition.Right ? "adm-divider-line-short" : "adm-divider-line");
                });
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.None);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _positionSig = null;
        _directionSig = null;
        _textSig = null;
    }
}
