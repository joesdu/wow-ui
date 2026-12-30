using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>CSS <c>object-fit</c> scaling modes for <see cref="AdmImage"/>.</summary>
public enum AdmImageFit : byte
{
    /// <summary>Stretch to fill box.</summary>
    Fill = 0,

    /// <summary>Scale to fit entirely inside box preserving aspect ratio.</summary>
    Contain = 1,

    /// <summary>Scale to cover entire box cropping overflow.</summary>
    Cover = 2,

    /// <summary>Render at intrinsic dimensions.</summary>
    None = 3,

    /// <summary>Smaller of <see cref="None"/> and <see cref="Contain"/>.</summary>
    ScaleDown = 4
}

/// <summary>
/// Ant Design Mobile v5 Image component with aspect-fit metadata, loading placeholder, error fallback, and tap support.
/// </summary>
public sealed class AdmImage : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmImage"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmImage");

    private string? _src;
    private Signal<string?>? _srcSig;

    private AdmImageFit _fit = AdmImageFit.Fill;
    private Signal<AdmImageFit>? _fitSig;

    private float? _width;
    private Signal<float?>? _widthSig;

    private float? _height;
    private Signal<float?>? _heightSig;

    private string? _fallback;
    private Signal<string?>? _fallbackSig;

    private string? _placeholder;
    private Signal<string?>? _placeholderSig;

    private bool _hasError;
    private Signal<bool>? _hasErrorSig;

    private bool _isLoading;
    private Signal<bool>? _isLoadingSig;
    private NodeId _boundImageNode = NodeId.None;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Image source URI or asset identifier.</summary>
    public string? Src
    {
        get => _srcSig is not null ? _srcSig.Value : _src;
        set
        {
            if (_srcSig is not null) _srcSig.Value = value;
            _src = value;
            HasError = false;
        }
    }

    /// <summary>Image scaling mode.</summary>
    public AdmImageFit Fit
    {
        get => _fitSig is not null ? _fitSig.Value : _fit;
        set
        {
            if (_fitSig is not null) _fitSig.Value = value;
            _fit = value;
        }
    }

    /// <summary>Optional explicit width in logical pixels.</summary>
    public float? Width
    {
        get => _widthSig is not null ? _widthSig.Value : _width;
        set
        {
            if (_widthSig is not null) _widthSig.Value = value;
            _width = value;
        }
    }

    /// <summary>Optional explicit height in logical pixels.</summary>
    public float? Height
    {
        get => _heightSig is not null ? _heightSig.Value : _height;
        set
        {
            if (_heightSig is not null) _heightSig.Value = value;
            _height = value;
        }
    }

    /// <summary>Optional fallback label shown when loading fails or <see cref="Src"/> is empty.</summary>
    public string? Fallback
    {
        get => _fallbackSig is not null ? _fallbackSig.Value : _fallback;
        set
        {
            if (_fallbackSig is not null) _fallbackSig.Value = value;
            _fallback = value;
        }
    }

    /// <summary>Optional placeholder label shown while <see cref="IsLoading"/> is true.</summary>
    public string? Placeholder
    {
        get => _placeholderSig is not null ? _placeholderSig.Value : _placeholder;
        set
        {
            if (_placeholderSig is not null) _placeholderSig.Value = value;
            _placeholder = value;
        }
    }

    /// <summary>True when image loading failed.</summary>
    public bool HasError
    {
        get => _hasErrorSig is not null ? _hasErrorSig.Value : _hasError;
        set
        {
            if (_hasErrorSig is not null) _hasErrorSig.Value = value;
            _hasError = value;
        }
    }

    /// <summary>True while image asset is loading.</summary>
    public bool IsLoading
    {
        get => _isLoadingSig is not null ? _isLoadingSig.Value : _isLoading;
        set
        {
            if (_isLoadingSig is not null) _isLoadingSig.Value = value;
            _isLoading = value;
        }
    }

    /// <summary>Optional alt text for accessibility.</summary>
    public string? Alt { get; set; }

    /// <summary>Callback invoked when the image finishes loading.</summary>
    public Action? OnLoad { get; set; }

    /// <summary>Callback invoked when image loading fails.</summary>
    public Action? OnError { get; set; }

    /// <summary>Callback invoked when the image is tapped.</summary>
    public Action? OnClick { get; set; }

    /// <summary>Transitions this image into its error/fallback state and invokes <see cref="OnError"/>.</summary>
    public void NotifyError()
    {
        IsLoading = false;
        HasError = true;
        OnError?.Invoke();
    }

    /// <summary>Transitions this image into its loaded state and invokes <see cref="OnLoad"/>.</summary>
    public void NotifyLoaded()
    {
        IsLoading = false;
        HasError = false;
        OnLoad?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-image")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Background(token.ColorFillContent)
           .Color(token.ColorWeak);

        css.Rule(".adm-image-tip")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Gap(4f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeSM);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _srcSig = new Signal<string?>(_src, scheduler);
        _fitSig = new Signal<AdmImageFit>(_fit, scheduler);
        _widthSig = new Signal<float?>(_width, scheduler);
        _heightSig = new Signal<float?>(_height, scheduler);
        _fallbackSig = new Signal<string?>(_fallback, scheduler);
        _placeholderSig = new Signal<string?>(_placeholder, scheduler);
        _hasErrorSig = new Signal<bool>(_hasError, scheduler);
        _isLoadingSig = new Signal<bool>(_isLoading, scheduler);

        var root = Ui.Div("adm-image", b =>
        {
            b.Dynamic(() =>
            {
                if (IsLoading)
                {
                    return Ui.Div("adm-image-tip", tip =>
                    {
                        tip.Component(() => new AdmIcon { Name = AdmIconName.PictureOutline, Size = 24f });
                        if (!string.IsNullOrEmpty(Placeholder))
                        {
                            tip.Text(Placeholder);
                        }
                    });
                }

                if (HasError || string.IsNullOrWhiteSpace(Src))
                {
                    if (!_boundImageNode.IsNone && MountedArena is { } clearArena)
                    {
                        NodeImageBinding.Unbind(clearArena, _boundImageNode);
                        _boundImageNode = NodeId.None;
                    }
                    return Ui.Div("adm-image-tip", tip =>
                    {
                        tip.Component(() => new AdmIcon { Name = AdmIconName.PictureOutline, Size = 24f });
                        if (!string.IsNullOrEmpty(Fallback))
                        {
                            tip.Text(Fallback);
                        }
                    });
                }

                var currentSrc = Src;
                var mappedFit = Fit switch
                {
                    AdmImageFit.Fill => ImageFit.Fill,
                    AdmImageFit.Cover => ImageFit.Cover,
                    AdmImageFit.None => ImageFit.None,
                    _ => ImageFit.Contain
                };

                return Ui.Image("adm-image-img")
                    .Data("src", () => Src)
                    .Data("fit", () => Fit.ToString().ToLowerInvariant())
                    .Ref(imgNode =>
                    {
                        if (!_boundImageNode.IsNone && _boundImageNode != imgNode && MountedArena is { } prevArena)
                        {
                            NodeImageBinding.Unbind(prevArena, _boundImageNode);
                        }
                        _boundImageNode = imgNode;
                        if (!imgNode.IsNone && MountedArena is { } arena && arena.IsAlive(imgNode))
                        {
                            NodeImageBinding.BindSource(
                                arena,
                                imgNode,
                                currentSrc,
                                mappedFit,
                                onLoaded: (_, _) => NotifyLoaded(),
                                onError: NotifyError);
                        }
                    })
                    .StyleWhen(s =>
                    {
                        if (Width is { } w) s.Width(w);
                        if (Height is { } h) s.Height(h);
                    });
            });
        })
        .StyleWhen(s =>
        {
            if (Width is { } w) s.Width(w);
            if (Height is { } h) s.Height(h);
        });

        if (OnClick is not null)
        {
            root.OnClick(() => OnClick?.Invoke());
        }

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Alt ?? Src);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            LayoutStyleTable.Edit(arena, rootNode).SetOverflow(OverflowMode.Hidden);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        if (!_boundImageNode.IsNone && MountedArena is { } arena)
        {
            NodeImageBinding.Unbind(arena, _boundImageNode);
            _boundImageNode = NodeId.None;
        }
        base.OnUnmounting();
        _srcSig = null;
        _fitSig = null;
        _widthSig = null;
        _heightSig = null;
        _fallbackSig = null;
        _placeholderSig = null;
        _hasErrorSig = null;
        _isLoadingSig = null;
    }
}
