using WowUI.Core;

namespace WowUI.Router;

/// <summary>How a navigation transition was initiated.</summary>
public enum NavigationTrigger : byte
{
    /// <summary>Initial router startup navigation.</summary>
    Initial = 0,

    /// <summary>Forward navigation pushing a new history entry.</summary>
    Push = 1,

    /// <summary>Navigation replacing the current history entry.</summary>
    Replace = 2,

    /// <summary>History back traversal.</summary>
    Back = 3,

    /// <summary>History forward traversal.</summary>
    Forward = 4,

    /// <summary>External navigation initiated by Browser <c>popstate</c>, deep link, or OS back button.</summary>
    External = 5
}

/// <summary>Outcome of a navigation guard evaluation.</summary>
public enum NavigationGuardOutcome : byte
{
    /// <summary>Allow navigation to continue.</summary>
    Allow = 0,

    /// <summary>Cancel navigation and remain on the current route.</summary>
    Cancel = 1,

    /// <summary>Redirect navigation to another target URL.</summary>
    Redirect = 2
}

/// <summary>Zero-allocation value result returned by activation and deactivation guards.</summary>
public readonly record struct NavigationGuardResult(
    NavigationGuardOutcome Outcome,
    string? RedirectUrl = null,
    bool ReplaceHistory = true,
    string? Reason = null)
{
    /// <summary>Allows the navigation to proceed.</summary>
    public static NavigationGuardResult Allow() => new(NavigationGuardOutcome.Allow);

    /// <summary>Cancels the navigation with an optional diagnostic <paramref name="reason"/>.</summary>
    public static NavigationGuardResult Cancel(string? reason = null)
        => new(NavigationGuardOutcome.Cancel, Reason: reason);

    /// <summary>Redirects the navigation to <paramref name="targetUrl"/>.</summary>
    public static NavigationGuardResult Redirect(string targetUrl, bool replaceHistory = true, string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetUrl);
        return new(NavigationGuardOutcome.Redirect, RedirectUrl: targetUrl, ReplaceHistory: replaceHistory, Reason: reason);
    }
}

/// <summary>Immutable context supplied to activation, deactivation, and global navigation guards.</summary>
public sealed class NavigationContext
{
    internal NavigationContext(
        RouteMatch from,
        RouteMatch to,
        NavigationTrigger trigger,
        IServiceProvider? services,
        CancellationToken cancellationToken)
    {
        From = from;
        To = to;
        Trigger = trigger;
        Services = services;
        CancellationToken = cancellationToken;
    }

    /// <summary>Currently active route match being left.</summary>
    public RouteMatch From { get; }

    /// <summary>Target route match being entered.</summary>
    public RouteMatch To { get; }

    /// <summary>Origin of this navigation attempt.</summary>
    public NavigationTrigger Trigger { get; }

    /// <summary>Optional application <see cref="IServiceProvider"/>.</summary>
    public IServiceProvider? Services { get; }

    /// <summary>Cancellation token triggered if navigation is superseded or cancelled.</summary>
    public CancellationToken CancellationToken { get; }
}

/// <summary>Guard evaluated before entering a route (for example authentication or permission checks).</summary>
public interface IRouteCanActivateGuard
{
    /// <summary>Evaluates whether navigation into the guarded route should proceed, cancel, or redirect.</summary>
    ValueTask<NavigationGuardResult> CanActivateAsync(NavigationContext context);
}

/// <summary>Guard evaluated before leaving a route (for example dirty-form confirmation).</summary>
public interface IRouteCanDeactivateGuard
{
    /// <summary>Evaluates whether navigation away from the guarded route and <paramref name="activeComponent"/> should proceed.</summary>
    ValueTask<NavigationGuardResult> CanDeactivateAsync(NavigationContext context, WowComponent? activeComponent);
}

/// <summary>
/// Optional contract implemented directly by a mounted page or layout <see cref="WowComponent"/> to veto or confirm
/// leaving the active route (for example unsaved form changes).
/// </summary>
public interface ICanDeactivateAware
{
    /// <summary>Evaluates whether this component permits navigating away.</summary>
    ValueTask<NavigationGuardResult> CanDeactivateAsync(NavigationContext context);
}

internal sealed class DelegateCanActivateGuard(Func<NavigationContext, ValueTask<NavigationGuardResult>> callback) : IRouteCanActivateGuard
{
    public ValueTask<NavigationGuardResult> CanActivateAsync(NavigationContext context) => callback(context);
}

internal sealed class DelegateCanDeactivateGuard(Func<NavigationContext, WowComponent?, ValueTask<NavigationGuardResult>> callback) : IRouteCanDeactivateGuard
{
    public ValueTask<NavigationGuardResult> CanDeactivateAsync(NavigationContext context, WowComponent? activeComponent)
        => callback(context, activeComponent);
}
