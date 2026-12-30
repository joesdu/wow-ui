using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Avatar component displaying a user image, monogram/text fallback, or built-in user icon.
/// </summary>
public sealed class AdmAvatar : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmAvatar"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmAvatar");

    private string? _src;
    private Signal<string?>? _srcSig;

    private string? _fallback;
    private Signal<string?>? _fallbackSig;

    private float _size = 44f;
    private Signal<float>? _sizeSig;

    private float _borderRadius = 4f;
    private Signal<float>? _borderRadiusSig;

    private readonly NodeRef _rootRef = new();
    private NodeId _boundImageNode = NodeId.None;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Image source URI or asset path.</summary>
    public string? Src
    {
        get => _srcSig is not null ? _srcSig.Value : _src;
        set
        {
            if (_srcSig is not null) _srcSig.Value = value;
            _src = value;
        }
    }

    /// <summary>Fallback text or initials shown when <see cref="Src"/> is empty.</summary>
    public string? Fallback
    {
        get => _fallbackSig is not null ? _fallbackSig.Value : _fallback;
        set
        {
            if (_fallbackSig is not null) _fallbackSig.Value = value;
            _fallback = value;
        }
    }

    /// <summary>Square avatar size in logical pixels (default <c>44</c>).</summary>
    public float Size
    {
        get => _sizeSig is not null ? _sizeSig.Value : _size;
        set
        {
            var safe = float.IsFinite(value) && value > 0f ? value : 44f;
            if (_sizeSig is not null) _sizeSig.Value = safe;
            _size = safe;
        }
    }

    /// <summary>Corner radius in logical pixels (default <c>4</c>; set to <c>Size / 2</c> for circular avatars).</summary>
    public float BorderRadius
    {
        get => _borderRadiusSig is not null ? _borderRadiusSig.Value : _borderRadius;
        set
        {
            var safe = float.IsFinite(value) && value >= 0f ? value : 4f;
            if (_borderRadiusSig is not null) _borderRadiusSig.Value = safe;
            _borderRadius = safe;
        }
    }

    /// <summary>Optional click callback when the avatar is tapped.</summary>
    public Action? OnClick { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-avatar")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Background(token.ColorFillContent)
           .Color(token.ColorWeak);

        css.Rule(".adm-avatar-fallback")
           .FontSize(token.FontSizeBase)
           .FontWeight(500)
           .Color(token.ColorTextSecondary);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _srcSig = new Signal<string?>(_src, scheduler);
        _fallbackSig = new Signal<string?>(_fallback, scheduler);
        _sizeSig = new Signal<float>(_size, scheduler);
        _borderRadiusSig = new Signal<float>(_borderRadius, scheduler);

        var root = Ui.Div("adm-avatar", b =>
        {
            b.Dynamic(() =>
            {
                if (!string.IsNullOrWhiteSpace(Src))
                {
                    var currentSrc = Src;
                    return Ui.Image("adm-avatar-img")
                        .Data("src", () => Src)
                        .Ref(imgNode =>
                        {
                            if (!_boundImageNode.IsNone && _boundImageNode != imgNode && MountedArena is { } prevArena)
                            {
                                NodeImageBinding.Unbind(prevArena, _boundImageNode);
                            }
                            _boundImageNode = imgNode;
                            if (!imgNode.IsNone && MountedArena is { } arena && arena.IsAlive(imgNode))
                            {
                                NodeImageBinding.BindSource(arena, imgNode, currentSrc, ImageFit.Cover);
                            }
                        })
                        .StyleWhen(s => s.Width(Size).Height(Size).BorderRadius(BorderRadius));
                }

                if (!_boundImageNode.IsNone && MountedArena is { } clearArena)
                {
                    NodeImageBinding.Unbind(clearArena, _boundImageNode);
                    _boundImageNode = NodeId.None;
                }

                if (!string.IsNullOrEmpty(Fallback))
                {
                    return Ui.Text(() => Fallback).Class("adm-avatar-fallback");
                }

                return Ui.Component(() => new AdmIcon
                {
                    Name = AdmIconName.UserOutline,
                    Size = MathF.Max(14f, Size * 0.55f)
                });
            });
        })
        .Ref(_rootRef)
        .StyleWhen(s => s.Width(Size).Height(Size).BorderRadius(BorderRadius));

        if (OnClick is not null)
        {
            root.OnClick(() => OnClick?.Invoke());
        }

        return ConfigureRoot(root, defaultRole: OnClick is not null ? SemanticsRole.Button : SemanticsRole.Group, defaultNameGetter: () => Fallback ?? "Avatar");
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
        _fallbackSig = null;
        _sizeSig = null;
        _borderRadiusSig = null;
    }
}
