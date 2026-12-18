using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-tier subscription pricing comparison grid (<c>ArcPricingTableBlock.wowui</c> + <c>ArcPricingTableBlock.wowui.cs</c>)
/// featuring an <see cref="ArcBillingToggle"/> monthly/annual switch, recommended tier emphasis,
/// per-tier feature checklists, and tier selection callbacks.
/// </summary>
public partial class ArcPricingTableBlock
{
    internal sealed record IndexedFeature(int Index, string Text);

    internal sealed record IndexedTier(
        ArcPricingTier Tier,
        string FormattedPrice,
        string CadenceLabel,
        bool IsSelected,
        IndexedFeature[] Features);

    private static readonly ArcPricingTier[] DefaultTiers =
    [
        new(
            Id: "starter",
            Name: "Starter",
            Description: "Essential tools for solo builders and prototypes.",
            MonthlyPrice: 0m,
            AnnualPrice: 0m,
            Features: ["Up to 3 projects", "Community support", "Light & Dark themes"],
            Recommended: false,
            BadgeText: null,
            CtaText: "Start free"),
        new(
            Id: "pro",
            Name: "Pro",
            Description: "Production workflows for shipping product teams.",
            MonthlyPrice: 29m,
            AnnualPrice: 23m,
            Features: ["Unlimited projects", "Priority support", "Custom OKLCH brand tokens", "Native AOT kit"],
            Recommended: true,
            BadgeText: "Popular",
            CtaText: "Upgrade to Pro"),
        new(
            Id: "enterprise",
            Name: "Enterprise",
            Description: "Dedicated infrastructure, SSO, and compliance controls.",
            MonthlyPrice: 99m,
            AnnualPrice: 79m,
            Features: ["SAML SSO & SCIM", "Dedicated SLA", "Audit trails", "Custom theme advisory"],
            Recommended: false,
            BadgeText: null,
            CtaText: "Contact sales")
    ];

    private readonly ArcScopedState<string?> _selectedTierId = new(null);

    /// <summary>Identifier of the most recently selected pricing tier, if any.</summary>
    public string? SelectedTierId => _selectedTierId.Value;

    internal IndexedTier[] IndexedTiers
    {
        get
        {
            var src = Tiers is { Count: > 0 } ? Tiers : DefaultTiers;
            var annual = IsAnnual;
            var sym = string.IsNullOrEmpty(CurrencySymbol) ? "$" : CurrencySymbol;
            var sel = _selectedTierId.Value;
            var result = new IndexedTier[src.Count];

            for (var i = 0; i < src.Count; i++)
            {
                var tier = src[i];
                var amount = annual ? tier.AnnualPrice : tier.MonthlyPrice;
                var priceStr = string.Create(CultureInfo.InvariantCulture, $"{sym}{amount:0.##}");
                var cadence = amount <= 0m ? "/ forever" : (annual ? "/ mo billed annually" : "/ month");

                var srcFeats = tier.Features;
                IndexedFeature[] feats;
                if (srcFeats is null || srcFeats.Count == 0)
                {
                    feats = Array.Empty<IndexedFeature>();
                }
                else
                {
                    feats = new IndexedFeature[srcFeats.Count];
                    for (var j = 0; j < srcFeats.Count; j++)
                    {
                        feats[j] = new IndexedFeature(j, srcFeats[j]);
                    }
                }

                result[i] = new IndexedTier(
                    tier,
                    priceStr,
                    cadence,
                    string.Equals(tier.Id, sel, StringComparison.Ordinal),
                    feats);
            }

            return result;
        }
    }

    /// <summary>Selects <paramref name="tier"/> and invokes <see cref="OnSelectTier"/> with the active billing cycle.</summary>
    public void SelectTier(ArcPricingTier tier)
    {
        ArgumentNullException.ThrowIfNull(tier);
        _selectedTierId.Value = tier.Id;
        OnSelectTier?.Invoke(tier, IsAnnual);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedTierId.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = IsAnnual;
            _ = _selectedTierId.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(Title) ? "Pricing Table" : Title,
            value: IsAnnual ? "Annual" : "Monthly");
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleBillingChange(bool annual) => IsAnnual = annual;
}
