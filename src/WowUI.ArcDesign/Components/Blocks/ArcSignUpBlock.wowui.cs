using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Account registration form block (<c>ArcSignUpBlock.wowui</c> + <c>ArcSignUpBlock.wowui.cs</c>)
/// composing full name, email, password input, live <see cref="ArcPasswordStrength"/> meter,
/// terms acceptance checkbox, and submit validation.
/// </summary>
public partial class ArcSignUpBlock
{
    private readonly ArcScopedState<string?> _validationError = new(null);
    private readonly ArcScopedState<bool> _nameInvalid = new(false);
    private readonly ArcScopedState<bool> _emailInvalid = new(false);
    private readonly ArcScopedState<bool> _passwordInvalid = new(false);

    /// <summary>Effective error message shown in the banner (external <see cref="ErrorMessage"/> takes precedence).</summary>
    public string? EffectiveError => !string.IsNullOrWhiteSpace(ErrorMessage) ? ErrorMessage : _validationError.Value;

    private bool HasNameError => _nameInvalid.Value;
    private bool HasEmailError => _emailInvalid.Value;
    private bool HasPasswordError => _passwordInvalid.Value;

    /// <summary>Validates registration inputs and invokes <see cref="OnSignUp"/> when valid.</summary>
    public bool Submit()
    {
        var fullName = (FullName ?? string.Empty).Trim();
        var email = (Email ?? string.Empty).Trim();
        var password = Password ?? string.Empty;

        if (string.IsNullOrEmpty(fullName))
        {
            SetFieldError(nameErr: true, emailErr: false, passwordErr: false, "Please enter your full name.");
            return false;
        }

        if (!ArcBlockHelpers.IsValidEmail(email))
        {
            SetFieldError(nameErr: false, emailErr: true, passwordErr: false, "Please enter a valid work email address.");
            return false;
        }

        if (password.Length < 8)
        {
            SetFieldError(nameErr: false, emailErr: false, passwordErr: true, "Password must be at least 8 characters long.");
            return false;
        }

        if (!AcceptedTerms)
        {
            SetFieldError(nameErr: false, emailErr: false, passwordErr: false, "Please accept the Terms of Service to continue.");
            return false;
        }

        ClearValidation();
        FullName = fullName;
        Email = email;
        OnSignUp?.Invoke(fullName, email, password);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _validationError.Attach(ref disposables);
        _nameInvalid.Attach(ref disposables);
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
            _ = AcceptedTerms;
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
            name: string.IsNullOrWhiteSpace(Title) ? "Create account" : Title,
            helpText: EffectiveError);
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

    private void SetFieldError(bool nameErr, bool emailErr, bool passwordErr, string message)
    {
        _nameInvalid.Value = nameErr;
        _emailInvalid.Value = emailErr;
        _passwordInvalid.Value = passwordErr;
        _validationError.Value = message;
    }

    private void ClearValidation()
    {
        _nameInvalid.Value = false;
        _emailInvalid.Value = false;
        _passwordInvalid.Value = false;
        _validationError.Value = null;
    }

    private void HandleNameChange(string next)
    {
        FullName = next;
        if (_nameInvalid.Peek()) ClearValidation();
    }

    private void HandleEmailChange(string next)
    {
        Email = next;
        if (_emailInvalid.Peek()) ClearValidation();
    }

    private void HandlePasswordChange(string next)
    {
        Password = next;
        if (_passwordInvalid.Peek()) ClearValidation();
    }

    private void HandleTermsChange(bool next)
    {
        AcceptedTerms = next;
        if (next && _validationError.Peek() is not null) _validationError.Value = null;
    }

    private void HandleSubmitClick()
    {
        _ = Submit();
    }

    private void HandlePasswordSubmit(string value)
    {
        _ = value;
        _ = Submit();
    }
}
