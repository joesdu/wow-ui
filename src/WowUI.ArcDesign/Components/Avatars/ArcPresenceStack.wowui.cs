using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Collaborator descriptor displayed inside <see cref="ArcPresenceStack"/>.</summary>
public sealed record ArcPresenceMember(
    string Key,
    string Name,
    string? Initials = null,
    string? ImageUrl = null,
    ArcPresenceStatus Status = ArcPresenceStatus.Online,
    string? Role = null,
    ColorRgba? BackgroundColor = null);

/// <summary>
/// Live collaborator presence stack (<c>ArcPresenceStack.wowui</c> + <c>ArcPresenceStack.wowui.cs</c>)
/// rendering overlapping clickable member avatars with presence dots, overflow count, and live online summary.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Matches official TKCode.Arc PresenceStack component name.")]
public partial class ArcPresenceStack
{
    internal readonly record struct PresenceEntry(ArcPresenceMember Member, EdgeInsets Margin);

    private readonly ArcScopedState<IReadOnlyList<ArcPresenceMember>> _members = new(Array.Empty<ArcPresenceMember>());

    /// <summary>Collaborators participating in the live session.</summary>
    public IReadOnlyList<ArcPresenceMember> Members
    {
        get => _members.Value;
        set => _members.Value = value ?? Array.Empty<ArcPresenceMember>();
    }

    /// <summary>Number of members currently marked <see cref="ArcPresenceStatus.Online"/>.</summary>
    public int OnlineCount
    {
        get
        {
            var src = _members.Value;
            var count = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].Status == ArcPresenceStatus.Online)
                {
                    count++;
                }
            }
            return count;
        }
    }

    /// <summary>Number of additional members beyond <see cref="MaxVisible"/>.</summary>
    public int OverflowCount
    {
        get
        {
            var src = _members.Value;
            var limit = Math.Max(0, MaxVisible);
            return src.Count > limit ? src.Count - limit : 0;
        }
    }

    /// <summary>Summary label displayed alongside the avatar stack.</summary>
    public string SummaryLabel => !string.IsNullOrWhiteSpace(Label)
        ? Label!
        : string.Create(CultureInfo.InvariantCulture, $"{OnlineCount} online");

    private string OverflowLabel => string.Create(CultureInfo.InvariantCulture, $"+{OverflowCount}");

    private float OverlapPx => Size switch
    {
        ArcAvatarSize.SM => 6f,
        ArcAvatarSize.LG => 10f,
        ArcAvatarSize.XL => 12f,
        _ => 8f
    };

    private EdgeInsets OverflowMargin =>
        VisibleEntries.Count > 0 ? new EdgeInsets(0f, 0f, 0f, -OverlapPx) : EdgeInsets.Zero;

    internal IReadOnlyList<PresenceEntry> VisibleEntries
    {
        get
        {
            var src = _members.Value;
            var count = Math.Min(src.Count, Math.Max(0, MaxVisible));
            if (count == 0) return Array.Empty<PresenceEntry>();

            var overlap = OverlapPx;
            var res = new PresenceEntry[count];
            for (var i = 0; i < count; i++)
            {
                var margin = i == 0 ? EdgeInsets.Zero : new EdgeInsets(0f, 0f, 0f, -overlap);
                res[i] = new PresenceEntry(src[i], margin);
            }
            return res;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _members.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _members.Value;
            _ = Label;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: SummaryLabel,
            value: string.Create(CultureInfo.InvariantCulture, $"{OnlineCount}/{_members.Peek().Count}"));
    }

    private void HandleMemberClick(ArcPresenceMember member) => OnMemberClick?.Invoke(member);
}
