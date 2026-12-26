using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Diameter scale for <see cref="ArcAvatar"/>, <see cref="ArcAvatarGroup"/>, and <see cref="ArcPresenceStack"/>.</summary>
public enum ArcAvatarSize : byte
{
    SM = 0,
    MD = 1,
    LG = 2,
    XL = 3
}

/// <summary>Corner geometry for <see cref="ArcAvatar"/> (<c>RadiusPill</c> or <c>RadiusControl</c>).</summary>
public enum ArcAvatarShape : byte
{
    Circle = 0,
    Rounded = 1
}

/// <summary>Live presence status dot indicator for <see cref="ArcAvatar"/> and <see cref="ArcPresenceStack"/>.</summary>
public enum ArcPresenceStatus : byte
{
    None = 0,
    Online = 1,
    Busy = 2,
    Away = 3,
    Offline = 4
}

/// <summary>
/// User or entity avatar component (<c>ArcAvatar.wowui</c> + <c>ArcAvatar.wowui.cs</c>) supporting
/// initials derivation from <see cref="Name"/>, image URLs, Lucide icons, Circle/Rounded shapes,
/// four Compact-aware sizes, and live presence status indicator dots.
/// </summary>
public partial class ArcAvatar
{
    private readonly ArcScopedState<bool> _imageLoaded = new(false);
    private NodeId _frameNode = NodeId.None;
    private NodeId _imageNode = NodeId.None;
    private NodeId _boundImageNode = NodeId.None;
    private string? _boundImageUrl;

    /// <summary>Underlying <see cref="ElementTag.Image"/> node when <see cref="ImageUrl"/> is set, or <see cref="NodeId.None"/>.</summary>
    public NodeId ImageNode => _imageNode;

    /// <summary>True when <see cref="ImageUrl"/> has finished loading into <see cref="ImageNode"/>.</summary>
    public bool IsImageLoaded => _imageLoaded.Value;

    /// <summary>Resolved diameter/side length in logical pixels (automatically tightens in Compact density mode).</summary>
    public float EffectiveSizePx
    {
        get
        {
            var compact = CurrentTheme.Alias.Map.IsCompact;
            return Size switch
            {
                ArcAvatarSize.SM => compact ? 22f : 26f,
                ArcAvatarSize.LG => compact ? 34f : 40f,
                ArcAvatarSize.XL => compact ? 44f : 52f,
                _ => compact ? 28f : 32f
            };
        }
    }

    /// <summary>Resolved 1–2 character uppercase initials derived from <see cref="Initials"/> or <see cref="Name"/>.</summary>
    public string ResolvedInitials => ComputeInitials(Initials, Name);

    private float IconSizePx => MathF.Round(EffectiveSizePx * 0.50f);
    private float FontSizePx => MathF.Max(10f, MathF.Round(EffectiveSizePx * 0.38f));
    private float StatusDotSizePx => Math.Clamp(MathF.Round(EffectiveSizePx * 0.28f), 8f, 14f);

    /// <summary>Extracts 1–2 uppercase initials from explicit <paramref name="initials"/> or whitespace-separated <paramref name="name"/>.</summary>
    public static string ComputeInitials(string? initials, string? name)
    {
        if (!string.IsNullOrWhiteSpace(initials))
        {
            var trimmed = initials.Trim();
            return trimmed.Length <= 2
                ? trimmed.ToUpper(CultureInfo.InvariantCulture)
                : trimmed[..2].ToUpper(CultureInfo.InvariantCulture);
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            var single = parts[0];
            return single.Length <= 2
                ? single.ToUpper(CultureInfo.InvariantCulture)
                : single[..2].ToUpper(CultureInfo.InvariantCulture);
        }

        Span<char> chars = [char.ToUpper(parts[0][0], CultureInfo.InvariantCulture), char.ToUpper(parts[^1][0], CultureInfo.InvariantCulture)];
        return new string(chars);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _imageLoaded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(() =>
        {
            UnbindTrackedImage(arena);
            _imageLoaded.Value = false;
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Size;
            _ = BackgroundColor;
            _ = Name;
            _ = Initials;
            _ = ImageUrl;
            _ = StatusDot;
            _ = OnClick;
            SyncFrameInlineStyle(arena);
            SyncImageSource(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncFrameInlineStyle(arena);
        }));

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
        SyncFrameInlineStyle(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var label = !string.IsNullOrWhiteSpace(Name)
            ? Name
            : (!string.IsNullOrEmpty(ResolvedInitials) ? ResolvedInitials : "Avatar");
        var value = StatusDot != ArcPresenceStatus.None ? StatusDot.ToString() : null;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: OnClick is not null ? SemanticsRole.Button : SemanticsRole.Group,
            name: label,
            value: value,
            isEnabled: true,
            isFocusable: OnClick is not null);
    }

    private void SyncFrameInlineStyle(NodeArena arena)
    {
        if (_frameNode.IsNone || !arena.IsAlive(_frameNode)) return;
        var size = EffectiveSizePx;
        var decl = new StyleDeclaration
        {
            Width = size,
            Height = size
        };
        if (BackgroundColor.HasValue)
        {
            decl.Background = BackgroundColor.Value;
        }
        StyleResolver.SetInlineStyle(arena, _frameNode, decl);
    }

    private void SyncImageSource(NodeArena arena)
    {
        var src = ImageUrl;
        if (string.IsNullOrWhiteSpace(src) || _imageNode.IsNone || !arena.IsAlive(_imageNode))
        {
            UnbindTrackedImage(arena);
            _imageLoaded.Value = false;
            return;
        }

        var imageNode = _imageNode;
        if (!_boundImageNode.IsNone && _boundImageNode != imageNode)
        {
            NodeImageBinding.Unbind(arena, _boundImageNode);
            _boundImageNode = NodeId.None;
            _boundImageUrl = null;
        }

        var urlChanged = !string.Equals(_boundImageUrl, src, StringComparison.Ordinal);
        _boundImageNode = imageNode;
        _boundImageUrl = src;

        var syncLoaded = false;
        NodeImageBinding.BindSource(
            arena,
            imageNode,
            src,
            ImageFit.Cover,
            onLoaded: (_, _) =>
            {
                if (_boundImageNode != imageNode || !string.Equals(_boundImageUrl, src, StringComparison.Ordinal) || !arena.IsAlive(imageNode))
                {
                    return;
                }
                syncLoaded = true;
                _imageLoaded.Value = true;
            },
            onError: () =>
            {
                if (_boundImageNode != imageNode || !string.Equals(_boundImageUrl, src, StringComparison.Ordinal) || !arena.IsAlive(imageNode))
                {
                    return;
                }
                _imageLoaded.Value = false;
            });

        if (!syncLoaded)
        {
            if (urlChanged)
            {
                // Avoid leaving pixels from the previous avatar visible underneath fallback initials while loading.
                NodeImageBinding.TryGetPipeline(arena)?.ClearNodeImage(imageNode);
            }
            _imageLoaded.Value = false;
        }
    }

    private void UnbindTrackedImage(NodeArena arena)
    {
        if (!_boundImageNode.IsNone)
        {
            NodeImageBinding.Unbind(arena, _boundImageNode);
            _boundImageNode = NodeId.None;
        }
        _boundImageUrl = null;
    }

    private void HandleClick() => OnClick?.Invoke();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (OnClick is null) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            OnClick.Invoke();
        }
    }
}
