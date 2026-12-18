using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 blockchain address display component (<c>Web3Address.wowui</c> + <c>Web3Address.wowui.cs</c>)
/// supporting configurable middle ellipsis, custom formatters, hover tooltip metadata, and one-click full-address copy.
/// </summary>
public partial class Web3Address
{
    private readonly ScopedState<bool> _copied = new(false);
    private NodeId _textNode = NodeId.None;
    private NodeId _copyButtonNode = NodeId.None;

    /// <summary>Text node displaying the formatted address.</summary>
    public NodeId TextNode => _textNode;

    /// <summary>Copy trigger button node when <see cref="Copyable"/> is enabled.</summary>
    public NodeId CopyButtonNode => _copyButtonNode;

    /// <summary>True after <see cref="CopyAddress"/> has been invoked until <see cref="ResetCopiedState"/> is called.</summary>
    public bool HasCopied => _copied.Value;

    /// <summary>Formatted display string honoring <see cref="Format"/>, <see cref="Ellipsis"/>, <see cref="HeadChars"/>, and <see cref="TailChars"/>.</summary>
    public string DisplayText
    {
        get
        {
            var raw = Address ?? string.Empty;
            if (Format is not null)
            {
                return Format(raw);
            }
            return Ellipsis
                ? Web3Formatting.FormatAddress(raw, HeadChars, TailChars)
                : raw;
        }
    }

    /// <summary>Full address exposed as tooltip metadata when <see cref="Tooltip"/> is enabled, or <see langword="null"/>.</summary>
    public string? TooltipText => Tooltip ? (Address ?? string.Empty) : null;

    private string CopyLabel
    {
        get
        {
            var locale = Web3Context.GetLocale(MountedArena, RootNode);
            return HasCopied ? locale.Copied : locale.CopyAddress;
        }
    }

    /// <summary>Copies the full untruncated <see cref="Address"/> to <see cref="Clipboard"/> and invokes <see cref="OnCopy"/>.</summary>
    public bool CopyAddress()
    {
        var fullAddress = Address ?? string.Empty;
        if (fullAddress.Length == 0)
        {
            return false;
        }

        _ = Clipboard?.SetText(fullAddress);
        _copied.Value = true;
        OnCopy?.Invoke(fullAddress);
        return true;
    }

    /// <summary>Resets <see cref="HasCopied"/> back to <see langword="false"/>.</summary>
    public void ResetCopiedState() => _copied.Value = false;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _copied.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    /// <inheritdoc />
    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = Web3ThemeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleCopyClick() => CopyAddress();
}
