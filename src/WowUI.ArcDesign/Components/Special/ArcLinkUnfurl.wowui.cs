using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Rich link preview card (<c>ArcLinkUnfurl.wowui</c> + <c>ArcLinkUnfurl.wowui.cs</c>) displaying
/// a custom accent stripe, site favicon &amp; hostname, title, description, URL footer, and keyboard-accessible open callback.
/// </summary>
public partial class ArcLinkUnfurl
{
    private readonly ArcScopedState<int> _themeRev = new(0);

    /// <summary>Resolved site label using <see cref="SiteName"/> or the parsed hostname from <see cref="Url"/>.</summary>
    public string ResolvedSiteName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(SiteName)) return SiteName;
            return ExtractHost(Url);
        }
    }

    private ColorRgba ResolvedAccentColor
    {
        get
        {
            _ = _themeRev.Value;
            return AccentColor ?? CurrentArcToken.Accent;
        }
    }

    /// <summary>Opens the link by invoking <see cref="OnOpen"/> with <see cref="Url"/>.</summary>
    public void Open()
    {
        OnOpen?.Invoke(Url ?? string.Empty);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Url;
            _ = Title;
            _ = Description;
            _ = SiteName;
            _ = AccentColor;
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
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: !string.IsNullOrEmpty(Title) ? Title : ResolvedSiteName,
            value: Url,
            helpText: Description,
            isEnabled: true,
            isFocusable: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            Open();
        }
    }

    private static string ExtractHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Link";
        if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            return uri.Host;
        }
        return url.Trim();
    }
}
