using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 ImageViewer fullscreen lightbox overlay for browsing one or more images with index navigation.
/// </summary>
public sealed class AdmImageViewer : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmImageViewer"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmImageViewer");

    private static readonly string[] EmptyImages = [];

    private IReadOnlyList<string> _images = EmptyImages;
    private Signal<IReadOnlyList<string>>? _imagesSig;

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private int _defaultIndex;
    private int _currentIndex;
    private Signal<int>? _currentIndexSig;
    private float _zoomScale = 1f;
    private Signal<float>? _zoomScaleSig;
    private readonly NodeRef _overlayRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Ordered list of image source URIs to display.</summary>
    public IReadOnlyList<string> Images
    {
        get => _imagesSig is not null ? _imagesSig.Value : _images;
        set
        {
            var next = value ?? EmptyImages;
            if (_imagesSig is not null) _imagesSig.Value = next;
            _images = next;
            if (next.Count > 0 && _currentIndex >= next.Count)
            {
                CurrentIndex = 0;
            }
        }
    }

    /// <summary>Controls whether the fullscreen image viewer overlay is visible.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
        }
    }

    /// <summary>Initial 0-based image index selected when first opened.</summary>
    public int DefaultIndex
    {
        get => _defaultIndex;
        set
        {
            _defaultIndex = Math.Max(0, value);
            CurrentIndex = _defaultIndex;
        }
    }

    /// <summary>Active 0-based image index.</summary>
    public int CurrentIndex
    {
        get => _currentIndexSig is not null ? _currentIndexSig.Value : _currentIndex;
        set
        {
            var count = Images.Count;
            var clamped = count > 0 ? Math.Clamp(value, 0, count - 1) : 0;
            if (_currentIndexSig is not null) _currentIndexSig.Value = clamped;
            _currentIndex = clamped;
        }
    }

    /// <summary>Minimum pinch-zoom scale (default <c>1.0</c>).</summary>
    public float MinZoomScale { get; set; } = 1f;

    /// <summary>Maximum pinch-zoom scale (default <c>4.0</c>).</summary>
    public float MaxZoomScale { get; set; } = 4f;

    /// <summary>Current pinch-zoom scale factor clamped to [<see cref="MinZoomScale"/>, <see cref="MaxZoomScale"/>].</summary>
    public float ZoomScale
    {
        get => _zoomScaleSig is not null ? _zoomScaleSig.Value : _zoomScale;
        set
        {
            var min = MathF.Max(0.5f, MinZoomScale);
            var max = MathF.Max(min, MaxZoomScale);
            var clamped = float.IsFinite(value) ? Math.Clamp(value, min, max) : 1f;
            if (_zoomScaleSig is not null) _zoomScaleSig.Value = clamped;
            _zoomScale = clamped;
        }
    }

    /// <summary>Raised when the viewer is dismissed.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Raised whenever <see cref="CurrentIndex"/> changes.</summary>
    public Action<int>? OnIndexChange { get; set; }

    /// <summary>Raised whenever <see cref="ZoomScale"/> changes via pinch or double-tap zoom.</summary>
    public Action<float>? OnZoomChange { get; set; }

    /// <summary>Applies an incremental pinch scale multiplier and invokes <see cref="OnZoomChange"/>.</summary>
    public void ApplyPinchZoom(float scaleDelta)
    {
        if (!float.IsFinite(scaleDelta) || scaleDelta <= 0f)
        {
            return;
        }

        var prev = ZoomScale;
        ZoomScale = prev * scaleDelta;
        if (MathF.Abs(ZoomScale - prev) > 0.001f)
        {
            OnZoomChange?.Invoke(ZoomScale);
        }
    }

    /// <summary>Resets <see cref="ZoomScale"/> back to <c>1.0</c>.</summary>
    public void ResetZoom()
    {
        if (MathF.Abs(ZoomScale - 1f) > 0.001f)
        {
            ZoomScale = 1f;
            OnZoomChange?.Invoke(1f);
        }
    }

    /// <summary>Navigates to the previous image if available.</summary>
    public void Prev()
    {
        if (Images.Count == 0 || CurrentIndex <= 0)
        {
            return;
        }

        var next = CurrentIndex - 1;
        CurrentIndex = next;
        ResetZoom();
        OnIndexChange?.Invoke(next);
    }

    /// <summary>Navigates to the next image if available.</summary>
    public void Next()
    {
        if (Images.Count == 0 || CurrentIndex >= Images.Count - 1)
        {
            return;
        }

        var next = CurrentIndex + 1;
        CurrentIndex = next;
        ResetZoom();
        OnIndexChange?.Invoke(next);
    }

    /// <summary>Closes the viewer and invokes <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!Visible)
        {
            return;
        }

        ResetZoom();
        Visible = false;
        OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-image-viewer")
           .FlexColumn()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(CssLength.Percent(100f))
           .Background(new ColorRgba(0, 0, 0, 235))
           .Padding(16f);

        css.Rule(".adm-image-viewer-top")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-image-viewer-counter")
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-image-viewer-close")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(36f)
           .Height(36f)
           .BorderRadius(18f)
           .Background(new ColorRgba(255, 255, 255, 40))
           .BorderWidth(0f)
           .Color(token.ColorWhite);

        css.Rule(".adm-image-viewer-stage")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Width(CssLength.Percent(100f))
           .Gap(12f);

        css.Rule(".adm-image-viewer-nav")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(40f)
           .Height(40f)
           .BorderRadius(20f)
           .Background(new ColorRgba(255, 255, 255, 36))
           .BorderWidth(0f)
           .Color(token.ColorWhite);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _imagesSig = new Signal<IReadOnlyList<string>>(_images, scheduler);
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _currentIndexSig = new Signal<int>(_currentIndex, scheduler);
        _zoomScaleSig = new Signal<float>(_zoomScale, scheduler);

        var root = Ui.Div("adm-image-viewer-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-image-viewer", overlay =>
            {
                overlay.Div("adm-image-viewer-top", top =>
                {
                    top.Text(() =>
                    {
                        var count = Images.Count;
                        var zoom = ZoomScale;
                        if (count <= 0)
                        {
                            return "0 / 0";
                        }

                        return zoom > 1.02f
                            ? string.Create(CultureInfo.InvariantCulture, $"{CurrentIndex + 1} / {count} • {zoom:F1}x")
                            : string.Create(CultureInfo.InvariantCulture, $"{CurrentIndex + 1} / {count}");
                    }).Class("adm-image-viewer-counter");

                    top.Button()
                       .Class("adm-image-viewer-close")
                       .OnClick(Close)
                       .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.CloseOutline, Size = 18f, Color = ColorRgba.FromHex("#FFFFFF") }));
                });

                overlay.Div("adm-image-viewer-stage", stage =>
                {
                    stage.If(() => Images.Count > 1, () => Ui.Button()
                        .Class("adm-image-viewer-nav")
                        .StateWhen(ElementStateFlags.Disabled, () => CurrentIndex <= 0)
                        .OnClick(Prev)
                        .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.LeftOutline, Size = 20f, Color = ColorRgba.FromHex("#FFFFFF") })));

                    stage.Component(() => new AdmImage { Fit = AdmImageFit.Contain, Width = 300f, Height = 300f })
                         .Bind(img =>
                         {
                             var list = Images;
                             var idx = CurrentIndex;
                             var zoom = ZoomScale;
                             img.Width = 300f * zoom;
                             img.Height = 300f * zoom;
                             img.Src = (uint)idx < (uint)list.Count ? list[idx] : null;
                         });

                    stage.If(() => Images.Count > 1, () => Ui.Button()
                        .Class("adm-image-viewer-nav")
                        .StateWhen(ElementStateFlags.Disabled, () => CurrentIndex >= Images.Count - 1)
                        .OnClick(Next)
                        .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.RightOutline, Size = 20f, Color = ColorRgba.FromHex("#FFFFFF") })));
                });
            })
            .On(EventKind.PinchZoom, evt =>
            {
                ApplyPinchZoom(evt.ScaleDelta);
                evt.PreventDefault();
            })
            .On(EventKind.DoubleClick, _ =>
            {
                if (ZoomScale > 1.05f)
                {
                    ResetZoom();
                }
                else
                {
                    ZoomScale = MathF.Min(MaxZoomScale, 2f);
                    OnZoomChange?.Invoke(ZoomScale);
                }
            })
            .Ref(_overlayRef));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => "ImageViewer",
            hiddenGetter: () => !Visible);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            var ov = _overlayRef.Current;
            if (!ov.IsNone && arena.IsAlive(ov))
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, ov);
                ext.Position = PositionType.Fixed;
                ext.SetInset(LayoutLength.Px(0f));
                ext.SetZIndex(1100);
            }
        }, ReactiveScheduler.Current));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _imagesSig = null;
        _visibleSig = null;
        _currentIndexSig = null;
        _zoomScaleSig = null;
    }
}
