using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Subscription billing checkout block (<c>ArcBillingCheckoutBlock.wowui</c> + <c>ArcBillingCheckoutBlock.wowui.cs</c>)
/// combining <see cref="ArcBillingToggle"/> cycle switching, payment details inputs, automatic annual savings
/// calculation, order summary breakdown, and checkout validation.
/// </summary>
public partial class ArcBillingCheckoutBlock
{
    private readonly ArcScopedState<string> _cardholder = new(string.Empty);
    private readonly ArcScopedState<string> _cardNumber = new(string.Empty);
    private readonly ArcScopedState<string> _expiry = new(string.Empty);
    private readonly ArcScopedState<string> _cvc = new(string.Empty);
    private readonly ArcScopedState<string?> _errorText = new(null);
    private readonly ArcScopedState<bool> _emailError = new(false);
    private readonly ArcScopedState<bool> _confirmed = new(false);

    /// <summary>Effective total amount due, falling back to <see cref="AnnualPrice"/> or <see cref="MonthlyPrice"/> when <see cref="TotalDue"/> is zero.</summary>
    public decimal EffectiveTotalDue => TotalDue > 0m ? TotalDue : (IsAnnual ? AnnualPrice : MonthlyPrice);

    /// <summary>True once <see cref="SubmitCheckout"/> succeeds.</summary>
    public bool IsConfirmed => _confirmed.Value;

    private string CardholderName => _cardholder.Value;
    private string CardNumber => _cardNumber.Value;
    private string Expiry => _expiry.Value;
    private string Cvc => _cvc.Value;
    private string? ErrorText => _errorText.Value;
    private bool HasEmailError => _emailError.Value;

    private decimal AnnualSavingsAmount => Math.Max(0m, (MonthlyPrice * 12m) - AnnualPrice);
    private bool HasAnnualSavings => IsAnnual && AnnualSavingsAmount > 0m;

    private string SavingsBadgeText
    {
        get
        {
            var fullYear = MonthlyPrice * 12m;
            if (fullYear <= 0m || AnnualPrice >= fullYear) return "Annual";
            var pct = (int)Math.Round(((fullYear - AnnualPrice) / fullYear) * 100m, MidpointRounding.AwayFromZero);
            return pct > 0 ? string.Create(CultureInfo.InvariantCulture, $"Save {pct}%") : "Annual";
        }
    }

    private string PlanLineLabel => IsAnnual ? $"{PlanName} (12 months)" : $"{PlanName} (Monthly)";

    private string FormattedSubtotal => FormatMoney(IsAnnual ? MonthlyPrice * 12m : MonthlyPrice);
    private string FormattedSavings => $"-{FormatMoney(AnnualSavingsAmount)}";
    private string FormattedZeroTax => FormatMoney(0m);
    private string FormattedTotalDue => FormatMoney(EffectiveTotalDue);
    private string CheckoutButtonLabel => $"Pay {FormattedTotalDue}";

    /// <summary>Validates checkout email and submits the order via <see cref="OnCheckout"/>.</summary>
    public bool SubmitCheckout()
    {
        var email = (Email ?? string.Empty).Trim();
        if (!ArcBlockHelpers.IsValidEmail(email))
        {
            _emailError.Value = true;
            _confirmed.Value = false;
            _errorText.Value = "Please enter a valid receipt email address before completing checkout.";
            return false;
        }

        _emailError.Value = false;
        _errorText.Value = null;
        _confirmed.Value = true;
        Email = email;
        OnCheckout?.Invoke();
        return true;
    }

    private string FormatMoney(decimal amount)
    {
        var sym = string.IsNullOrEmpty(CurrencySymbol) ? "$" : CurrencySymbol;
        return string.Create(CultureInfo.InvariantCulture, $"{sym}{amount:0.##}");
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _cardholder.Attach(ref disposables);
        _cardNumber.Attach(ref disposables);
        _expiry.Attach(ref disposables);
        _cvc.Attach(ref disposables);
        _errorText.Attach(ref disposables);
        _emailError.Attach(ref disposables);
        _confirmed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = PlanName;
            _ = IsAnnual;
            _ = EffectiveTotalDue;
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
            name: $"Billing Checkout: {PlanName}",
            value: FormattedTotalDue);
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

    private void HandleCycleChange(bool isAnnual)
    {
        IsAnnual = isAnnual;
        _confirmed.Value = false;
    }

    private void HandleEmailChange(string next)
    {
        Email = next;
        _confirmed.Value = false;
        if (_emailError.Peek())
        {
            _emailError.Value = false;
            _errorText.Value = null;
        }
    }

    private void HandleCardholderChange(string next) => _cardholder.Value = next;
    private void HandleCardNumberChange(string next) => _cardNumber.Value = next;
    private void HandleExpiryChange(string next) => _expiry.Value = next;
    private void HandleCvcChange(string next) => _cvc.Value = next;

    private void HandleCheckoutClick()
    {
        _ = SubmitCheckout();
    }
}
