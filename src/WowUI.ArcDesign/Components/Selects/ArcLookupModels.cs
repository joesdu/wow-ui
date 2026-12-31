namespace WowUI.ArcDesign;

/// <summary>Overlay presentation mode for <see cref="ArcLookup"/>.</summary>
public enum ArcLookupPresentationMode : byte
{
    /// <summary>Anchored multi-column dropdown popup attached to the trigger control.</summary>
    Dropdown = 0,

    /// <summary>Centered modal dialog with backdrop scrim for wide multi-column reference tables.</summary>
    Modal = 1
}

/// <summary>Quick scope filter tab inside <see cref="ArcLookup"/>.</summary>
public enum ArcLookupFilterTab : byte
{
    /// <summary>All matching items from the local or remote data source.</summary>
    All = 0,

    /// <summary>Recently selected items ordered from most recent to oldest.</summary>
    Recent = 1,

    /// <summary>Starred favorite items.</summary>
    Favorites = 2
}

/// <summary>Declarative column descriptor for the multi-column table inside <see cref="ArcLookup"/>.</summary>
public sealed record ArcLookupColumn(
    string Key,
    string Title,
    float WidthPx = 128f,
    bool Searchable = true,
    ArcDataGridColumnAlign Align = ArcDataGridColumnAlign.Left);

/// <summary>
/// Rich master-data record consumed and returned by <see cref="ArcLookup"/>, carrying primary key,
/// business code, display name, mnemonic/short code, arbitrary backfill fields, and an optional
/// zero-reflection strongly typed domain model.
/// </summary>
public sealed class ArcLookupItem
{
    private readonly IArcDataGridCustomBox? _modelBox;

    public ArcLookupItem(
        string key,
        string code,
        string name,
        string? shortCode = null,
        string? description = null,
        IReadOnlyDictionary<string, string>? fields = null,
        bool disabled = false,
        bool isFavorite = false)
        : this(key, code, name, shortCode, description, fields, disabled, isFavorite, modelBox: null)
    {
    }

    private ArcLookupItem(
        string key,
        string code,
        string name,
        string? shortCode,
        string? description,
        IReadOnlyDictionary<string, string>? fields,
        bool disabled,
        bool isFavorite,
        IArcDataGridCustomBox? modelBox)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        Code = code ?? string.Empty;
        Name = name ?? string.Empty;
        ShortCode = shortCode;
        Description = description;
        Fields = fields;
        Disabled = disabled;
        IsFavorite = isFavorite;
        _modelBox = modelBox;
    }

    /// <summary>Unique primary key identifying this record.</summary>
    public string Key { get; }

    /// <summary>Human-readable business code (e.g., <c>SUP-001</c>, <c>1002.01</c>).</summary>
    public string Code { get; }

    /// <summary>Primary display name.</summary>
    public string Name { get; }

    /// <summary>Optional mnemonic / pinyin initials searched automatically during filtering.</summary>
    public string? ShortCode { get; }

    /// <summary>Optional secondary description text.</summary>
    public string? Description { get; }

    /// <summary>Arbitrary named attributes rendered in custom columns and exposed for related-field backfilling.</summary>
    public IReadOnlyDictionary<string, string>? Fields { get; }

    /// <summary>When <see langword="true"/>, the row is displayed but cannot be selected.</summary>
    public bool Disabled { get; }

    /// <summary>Initial favorite flag for this record.</summary>
    public bool IsFavorite { get; }

    /// <summary>Creates an <see cref="ArcLookupItem"/> carrying a zero-reflection strongly typed domain model <typeparamref name="TModel"/>.</summary>
    public static ArcLookupItem FromModel<TModel>(
        string key,
        string code,
        string name,
        TModel model,
        string? shortCode = null,
        string? description = null,
        IReadOnlyDictionary<string, string>? fields = null,
        bool disabled = false,
        bool isFavorite = false)
        => new(
            key,
            code,
            name,
            shortCode,
            description,
            fields,
            disabled,
            isFavorite,
            model is null ? null : new ArcDataGridCustomBox<TModel>(model));

    /// <summary>Extracts the strongly typed domain model attached via <see cref="FromModel{TModel}"/> without reflection.</summary>
    public bool TryGetModel<TModel>(out TModel model)
    {
        if (_modelBox is ArcDataGridCustomBox<TModel> typed)
        {
            model = typed.Value;
            return true;
        }
        model = default!;
        return false;
    }

    /// <summary>Resolves a built-in property (<c>key</c>, <c>code</c>, <c>name</c>, <c>shortCode</c>, <c>description</c>) or custom <see cref="Fields"/> entry.</summary>
    public string GetField(string columnKey)
    {
        if (string.IsNullOrEmpty(columnKey)) return string.Empty;
        if (columnKey.Equals("key", StringComparison.OrdinalIgnoreCase)) return Key;
        if (columnKey.Equals("code", StringComparison.OrdinalIgnoreCase)) return Code;
        if (columnKey.Equals("name", StringComparison.OrdinalIgnoreCase)) return Name;
        if (columnKey.Equals("shortCode", StringComparison.OrdinalIgnoreCase)
            || columnKey.Equals("pinyin", StringComparison.OrdinalIgnoreCase))
        {
            return ShortCode ?? string.Empty;
        }
        if (columnKey.Equals("description", StringComparison.OrdinalIgnoreCase))
        {
            return Description ?? string.Empty;
        }
        return Fields is not null && Fields.TryGetValue(columnKey, out var val) ? (val ?? string.Empty) : string.Empty;
    }

    /// <summary>Formats a concise trigger label combining <see cref="Code"/> and <see cref="Name"/> when desired.</summary>
    public string FormatDisplayLabel(bool includeCode = true)
    {
        if (includeCode && !string.IsNullOrWhiteSpace(Code) && !string.Equals(Code, Name, StringComparison.Ordinal))
        {
            return string.IsNullOrWhiteSpace(Name) ? Code : $"{Code} · {Name}";
        }
        return !string.IsNullOrWhiteSpace(Name) ? Name : (!string.IsNullOrWhiteSpace(Code) ? Code : Key);
    }
}

/// <summary>Query parameters passed to <see cref="ArcLookup.LoadAsync"/> for asynchronous remote search and pagination.</summary>
public sealed record ArcLookupQuery(
    string SearchText,
    int Page,
    int PageSize,
    IReadOnlyDictionary<string, string>? ContextFilters,
    ArcLookupFilterTab ActiveTab,
    IReadOnlyList<string> RecentKeys,
    IReadOnlyCollection<string> FavoriteKeys);

/// <summary>Single page response returned by <see cref="ArcLookup.LoadAsync"/>.</summary>
public sealed record ArcLookupPageResult(
    IReadOnlyList<ArcLookupItem> Items,
    int TotalCount);

internal sealed record ArcLookupCellView(
    string Key,
    string Text,
    float WidthPx,
    bool AlignRight,
    bool AlignCenter);

internal sealed record ArcLookupRowView(
    int RowIndex,
    string Key,
    ArcLookupItem Item,
    bool IsSelected,
    bool IsHighlighted,
    bool IsFavorite,
    ArcLookupCellView[] Cells);
