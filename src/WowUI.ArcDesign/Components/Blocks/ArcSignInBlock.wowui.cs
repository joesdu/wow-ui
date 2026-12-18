using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Complete sign-in form block (<c>ArcSignInBlock.wowui</c> + <c>ArcSignInBlock.wowui.cs</c>)
/// composing email and password fields, remember-me checkbox, forgot-password action,
/// SSO provider buttons, inline client validation, and loading state.
/// </summary>
public partial class ArcSignInBlock
{
    private readonly ArcScopedState<string?> _validationError = new(null);
    private readonly ArcScopedState<bool> _emailInvalid = new(false);
    private readonly ArcScopedState<bool> _passwordInvalid = new(false);

    /// <summary>Effective error text displayed in the alert banner (external <see cref="ErrorMessage"/> takes precedence over local validation).</summary>
    public string? EffectiveError => !string.IsNullOrWhiteSpace(ErrorMessage) ? ErrorMessage : _validationError.Value;

    private bool HasEmailError => _emailInvalid.Value;
    private bool HasPasswordError => _passwordInvalid.Value;

    /// <summary>Validates credentials and invokes <see cref="OnSignIn"/> when valid.</summary>
    public bool Submit()
    {
        if (Loading) return false;

        var email = (Email ?? string.Empty).Trim();
        var password = Password ?? string.Empty;

        if (!ArcBlockHelpers.IsValidEmail(email))
        {
            _emailInvalid.Value = true;
            _passwordInvalid.Value = false;
            _validationError.Value = "Please enter a valid email address.";
            return false;
        }

        if (string.IsNullOrEmpty(password))
        {
            _emailInvalid.Value = false;
            _passwordInvalid.Value = true;
            _validationError.Value = "Please enter your password.";
            return false;
        }

        _emailInvalid.Value = false;
        _passwordInvalid.Value = false;
        _validationError.Value = null;
        Email = email;
        OnSignIn?.Invoke(email, password, RememberMe);
        return true;
    }

    /// <summary>Invokes <see cref="OnForgotPassword"/> when not loading.</summary>
    public void TriggerForgotPassword()
    {
        if (Loading) return;
        OnForgotPassword?.Invoke();
    }

    /// <summary>Invokes <see cref="OnSsoClick"/> for <paramref name="provider"/> when not loading.</summary>
    public void TriggerSso(string provider)
    {
        if (Loading || string.IsNullOrWhiteSpace(provider)) return;
        OnSsoClick?.Invoke(provider);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _validationError.Attach(ref disposables);
        _emailInvalid.Attach(ref disposables);
        _passwordInvalid.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Loading;
            _ = EffectiveError;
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
            name: string.IsNullOrWhiteSpace(Title) ? "Sign in" : Title,
            helpText: EffectiveError,
            isEnabled: !Loading);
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

    private void HandleEmailChange(string next)
    {
        Email = next;
        if (_emailInvalid.Peek())
        {
            _emailInvalid.Value = false;
            _validationError.Value = null;
        }
    }

    private void HandlePasswordChange(string next)
    {
        Password = next;
        if (_passwordInvalid.Peek())
        {
            _passwordInvalid.Value = false;
            _validationError.Value = null;
        }
    }

    private void HandleRememberChange(bool next) => RememberMe = next;

    private void HandleSubmitClick()
    {
        _ = Submit();
    }

    private void HandleInputSubmit(string value)
    {
        _ = value;
        _ = Submit();
    }
}
