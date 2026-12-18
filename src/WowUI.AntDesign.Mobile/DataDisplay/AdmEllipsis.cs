using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Truncation position for <see cref="AdmEllipsis"/>.</summary>
public enum AdmEllipsisDirection : byte
{
    /// <summary>Truncate at the end of the text.</summary>
    End = 0,

    /// <summary>Truncate at the start of the text.</summary>
    Start = 1,

    /// <summary>Truncate in the middle of the text.</summary>
    Middle = 2
}

/// <summary>
/// Ant Design Mobile v5 Ellipsis multi-line text truncation component with interactive expand/collapse toggle.
/// </summary>
public sealed class AdmEllipsis : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmEllipsis"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmEllipsis");

    private const int ApproximateCharsPerRow = 28;

    private string _content = string.Empty;
    private Signal<string>? _contentSig;

    private int _rows = 1;
    private Signal<int>? _rowsSig;

    private string? _expandText;
    private Signal<string?>? _expandTextSig;

    private string? _collapseText;
    private Signal<string?>? _collapseTextSig;

    private bool _expanded;
    private Signal<bool>? _expandedSig;

    private AdmEllipsisDirection _direction = AdmEllipsisDirection.End;
    private Signal<AdmEllipsisDirection>? _directionSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Full source text content.</summary>
    public string Content
    {
        get => _contentSig is not null ? _contentSig.Value : _content;
        set
        {
            var next = value ?? string.Empty;
            if (_contentSig is not null) _contentSig.Value = next;
            _content = next;
        }
    }

    /// <summary>Maximum visible line budget before truncating (default <c>1</c>).</summary>
    public int Rows
    {
        get => _rowsSig is not null ? _rowsSig.Value : _rows;
        set
        {
            var clamped = Math.Max(1, value);
            if (_rowsSig is not null) _rowsSig.Value = clamped;
            _rows = clamped;
        }
    }

    /// <summary>Optional expand action label (when non-empty, displays an interactive expand button).</summary>
    public string? ExpandText
    {
        get => _expandTextSig is not null ? _expandTextSig.Value : _expandText;
        set
        {
            if (_expandTextSig is not null) _expandTextSig.Value = value;
            _expandText = value;
        }
    }

    /// <summary>Optional collapse action label (when non-empty and expanded, displays a collapse button).</summary>
    public string? CollapseText
    {
        get => _collapseTextSig is not null ? _collapseTextSig.Value : _collapseText;
        set
        {
            if (_collapseTextSig is not null) _collapseTextSig.Value = value;
            _collapseText = value;
        }
    }

    /// <summary>Whether the full untruncated content is currently expanded.</summary>
    public bool Expanded
    {
        get => _expandedSig is not null ? _expandedSig.Value : _expanded;
        set
        {
            if (_expandedSig is not null) _expandedSig.Value = value;
            _expanded = value;
        }
    }

    /// <summary>Ellipsis insertion position (<see cref="AdmEllipsisDirection.End"/>, <see cref="AdmEllipsisDirection.Start"/>, or <see cref="AdmEllipsisDirection.Middle"/>).</summary>
    public AdmEllipsisDirection Direction
    {
        get => _directionSig is not null ? _directionSig.Value : _direction;
        set
        {
            if (_directionSig is not null) _directionSig.Value = value;
            _direction = value;
        }
    }

    /// <summary>Raised when the user toggles between expanded and collapsed states.</summary>
    public Action<bool>? OnExpandedChange { get; set; }

    /// <summary>True when <see cref="Content"/> exceeds the configured row budget.</summary>
    public bool IsOverflowing => Content.Length > Math.Max(1, Rows) * ApproximateCharsPerRow;

    /// <summary>Computes the currently displayed text string (full or truncated).</summary>
    public string DisplayedText
    {
        get
        {
            var text = Content;
            var limit = Math.Max(1, Rows) * ApproximateCharsPerRow;
            if (Expanded || text.Length <= limit)
            {
                return text;
            }

            return Direction switch
            {
                AdmEllipsisDirection.Start => string.Concat("...", text.AsSpan(text.Length - Math.Max(1, limit - 3))),
                AdmEllipsisDirection.Middle => BuildMiddleEllipsis(text, limit),
                _ => string.Concat(text.AsSpan(0, Math.Max(1, limit - 3)), "...")
            };
        }
    }

    /// <summary>Toggles <see cref="Expanded"/> and raises <see cref="OnExpandedChange"/>.</summary>
    public void Toggle()
    {
        var next = !Expanded;
        Expanded = next;
        OnExpandedChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-ellipsis")
           .FlexColumn()
           .Gap(4f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeBase)
           .LineHeight(1.5f);

        css.Rule(".adm-ellipsis-action")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(0f)
           .Color(token.ColorPrimary)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _contentSig = new Signal<string>(_content, scheduler);
        _rowsSig = new Signal<int>(Math.Max(1, _rows), scheduler);
        _expandTextSig = new Signal<string?>(_expandText, scheduler);
        _collapseTextSig = new Signal<string?>(_collapseText, scheduler);
        _expandedSig = new Signal<bool>(_expanded, scheduler);
        _directionSig = new Signal<AdmEllipsisDirection>(_direction, scheduler);

        var root = Ui.Div("adm-ellipsis", b =>
        {
            b.Text(() => DisplayedText);
            b.If(
                () => IsOverflowing && ((!Expanded && !string.IsNullOrEmpty(ExpandText)) || (Expanded && !string.IsNullOrEmpty(CollapseText))),
                () => Ui.Button(() => Expanded ? CollapseText : ExpandText)
                    .Class("adm-ellipsis-action")
                    .OnClick(Toggle));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Text, defaultNameGetter: () => DisplayedText);
    }

    private static string BuildMiddleEllipsis(string text, int limit)
    {
        var budget = Math.Max(2, limit - 3);
        var head = budget / 2;
        var tail = budget - head;
        return string.Concat(text.AsSpan(0, head), "...", text.AsSpan(text.Length - tail));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _contentSig = null;
        _rowsSig = null;
        _expandTextSig = null;
        _collapseTextSig = null;
        _expandedSig = null;
        _directionSig = null;
    }
}
