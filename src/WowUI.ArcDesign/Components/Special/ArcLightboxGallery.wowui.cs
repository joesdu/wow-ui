using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Thumbnail gallery with expandable lightbox preview (<c>ArcLightboxGallery.wowui</c> + <c>ArcLightboxGallery.wowui.cs</c>)
/// supporting direct open at index, wrapping Previous/Next navigation, zoom controls, and keyboard shortcuts.
/// </summary>
public partial class ArcLightboxGallery
{
    internal readonly record struct GalleryThumbView(int Index, bool Active, ColorRgba TileBg, ArcGalleryPhoto Photo);

    private readonly ArcScopedState<float> _zoomLevel = new(1f);
    private readonly ArcScopedState<int> _themeRev = new(0);

    /// <summary>Current lightbox preview zoom multiplier clamped to <c>[0.5, 3.0]</c>.</summary>
    public float ZoomLevel => _zoomLevel.Value;

    /// <summary>Normalized active photo index, or <c>-1</c> when <see cref="Items"/> is empty.</summary>
    public int NormalizedActiveIndex
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return -1;
            var mod = ActiveIndex % items.Count;
            return mod < 0 ? mod + items.Count : mod;
        }
    }

    /// <summary>Currently active photo descriptor, or <see langword="null"/> when empty.</summary>
    public ArcGalleryPhoto? ActivePhoto
    {
        get
        {
            var items = Items;
            var idx = NormalizedActiveIndex;
            return items is not null && (uint)idx < (uint)items.Count ? items[idx] : null;
        }
    }

    private bool HasActivePhoto => ActivePhoto is not null;
    private string ActivePhotoTitle => ActivePhoto?.Title ?? string.Empty;
    private string? ActivePhotoUrl => ActivePhoto?.ImageUrl;
    private string? ActivePhotoCaption => ActivePhoto?.Caption;

    private string CounterLabel
    {
        get
        {
            var count = Items?.Count ?? 0;
            if (count == 0) return "0 / 0";
            return string.Create(CultureInfo.InvariantCulture, $"{NormalizedActiveIndex + 1} / {count}");
        }
    }

    private string ZoomLabel => string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(_zoomLevel.Value * 100f):0}%");

    private ColorRgba ActivePhotoBg
    {
        get
        {
            _ = _themeRev.Value;
            var photo = ActivePhoto;
            var g = CurrentArcToken;
            if (photo?.AccentColor is { } c)
            {
                return ArcOklch.WithAlpha(c, g.IsDark ? 0.24 : 0.16);
            }
            return g.SurfaceRaised;
        }
    }

    internal GalleryThumbView[] ThumbViews
    {
        get
        {
            _ = _themeRev.Value;
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<GalleryThumbView>();

            var active = NormalizedActiveIndex;
            var token = ResolveCurrentSpecialToken();
            var arr = new GalleryThumbView[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                var p = items[i];
                var baseColor = p.AccentColor ?? token.ResolveSeriesColor(i);
                var bg = ArcOklch.WithAlpha(baseColor, token.IsDark ? 0.20 : 0.13);
                arr[i] = new GalleryThumbView(i, i == active, bg, p);
            }
            return arr;
        }
    }

    /// <summary>Opens the lightbox preview at zero-based photo <paramref name="index"/>.</summary>
    public void OpenAt(int index)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;
        var mod = index % items.Count;
        if (mod < 0) mod += items.Count;
        ActiveIndex = mod;
        _zoomLevel.Value = 1f;
        LightboxOpen = true;
    }

    /// <summary>Closes the lightbox preview and resets zoom to <c>1.0</c>.</summary>
    public void CloseLightbox()
    {
        LightboxOpen = false;
        _zoomLevel.Value = 1f;
    }

    /// <summary>Advances to the next photo in <see cref="Items"/> (wrapping around).</summary>
    public void Next()
    {
        var items = Items;
        if (items is null || items.Count == 0) return;
        ActiveIndex = (NormalizedActiveIndex + 1) % items.Count;
        _zoomLevel.Value = 1f;
    }

    /// <summary>Moves to the previous photo in <see cref="Items"/> (wrapping around).</summary>
    public void Previous()
    {
        var items = Items;
        if (items is null || items.Count == 0) return;
        ActiveIndex = (NormalizedActiveIndex - 1 + items.Count) % items.Count;
        _zoomLevel.Value = 1f;
    }

    /// <summary>Increases preview zoom by <c>+25%</c> up to <c>300%</c>.</summary>
    public void ZoomIn() => _zoomLevel.Value = Math.Clamp(_zoomLevel.Peek() + 0.25f, 0.5f, 3f);

    /// <summary>Decreases preview zoom by <c>-25%</c> down to <c>50%</c>.</summary>
    public void ZoomOut() => _zoomLevel.Value = Math.Clamp(_zoomLevel.Peek() - 0.25f, 0.5f, 3f);

    /// <summary>Resets preview zoom back to <c>100%</c>.</summary>
    public void ResetZoom() => _zoomLevel.Value = 1f;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _zoomLevel.Attach(ref disposables);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Items;
            _ = ActiveIndex;
            _ = LightboxOpen;
            _ = _zoomLevel.Value;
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
        var val = LightboxOpen ? string.Concat("Open ", CounterLabel) : CounterLabel;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: LightboxOpen ? SemanticsRole.Dialog : SemanticsRole.Group,
            name: "Lightbox Gallery",
            value: val,
            isEnabled: true);
    }

    private ArcSpecialToken ResolveCurrentSpecialToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcSpecialToken.FromTheme(in theme, cfg, out _);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (!LightboxOpen) return;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Escape:
                CloseLightbox();
                evt.PreventDefault();
                break;
            case VirtualKey.Right:
                Next();
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
                Previous();
                evt.PreventDefault();
                break;
        }
    }
}
