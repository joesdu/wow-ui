using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 searchable crypto token selector displaying token ticker, full name, and indicative USD price.
/// </summary>
public sealed class Web3TokenSelect : Web3DeclarativeComponentBase
{
    private static readonly ComponentStyleKey SelectStyleKey = ComponentStyleKey.Register("Web3TokenSelect");

    private static readonly ushort ClsRoot = CssAtomRegistry.Intern("ant-web3-token-select");
    private static readonly ushort ClsTrigger = CssAtomRegistry.Intern("ant-web3-token-select-trigger");
    private static readonly ushort ClsSymbol = CssAtomRegistry.Intern("ant-web3-token-select-symbol");
    private static readonly ushort ClsPlaceholder = CssAtomRegistry.Intern("ant-web3-token-select-placeholder");
    private static readonly ushort ClsDropdown = CssAtomRegistry.Intern("ant-web3-token-select-dropdown");
    private static readonly ushort ClsSearch = CssAtomRegistry.Intern("ant-web3-token-select-search");
    private static readonly ushort ClsOption = CssAtomRegistry.Intern("ant-web3-token-select-option");
    private static readonly ushort ClsOptionActive = CssAtomRegistry.Intern("ant-web3-token-select-option-active");
    private static readonly ushort ClsOptionName = CssAtomRegistry.Intern("ant-web3-token-select-option-name");
    private static readonly ushort ClsOptionPrice = CssAtomRegistry.Intern("ant-web3-token-select-option-price");

    private readonly Web3State<IReadOnlyList<Web3Token>> _tokens;
    private readonly Web3State<Web3Token?> _value;
    private readonly Web3State<string> _searchQuery;
    private readonly Web3State<bool> _open;
    private readonly Web3State<bool> _disabled;
    private readonly Web3State<string?> _placeholder;

    private readonly NodeRef _triggerRef = new();
    private readonly NodeRef _searchInputRef = new();

    /// <summary>Creates a new <see cref="Web3TokenSelect"/> instance.</summary>
    public Web3TokenSelect()
    {
        _tokens = CreateState<IReadOnlyList<Web3Token>>(Web3Tokens.All);
        _value = CreateState<Web3Token?>(null);
        _searchQuery = CreateState(string.Empty);
        _open = CreateState(false);
        _disabled = CreateState(false);
        _placeholder = CreateState<string?>(null);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => SelectStyleKey;

    /// <summary>Available tokens displayed in the selector dropdown (defaults to <see cref="Web3Tokens.All"/>).</summary>
    public IReadOnlyList<Web3Token> Tokens
    {
        get => _tokens.Value;
        set => _tokens.Value = value ?? Web3Tokens.All;
    }

    /// <summary>Currently selected <see cref="Web3Token"/>, or <see langword="null"/> when none is selected.</summary>
    public Web3Token? Value
    {
        get => _value.Value;
        set => _value.Value = value;
    }

    /// <summary>Case-insensitive search query filtering <see cref="FilteredTokens"/> by symbol, name, or contract address.</summary>
    public string SearchQuery
    {
        get => _searchQuery.Value;
        set => _searchQuery.Value = value ?? string.Empty;
    }

    /// <summary>Controls whether the token dropdown list is open.</summary>
    public bool Open
    {
        get => _open.Value;
        set => _open.Value = value;
    }

    /// <summary>Disables opening and selecting tokens when <see langword="true"/>.</summary>
    public bool Disabled
    {
        get => _disabled.Value;
        set => _disabled.Value = value;
    }

    /// <summary>Placeholder text displayed when <see cref="Value"/> is <see langword="null"/>.</summary>
    public string? Placeholder
    {
        get => _placeholder.Value;
        set => _placeholder.Value = value;
    }

    /// <summary>Callback invoked whenever a token is chosen.</summary>
    public Action<Web3Token>? OnChange { get; set; }

    /// <summary>Trigger button node.</summary>
    public NodeId TriggerNode => _triggerRef.Current;

    /// <summary>Search input node while the dropdown is open.</summary>
    public NodeId SearchInputNode => _searchInputRef.Current;

    /// <summary>Tokens filtered by <see cref="SearchQuery"/>.</summary>
    public IReadOnlyList<Web3Token> FilteredTokens
    {
        get
        {
            var all = _tokens.Value;
            var query = _searchQuery.Value;
            if (string.IsNullOrWhiteSpace(query))
            {
                return all;
            }

            var trimmed = query.Trim();
            var filtered = new List<Web3Token>(all.Count);
            for (var i = 0; i < all.Count; i++)
            {
                var token = all[i];
                if (token.Symbol.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                    token.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                    (token.ContractAddress is not null && token.ContractAddress.Contains(trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    filtered.Add(token);
                }
            }
            return filtered;
        }
    }

    /// <summary>Toggles dropdown visibility unless <see cref="Disabled"/> is <see langword="true"/>.</summary>
    public void ToggleOpen()
    {
        if (_disabled.Peek())
        {
            return;
        }
        _open.Value = !_open.Peek();
    }

    /// <summary>Selects <paramref name="token"/>, closes the dropdown, clears <see cref="SearchQuery"/>, and fires <see cref="OnChange"/>.</summary>
    public void SelectToken(Web3Token token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (_disabled.Peek())
        {
            return;
        }
        _value.Value = token;
        _open.Value = false;
        _searchQuery.Value = string.Empty;
        OnChange?.Invoke(token);
    }

    /// <inheritdoc />
    protected override UiNode RenderWeb3()
    {
        return Ui.Div("ant-web3-token-select", b =>
        {
            b.Add(CreateArenaProbe());

            b.Button(trigger =>
            {
                trigger.Text(() =>
                {
                    var selected = _value.Value;
                    if (selected is not null)
                    {
                        return selected.Symbol;
                    }
                    return !string.IsNullOrWhiteSpace(_placeholder.Value)
                        ? _placeholder.Value!
                        : ResolveLocale().SelectToken;
                })
                .ClassWhen("ant-web3-token-select-symbol", () => _value.Value is not null)
                .ClassWhen("ant-web3-token-select-placeholder", () => _value.Value is null);
                trigger.Text(() => _open.Value ? "▴" : "▾").Class("ant-web3-token-select-caret");
            })
            .Class("ant-web3-token-select-trigger")
            .StateWhen(ElementStateFlags.Disabled, () => _disabled.Value)
            .Ref(_triggerRef)
            .OnClick(ToggleOpen);

            b.Add(Ui.Dynamic(() =>
            {
                if (!_open.Value || _disabled.Value)
                {
                    return Ui.Empty;
                }

                return Ui.Div("ant-web3-token-select-dropdown", dropdown =>
                {
                    dropdown.Div("ant-web3-token-select-search-wrap", wrap =>
                    {
                        wrap.Input(() => _searchQuery.Value, v => _searchQuery.Value = v)
                            .Class("ant-web3-token-select-search")
                            .Data("placeholder", ResolveLocale().SearchTokens)
                            .Ref(_searchInputRef);
                        wrap.If(
                            () => string.IsNullOrEmpty(_searchQuery.Value),
                            () => Ui.Text(ResolveLocale().SearchTokens)
                                .Class("ant-web3-token-select-search-ph")
                                .Boundary(NodeBoundaryFlags.IgnoreHitTest)
                                .Ref(ApplyAbsolutePlaceholder));
                    }).Ref(ApplyRelative);

                    dropdown.Add(Ui.ForReactive(
                        itemsGetter: () => FilteredTokens,
                        keySelector: t => $"{t.ChainId}:{t.Symbol}",
                        renderItem: tokenSig =>
                        {
                            return Ui.Button(row =>
                            {
                                row.Text(() => tokenSig.Value.Symbol).Class("ant-web3-token-select-symbol");
                                row.Text(() => tokenSig.Value.Name).Class("ant-web3-token-select-option-name");
                                row.Text(() => tokenSig.Value.PriceUsd > 0m
                                    ? string.Create(CultureInfo.InvariantCulture, $"${tokenSig.Value.PriceUsd:N2}")
                                    : string.Empty)
                                    .Class("ant-web3-token-select-option-price");
                            })
                            .Class("ant-web3-token-select-option")
                            .ClassWhen("ant-web3-token-select-option-active", () =>
                                _value.Value is { } sel &&
                                string.Equals(sel.Symbol, tokenSig.Value.Symbol, StringComparison.OrdinalIgnoreCase) &&
                                sel.ChainId == tokenSig.Value.ChainId)
                            .Data("token-symbol", () => tokenSig.Value.Symbol)
                            .OnClick(() => SelectToken(tokenSig.Value));
                        }));
                });
            }));
        }).Data("open", () => _open.Value ? "true" : "false");
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var selected = _value.Value;
        var placeholder = _placeholder.Value;
        var disabled = _disabled.Value;
        var isOpen = _open.Value;
        var label = !string.IsNullOrWhiteSpace(placeholder)
            ? placeholder!
            : ResolveLocale().SelectToken;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: label,
            value: selected?.Symbol,
            helpText: selected?.Name ?? (isOpen ? "Expanded" : null),
            isEnabled: !disabled,
            isFocusable: !disabled);

        var trigger = TriggerNode;
        if (!trigger.IsNone && arena.IsAlive(trigger))
        {
            SemanticsTree.SetSemantics(
                arena,
                trigger,
                role: SemanticsRole.Button,
                name: AriaLabel ?? label,
                value: selected?.Symbol,
                helpText: AriaHelpText ?? selected?.Name,
                isEnabled: !disabled,
                isFocusable: !disabled);
        }
    }

    /// <inheritdoc />
    protected override void BuildWeb3Styles(StyleSheetBuilder css, in Web3ThemeToken token)
    {
        var t = token;
        var a = t.Alias;

        css.Rule(ClsRoot)
            .FlexColumn()
            .Gap(4f);

        css.Rule(ClsTrigger)
            .FlexRow()
            .AlignCenter()
            .JustifyCenter()
            .Gap(6f)
            .Height(a.ControlHeight)
            .Padding(0f, 12f)
            .BorderRadius(a.BorderRadius)
            .Border(a.LineWidth, a.ColorBorder)
            .Background(t.ConnectButtonBg)
            .Color(a.ColorText)
            .When(ElementStateFlags.Hover, r => r.BorderColor(a.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r
                .Background(a.ColorBgContainerDisabled)
                .Color(a.ColorTextDisabled));

        css.Rule(".ant-web3-token-select-caret")
            .FontSize(10f)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsSymbol)
            .FontSize(a.FontSize)
            .FontWeight(600)
            .Color(a.ColorText);

        css.Rule(ClsPlaceholder)
            .FontSize(a.FontSize)
            .Color(a.ColorTextPlaceholder);

        css.Rule(ClsDropdown)
            .FlexColumn()
            .Gap(6f)
            .Padding(8f)
            .BorderRadius(a.BorderRadiusLG)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .Background(a.ColorBgElevated)
            .BoxShadow(a.BoxShadowSecondary);

        css.Rule(".ant-web3-token-select-search-wrap")
            .FlexRow()
            .AlignCenter();

        css.Rule(".ant-web3-token-select-search-ph")
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextPlaceholder);

        css.Rule(ClsSearch)
            .FlexGrow(1f)
            .Height(a.ControlHeightSM)
            .Padding(4f, 8f)
            .BorderRadius(a.BorderRadiusSM)
            .Border(a.LineWidth, a.ColorBorder)
            .Background(a.ColorBgContainer)
            .Color(a.ColorText)
            .FontSize(a.FontSizeSM);

        css.Rule(ClsOption)
            .FlexRow()
            .AlignCenter()
            .Gap(8f)
            .Padding(6f, 10f)
            .BorderRadius(a.BorderRadiusSM)
            .Background(ColorRgba.FromPacked(0))
            .Color(a.ColorText)
            .When(ElementStateFlags.Hover, r => r.Background(t.WalletCardHoverBg));

        css.Rule(ClsOption, ClsOptionActive)
            .Background(t.WalletCardHoverBg);

        css.Rule(ClsOptionName)
            .FlexGrow(1f)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsOptionPrice)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextDescription);
    }

    private void ApplyRelative(NodeId node)
    {
        if (MountedArena is { } arena && !node.IsNone && arena.IsAlive(node))
        {
            LayoutStyleTable.Edit(arena, node).Position = PositionType.Relative;
        }
    }

    private void ApplyAbsolutePlaceholder(NodeId node)
    {
        if (MountedArena is { } arena && !node.IsNone && arena.IsAlive(node))
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, node);
            ext.Position = PositionType.Absolute;
            ext.InsetLeft = LayoutLength.Px(9f);
        }
    }
}
