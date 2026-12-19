using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> attachment strip and dropzone mirroring Ant Design X's
/// <c>Attachments</c>, rendering each <see cref="XAttachmentItem"/> via <see cref="XFileCard"/> with
/// configurable <see cref="Overflow"/> layout and add/remove callbacks.
/// </summary>
public sealed class XAttachments : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey AttachmentsStyleKey = ComponentStyleKey.Register("XAttachments");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-attachments");
    private static readonly ushort ClassList = CssAtomRegistry.Intern("x-attachments-list");
    private static readonly ushort ClassListVertical = CssAtomRegistry.Intern("x-attachments-list-vertical");
    private static readonly ushort ClassDropzone = CssAtomRegistry.Intern("x-attachments-dropzone");
    private static readonly ushort ClassDropTitle = CssAtomRegistry.Intern("x-attachments-drop-title");
    private static readonly ushort ClassDropDesc = CssAtomRegistry.Intern("x-attachments-drop-desc");

    private readonly Signal<IReadOnlyList<XAttachmentItem>> _items;
    private readonly Signal<XAttachmentOverflow> _overflow;
    private readonly Signal<bool> _disabled;
    private readonly Signal<string?> _placeholderTitle;
    private readonly Signal<string?> _placeholderDescription;
    private readonly NodeRef _dropzoneRef = new();
    private int _generatedSeq;

    /// <summary>Creates a new <see cref="XAttachments"/> component.</summary>
    public XAttachments(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _items = new Signal<IReadOnlyList<XAttachmentItem>>(Array.Empty<XAttachmentItem>(), sched);
        _overflow = new Signal<XAttachmentOverflow>(XAttachmentOverflow.Wrap, sched);
        _disabled = new Signal<bool>(false, sched);
        _placeholderTitle = new Signal<string?>(null, sched);
        _placeholderDescription = new Signal<string?>(null, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => AttachmentsStyleKey;

    /// <summary>Attachment entries displayed as <see cref="XFileCard"/> items.</summary>
    public IReadOnlyList<XAttachmentItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<XAttachmentItem>();
    }

    /// <summary>Layout overflow strategy (<see cref="XAttachmentOverflow.Wrap"/>, <see cref="XAttachmentOverflow.ScrollX"/>, or <see cref="XAttachmentOverflow.ScrollY"/>).</summary>
    public XAttachmentOverflow Overflow
    {
        get => _overflow.Value;
        set => _overflow.Value = value;
    }

    /// <summary>When <see langword="true"/>, disables adding and removing attachments.</summary>
    public bool Disabled
    {
        get => _disabled.Value;
        set => _disabled.Value = value;
    }

    /// <summary>Optional custom title rendered inside the attachment add/dropzone button.</summary>
    public string? PlaceholderTitle
    {
        get => _placeholderTitle.Value;
        set => _placeholderTitle.Value = value;
    }

    /// <summary>Optional custom subtitle rendered inside the attachment add/dropzone button.</summary>
    public string? PlaceholderDescription
    {
        get => _placeholderDescription.Value;
        set => _placeholderDescription.Value = value;
    }

    /// <summary>Optional factory producing a new <see cref="XAttachmentItem"/> when the dropzone button is clicked.</summary>
    public Func<XAttachmentItem>? AttachmentFactory { get; set; }

    /// <summary>Callback invoked when a new attachment is added via <see cref="AddAttachment"/> or the dropzone.</summary>
    public Action<XAttachmentItem>? OnAdd { get; set; }

    /// <summary>Callback invoked when an attachment is removed from its <see cref="XFileCard"/>.</summary>
    public Action<XAttachmentItem>? OnRemove { get; set; }

    /// <summary>Callback invoked when an attachment <see cref="XFileCard"/> is clicked.</summary>
    public Action<XAttachmentItem>? OnItemClick { get; set; }

    /// <summary>Mounted dropzone/add trigger button node, or <see cref="NodeId.None"/>.</summary>
    public NodeId DropzoneButtonNode => _dropzoneRef.Current;

    /// <summary>Triggers <see cref="OnAdd"/> with <paramref name="item"/> when not disabled.</summary>
    public bool AddAttachment(XAttachmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_disabled.Peek())
        {
            return false;
        }
        OnAdd?.Invoke(item);
        return true;
    }

    /// <summary>Triggers <see cref="OnRemove"/> for <paramref name="item"/> when not disabled.</summary>
    public bool RemoveAttachment(XAttachmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_disabled.Peek())
        {
            return false;
        }
        OnRemove?.Invoke(item);
        return true;
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-attachments", b =>
        {
            b.Div("x-attachments-list", list =>
            {
                list.ForReactive(
                    itemsGetter: () => _items.Value,
                    keySelector: static item => item.Uid,
                    renderItem: itemSignal => Ui.Component(() => new XFileCard())
                        .Bind(card =>
                        {
                            card.Item = itemSignal.Value;
                            card.Size = XFileCardSize.Default;
                            card.Removable = !_disabled.Value;
                            card.OnRemove = item => _ = RemoveAttachment(item);
                            card.OnClick = OnItemClick;
                        }),
                    keyComparer: StringComparer.Ordinal);
            })
            .ClassWhen("x-attachments-list-vertical", () => _overflow.Value == XAttachmentOverflow.ScrollY)
            .Layout((table, node) =>
            {
                if (_overflow.Value == XAttachmentOverflow.Wrap && MountedArena is { } arena)
                {
                    ref var ext = ref table.GetMut(arena, node);
                    ext.FlexWrap = FlexWrap.Wrap;
                }
            });

            b.Button(btn =>
            {
                btn.Text(() => _placeholderTitle.Value ?? AmbientLocale.DropFilesTitle)
                    .Class("x-attachments-drop-title");
                btn.Text(() => _placeholderDescription.Value ?? AmbientLocale.DropFilesDescription)
                    .Class("x-attachments-drop-desc");
            })
            .Class("x-attachments-dropzone")
            .Data("action", "add-attachment")
            .StateWhen(ElementStateFlags.Disabled, _disabled)
            .TabIndex(0)
            .Ref(_dropzoneRef)
            .OnClick(HandleDropzoneClick);
        })
        .Data("overflow", () => _overflow.Value.ToString().ToLowerInvariant())
        .StateWhen(ElementStateFlags.Disabled, _disabled);

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var items = _items.Value;
        var disabled = _disabled.Value;
        var title = !string.IsNullOrWhiteSpace(_placeholderTitle.Value)
            ? _placeholderTitle.Value!
            : "Attachments";
        var desc = _placeholderDescription.Value;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: title,
            value: items.Count.ToString(CultureInfo.InvariantCulture),
            helpText: desc,
            isEnabled: !disabled);
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .Gap(8f);

        css.Rule(ClassList)
            .FlexRow()
            .Gap(8f);

        css.Rule(ClassList, ClassListVertical)
            .FlexColumn();

        css.Rule(ClassDropzone)
            .FlexColumn()
            .JustifyCenter()
            .AlignCenter()
            .Gap(4f)
            .Padding(10f, 14f)
            .BorderRadius(t.Alias.BorderRadiusLG)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.BubbleBgSystem)
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r
                .BorderColor(t.Alias.ColorPrimaryBorder)
                .Background(t.Alias.ColorPrimaryBg))
            .When(ElementStateFlags.Disabled, r => r.Opacity(0.45f));

        css.Rule(ClassDropTitle)
            .FontSize(t.Alias.FontSize)
            .FontWeight(500)
            .Color(t.Alias.ColorTextHeading);

        css.Rule(ClassDropDesc)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary);
    }

    private void HandleDropzoneClick()
    {
        if (_disabled.Peek())
        {
            return;
        }
        var created = AttachmentFactory?.Invoke()
            ?? new XAttachmentItem(
                Uid: $"att-{++_generatedSeq}",
                Name: $"attachment-{_generatedSeq}.txt",
                SizeBytes: 0,
                ContentType: "text/plain",
                Status: XAttachmentStatus.Done);
        OnAdd?.Invoke(created);
    }
}
