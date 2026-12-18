using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Snapshot of user-selected cookie consent categories from <see cref="ArcCookieConsent"/>.</summary>
public readonly record struct ArcCookiePreferences(
    bool Essential,
    bool Analytics,
    bool Marketing);

/// <summary>
/// Arc Design cookie preference banner/card (<c>ArcCookieConsent.wowui</c> + <c>ArcCookieConsent.wowui.cs</c>)
/// providing Accept All, Essential Only, and an expandable category preference panel with Analytics and Marketing toggles.
/// </summary>
public partial class ArcCookieConsent
{
    private readonly ArcScopedState<bool> _managing = new(false);

    /// <summary>True when the granular preference toggle panel is expanded.</summary>
    public bool IsManaging => _managing.Value;

    /// <summary>Toggles visibility of the granular cookie preferences section.</summary>
    public void ToggleManage() => _managing.Value = !_managing.Value;

    /// <summary>Enables all cookie categories, hides the banner, and invokes <see cref="OnAcceptAll"/>.</summary>
    public void AcceptAll()
    {
        AnalyticsEnabled = true;
        MarketingEnabled = true;
        _managing.Value = false;
        Visible = false;
        OnAcceptAll?.Invoke();
    }

    /// <summary>Disables optional cookie categories, hides the banner, and invokes <see cref="OnAcceptEssential"/>.</summary>
    public void AcceptEssential()
    {
        AnalyticsEnabled = false;
        MarketingEnabled = false;
        _managing.Value = false;
        Visible = false;
        OnAcceptEssential?.Invoke();
    }

    /// <summary>Commits current toggle selections via <see cref="OnSavePreferences"/> and hides the banner.</summary>
    public void SavePreferences()
    {
        var prefs = new ArcCookiePreferences(
            Essential: true,
            Analytics: AnalyticsEnabled,
            Marketing: MarketingEnabled);
        _managing.Value = false;
        Visible = false;
        OnSavePreferences?.Invoke(prefs);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _managing.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Dialog,
                name: !string.IsNullOrEmpty(Title) ? Title : "Cookie preferences",
                helpText: Description,
                isHidden: !Visible);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMessageToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void ToggleAnalytics() => AnalyticsEnabled = !AnalyticsEnabled;
    private void ToggleMarketing() => MarketingEnabled = !MarketingEnabled;
}
