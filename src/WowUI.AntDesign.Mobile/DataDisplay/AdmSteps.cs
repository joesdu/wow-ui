using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Status state of an individual <see cref="AdmStep"/>.</summary>
public enum AdmStepStatus : byte
{
    /// <summary>Not yet reached.</summary>
    Wait = 0,

    /// <summary>Currently active step.</summary>
    Process = 1,

    /// <summary>Successfully completed step.</summary>
    Finish = 2,

    /// <summary>Failed or error step.</summary>
    Error = 3
}

/// <summary>Flow direction for <see cref="AdmSteps"/>.</summary>
public enum AdmStepsDirection : byte
{
    /// <summary>Horizontal progression bar.</summary>
    Horizontal = 0,

    /// <summary>Vertical timeline progression.</summary>
    Vertical = 1
}

/// <summary>
/// Step descriptor item consumed by <see cref="AdmSteps"/>.
/// </summary>
public sealed class AdmStep : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmStep"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmStep");

    /// <summary>Creates an empty <see cref="AdmStep"/>.</summary>
    public AdmStep()
    {
    }

    /// <summary>Creates a configured <see cref="AdmStep"/>.</summary>
    public AdmStep(string title, string? description = null, AdmStepStatus? status = null)
    {
        Title = title ?? string.Empty;
        Description = description;
        Status = status;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Step heading label.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Optional detail description.</summary>
    public string? Description { get; set; }

    /// <summary>Optional explicit status overriding automatic <see cref="AdmSteps.Current"/> derivation.</summary>
    public AdmStepStatus? Status { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-step-standalone")
           .FlexColumn()
           .Gap(4f)
           .Color(token.ColorText);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-step-standalone", b =>
        {
            b.Text(Title);
            if (!string.IsNullOrEmpty(Description))
            {
                b.Text(Description);
            }
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.ListItem, defaultNameGetter: () => Title);
    }
}

/// <summary>
/// Ant Design Mobile v5 Steps horizontal/vertical workflow progress indicator.
/// </summary>
public sealed class AdmSteps : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSteps"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSteps");

    private static readonly AdmStep[] EmptyItems = [];

    private int _current;
    private Signal<int>? _currentSig;

    private AdmStepsDirection _direction = AdmStepsDirection.Horizontal;
    private Signal<AdmStepsDirection>? _directionSig;

    private IReadOnlyList<AdmStep> _items = EmptyItems;
    private Signal<IReadOnlyList<AdmStep>>? _itemsSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Zero-based index of the active step.</summary>
    public int Current
    {
        get => _currentSig is not null ? _currentSig.Value : _current;
        set
        {
            var safe = Math.Max(0, value);
            if (_currentSig is not null) _currentSig.Value = safe;
            _current = safe;
        }
    }

    /// <summary>Horizontal or vertical step layout.</summary>
    public AdmStepsDirection Direction
    {
        get => _directionSig is not null ? _directionSig.Value : _direction;
        set
        {
            if (_directionSig is not null) _directionSig.Value = value;
            _direction = value;
        }
    }

    /// <summary>Ordered step items.</summary>
    public IReadOnlyList<AdmStep> Items
    {
        get => _itemsSig is not null ? _itemsSig.Value : _items;
        set
        {
            var next = value ?? EmptyItems;
            if (_itemsSig is not null) _itemsSig.Value = next;
            _items = next;
        }
    }

    /// <summary>Resolves the effective <see cref="AdmStepStatus"/> for the step at <paramref name="index"/>.</summary>
    public AdmStepStatus ResolveStepStatus(int index, AdmStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Status.HasValue)
        {
            return step.Status.Value;
        }

        if (index < Current) return AdmStepStatus.Finish;
        if (index == Current) return AdmStepStatus.Process;
        return AdmStepStatus.Wait;
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-steps")
           .FlexRow()
           .Width(CssLength.Percent(100f))
           .Padding(8f)
           .Gap(8f);

        css.Rule(".adm-steps-vertical")
           .FlexColumn()
           .Gap(12f);

        css.Rule(".adm-step")
           .FlexColumn()
           .AlignCenter()
           .FlexGrow(1f)
           .Gap(4f);

        css.Rule(".adm-step-vertical")
           .FlexRow()
           .AlignItems(1)
           .Gap(10f);

        css.Rule(".adm-step-dot")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(20f)
           .Height(20f)
           .BorderRadius(10f)
           .Background(token.ColorLight)
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS);

        css.Rule(".adm-step-dot-process")
           .Background(token.ColorPrimary);

        css.Rule(".adm-step-dot-finish")
           .Background(token.ColorPrimary);

        css.Rule(".adm-step-dot-error")
           .Background(token.ColorDanger);

        css.Rule(".adm-step-title")
           .FontSize(token.FontSizeMD)
           .FontWeight(500)
           .Color(token.ColorText);

        css.Rule(".adm-step-title-wait")
           .Color(token.ColorWeak);

        css.Rule(".adm-step-title-error")
           .Color(token.ColorDanger);

        css.Rule(".adm-step-desc")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _currentSig = new Signal<int>(Math.Max(0, _current), scheduler);
        _directionSig = new Signal<AdmStepsDirection>(_direction, scheduler);
        _itemsSig = new Signal<IReadOnlyList<AdmStep>>(_items, scheduler);

        var root = Ui.Div("adm-steps")
            .ClassWhen("adm-steps-vertical", () => Direction == AdmStepsDirection.Vertical)
            .Children(b =>
            {
                b.Dynamic(inner =>
                {
                    var items = Items;
                    var isVert = Direction == AdmStepsDirection.Vertical;
                    for (var i = 0; i < items.Count; i++)
                    {
                        var step = items[i];
                        var status = ResolveStepStatus(i, step);
                        var dotClass = status switch
                        {
                            AdmStepStatus.Process => "adm-step-dot adm-step-dot-process",
                            AdmStepStatus.Finish => "adm-step-dot adm-step-dot-finish",
                            AdmStepStatus.Error => "adm-step-dot adm-step-dot-error",
                            _ => "adm-step-dot"
                        };
                        var titleClass = status switch
                        {
                            AdmStepStatus.Wait => "adm-step-title adm-step-title-wait",
                            AdmStepStatus.Error => "adm-step-title adm-step-title-error",
                            _ => "adm-step-title"
                        };
                        var badgeLabel = status == AdmStepStatus.Finish
                            ? "\u2713"
                            : (i + 1).ToString(CultureInfo.InvariantCulture);

                        inner.Div(isVert ? "adm-step adm-step-vertical" : "adm-step", s =>
                        {
                            s.Div(dotClass, d => d.Text(badgeLabel));
                            s.Div(content =>
                            {
                                content.Text(step.Title).Class(titleClass);
                                if (!string.IsNullOrEmpty(step.Description))
                                {
                                    content.Text(step.Description).Class("adm-step-desc");
                                }
                            });
                        });
                    }
                });
                b.Slot();
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.List, defaultNameGetter: () => "Steps");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _currentSig = null;
        _directionSig = null;
        _itemsSig = null;
    }
}
