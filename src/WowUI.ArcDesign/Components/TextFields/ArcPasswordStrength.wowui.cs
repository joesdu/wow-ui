using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design password strength meter and requirement checklist (<c>ArcPasswordStrength.wowui</c> +
/// <c>ArcPasswordStrength.wowui.cs</c>) computing a deterministic <c>0..4</c> score, status label,
/// segmented strength bars, and live rule indicators.
/// </summary>
public partial class ArcPasswordStrength
{
    /// <summary>True when <see cref="Password"/> meets <see cref="MinLength"/>.</summary>
    public bool HasMinLength
    {
        get
        {
            var pwd = Password ?? string.Empty;
            var required = Math.Max(1, MinLength);
            return pwd.Length >= required;
        }
    }

    /// <summary>True when <see cref="Password"/> contains both uppercase and lowercase characters.</summary>
    public bool HasMixedCase
    {
        get
        {
            var pwd = Password ?? string.Empty;
            var hasUpper = false;
            var hasLower = false;
            for (var i = 0; i < pwd.Length; i++)
            {
                var ch = pwd[i];
                if (char.IsUpper(ch)) hasUpper = true;
                else if (char.IsLower(ch)) hasLower = true;
                if (hasUpper && hasLower) return true;
            }
            return false;
        }
    }

    /// <summary>True when <see cref="Password"/> contains at least one decimal digit.</summary>
    public bool HasDigit
    {
        get
        {
            var pwd = Password ?? string.Empty;
            for (var i = 0; i < pwd.Length; i++)
            {
                if (char.IsDigit(pwd[i])) return true;
            }
            return false;
        }
    }

    /// <summary>True when <see cref="Password"/> contains at least one non-alphanumeric symbol.</summary>
    public bool HasSymbol
    {
        get
        {
            var pwd = Password ?? string.Empty;
            for (var i = 0; i < pwd.Length; i++)
            {
                if (!char.IsLetterOrDigit(pwd[i])) return true;
            }
            return false;
        }
    }

    /// <summary>Computed password strength score in range <c>0..4</c>.</summary>
    public int Score
    {
        get
        {
            var pwd = Password ?? string.Empty;
            if (pwd.Length == 0) return 0;

            var passed = 0;
            if (HasMinLength) passed++;
            if (HasMixedCase) passed++;
            if (HasDigit) passed++;
            if (HasSymbol) passed++;

            if (passed == 0) return 1;
            if (!HasMinLength && passed > 2) return 2;
            return Math.Clamp(passed, 1, 4);
        }
    }

    /// <summary>Human-readable strength label matching <see cref="Score"/>.</summary>
    public string StrengthLabel => Score switch
    {
        0 => "Empty",
        1 => "Weak",
        2 => "Fair",
        3 => "Good",
        _ => "Strong"
    };

    /// <summary>Semantic <see cref="ArcStatus"/> corresponding to <see cref="Score"/>.</summary>
    public ArcStatus StrengthStatus => Score switch
    {
        0 => ArcStatus.Default,
        1 => ArcStatus.Danger,
        2 => ArcStatus.Warning,
        3 => ArcStatus.Info,
        _ => ArcStatus.Success
    };

    private string MinLengthRuleLabel
        => string.Create(CultureInfo.InvariantCulture, $"At least {Math.Max(1, MinLength)} characters");

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Password;
            _ = MinLength;
            if (arena.IsAlive(rootNode))
            {
                SyncSemantics(arena, rootNode);
            }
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
        var token = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Password strength",
            value: string.Create(CultureInfo.InvariantCulture, $"{StrengthLabel} ({Score}/4)"));
    }
}
