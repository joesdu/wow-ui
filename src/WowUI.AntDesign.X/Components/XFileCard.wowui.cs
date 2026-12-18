using System.Globalization;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X file attachment preview card (<c>XFileCard.wowui</c> + <c>XFileCard.wowui.cs</c>)
/// featuring human-readable byte formatting (<c>B</c>/<c>KB</c>/<c>MB</c>/<c>GB</c>), upload progress and
/// error status badges, click preview, and stop-propagated removal.
/// </summary>
public partial class XFileCard
{
    private static readonly XAttachmentItem EmptyItem = new(string.Empty, string.Empty);

    private NodeId _cardNode = NodeId.None;
    private NodeId _removeBtnNode = NodeId.None;

    /// <summary>Root file card container node.</summary>
    public NodeId CardNode => _cardNode;

    /// <summary>Remove button node when <see cref="Removable"/> is true, or <see cref="NodeId.None"/>.</summary>
    public NodeId RemoveButtonNode => _removeBtnNode;

    /// <summary>Formatted human-readable byte size string for <see cref="Item"/>.</summary>
    public string FormattedSize => FormatFileSize(EffectiveItem.SizeBytes);

    private XAttachmentItem EffectiveItem => Item ?? EmptyItem;

    private string StatusName => EffectiveItem.Status switch
    {
        XAttachmentStatus.Uploading => "uploading",
        XAttachmentStatus.Error => "error",
        _ => "done"
    };

    private string FileExtensionBadge
    {
        get
        {
            var name = EffectiveItem.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                return "FILE";
            }
            var dot = name.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < name.Length)
            {
                var ext = name[(dot + 1)..];
                if (ext.Length > 4)
                {
                    ext = ext[..4];
                }
                return ext.ToUpperInvariant();
            }
            return "FILE";
        }
    }

    private string MetaSummary
    {
        get
        {
            var item = EffectiveItem;
            var size = FormatFileSize(item.SizeBytes);
            if (item.Status == XAttachmentStatus.Uploading)
            {
                var pct = (int)MathF.Round(Math.Clamp(item.Percent, 0f, 100f));
                return string.Create(CultureInfo.InvariantCulture, $"{size} - {pct}%");
            }
            if (item.Status == XAttachmentStatus.Error)
            {
                var desc = !string.IsNullOrEmpty(item.Description) ? item.Description : "Error";
                return $"{size} - {desc}";
            }
            return !string.IsNullOrEmpty(item.Description) ? $"{size} - {item.Description}" : size;
        }
    }

    /// <summary>Formats a byte count into a human-readable invariant string using <c>B</c>, <c>KB</c>, <c>MB</c>, or <c>GB</c>.</summary>
    public static string FormatFileSize(long sizeBytes)
    {
        if (sizeBytes <= 0)
        {
            return "0 B";
        }
        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;

        if (sizeBytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sizeBytes} B");
        }
        if (sizeBytes < 1024L * 1024L)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sizeBytes / kb:0.#} KB");
        }
        if (sizeBytes < 1024L * 1024L * 1024L)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sizeBytes / mb:0.#} MB");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{sizeBytes / gb:0.##} GB");
    }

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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: EffectiveItem.Name,
                value: MetaSummary);
        }, scheduler));
        BindXThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = ResolveXToken(in theme, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void OnUnmounting()
    {
        _cardNode = NodeId.None;
        _removeBtnNode = NodeId.None;
        base.OnUnmounting();
    }

    private void HandleCardClick()
    {
        if (Item is not null)
        {
            OnClick?.Invoke(Item);
        }
    }

    private void HandleRemoveClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        if (Item is not null)
        {
            OnRemove?.Invoke(Item);
        }
    }
}
