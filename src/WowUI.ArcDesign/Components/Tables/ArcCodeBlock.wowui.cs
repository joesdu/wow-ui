using System.Globalization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Styled monospace code display (<c>ArcCodeBlock.wowui</c> + <c>ArcCodeBlock.wowui.cs</c>)
/// with optional title, language pill badge, line numbers, and clipboard copy action.
/// </summary>
public partial class ArcCodeBlock
{
    internal sealed record CodeLineEntry(int Number, string NumberText, string Text);

    private readonly ArcScopedState<bool> _copied = new(false);
    private IClipboard? _explicitClipboard;

    /// <summary>Clipboard implementation invoked by <see cref="CopyCode"/> (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _explicitClipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTablesContentShared.DefaultClipboard;
        set => _explicitClipboard = value;
    }

    /// <summary>True after <see cref="CopyCode"/> succeeds until reset.</summary>
    public bool IsCopied => _copied.Value;

    /// <summary>Total number of rendered code lines.</summary>
    public int LineCount => CodeLines.Count;

    internal bool ShowHeader => !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Language) || ShowCopyButton;

    internal IReadOnlyList<CodeLineEntry> CodeLines
    {
        get
        {
            var raw = Code ?? string.Empty;
            if (raw.Length == 0)
            {
                return [new CodeLineEntry(1, "1", string.Empty)];
            }

            var normalized = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            var split = normalized.Split('\n');
            var entries = new CodeLineEntry[split.Length];
            var inv = CultureInfo.InvariantCulture;
            for (var i = 0; i < split.Length; i++)
            {
                var num = i + 1;
                entries[i] = new CodeLineEntry(num, num.ToString(inv), split[i]);
            }
            return entries;
        }
    }

    /// <summary>Copies <see cref="Code"/> to <see cref="Clipboard"/> and invokes <see cref="OnCopied"/>.</summary>
    public void CopyCode()
    {
        var text = Code ?? string.Empty;
        Clipboard.SetText(text);
        _copied.Value = true;
        OnCopied?.Invoke(text);
    }

    /// <summary>Resets the copied visual feedback state.</summary>
    public void ResetCopiedState() => _copied.Value = false;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _copied.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(
            ctx.Arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : (!string.IsNullOrEmpty(Language) ? $"{Language} Code Block" : "Code Block"));
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
