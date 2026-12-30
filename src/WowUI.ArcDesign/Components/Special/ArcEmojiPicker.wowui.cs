using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Categorized searchable emoji picker grid (<c>ArcEmojiPicker.wowui</c> + <c>ArcEmojiPicker.wowui.cs</c>)
/// backed by a built-in zero-reflection emoji catalog, live keyword search, category tabs, recent emojis,
/// and selection preview footer.
/// </summary>
public partial class ArcEmojiPicker
{
    private const string SearchPlaceholder = "Search emoji...";

    internal readonly record struct EmojiCategoryTab(string Name, bool Active);
    internal readonly record struct EmojiCellView(string Key, string Glyph, string Name, bool Selected);

    private static readonly string[] BuiltInCategories =
    [
        "Smileys",
        "Gestures",
        "Nature",
        "Food",
        "Activities",
        "Objects"
    ];

    private static readonly ArcEmojiEntry[] BuiltInCatalog =
    [
        // Smileys
        new("😀", "Grinning Face", "Smileys", "happy smile grin joy"),
        new("😄", "Beaming Smile", "Smileys", "happy laugh smile"),
        new("😉", "Winking Face", "Smileys", "wink playful"),
        new("😍", "Heart Eyes", "Smileys", "love adore crush"),
        new("🤩", "Star Struck", "Smileys", "wow star excited"),
        new("😎", "Sunglasses", "Smileys", "cool chill shades"),
        new("🤔", "Thinking Face", "Smileys", "think hmm idea"),
        new("🥳", "Party Face", "Smileys", "celebrate party birthday"),
        new("😴", "Sleeping Face", "Smileys", "sleep tired zzz"),
        new("🤯", "Mind Blown", "Smileys", "shocked amazed wow"),
        new("😅", "Relief Sweat", "Smileys", "phew nervous laugh"),
        new("😭", "Loudly Crying", "Smileys", "sad cry tears"),
        // Gestures
        new("👍", "Thumbs Up", "Gestures", "approve ok yes like"),
        new("👎", "Thumbs Down", "Gestures", "no dislike bad"),
        new("👏", "Clapping Hands", "Gestures", "applause bravo congrats"),
        new("🙌", "Raising Hands", "Gestures", "hooray celebrate"),
        new("🙏", "Folded Hands", "Gestures", "thanks please pray"),
        new("👋", "Waving Hand", "Gestures", "hello hi bye wave"),
        new("🤝", "Handshake", "Gestures", "deal agree partner"),
        new("✌️", "Victory Hand", "Gestures", "peace two win"),
        new("🔥", "Fire", "Gestures", "hot lit trending flame"),
        new("✨", "Sparkles", "Gestures", "magic shine new"),
        new("💯", "Hundred Points", "Gestures", "perfect 100 score"),
        new("❤️", "Red Heart", "Gestures", "love heart like"),
        // Nature
        new("🌞", "Sun", "Nature", "bright morning sunny"),
        new("🌙", "Crescent Moon", "Nature", "night dark moon"),
        new("🌈", "Rainbow", "Nature", "color sky pride"),
        new("⚡", "High Voltage", "Nature", "fast zap lightning"),
        new("🌊", "Ocean Wave", "Nature", "water sea surf"),
        new("🌿", "Herb Leaf", "Nature", "green plant eco"),
        new("🌸", "Cherry Blossom", "Nature", "flower spring pink"),
        new("🍀", "Four Leaf Clover", "Nature", "luck green"),
        new("🐱", "Cat Face", "Nature", "cat pet meow"),
        new("🐶", "Dog Face", "Nature", "dog puppy pet"),
        new("🦋", "Butterfly", "Nature", "bug insect wings"),
        new("🪐", "Ringed Planet", "Nature", "space saturn cosmos"),
        // Food
        new("☕", "Hot Coffee", "Food", "coffee cafe morning"),
        new("🍵", "Green Tea", "Food", "tea matcha drink"),
        new("🍕", "Pizza Slice", "Food", "pizza lunch dinner"),
        new("🍔", "Burger", "Food", "burger fast food"),
        new("🍣", "Sushi", "Food", "japanese fish roll"),
        new("🍜", "Ramen Bowl", "Food", "noodles soup"),
        new("🍩", "Doughnut", "Food", "sweet dessert snack"),
        new("🍰", "Shortcake", "Food", "cake birthday dessert"),
        new("🍎", "Red Apple", "Food", "fruit healthy"),
        new("🥑", "Avocado", "Food", "green fruit toast"),
        new("🍿", "Popcorn", "Food", "movie snack"),
        new("🥂", "Clinking Glasses", "Food", "toast cheers celebrate"),
        // Activities
        new("🚀", "Rocket", "Activities", "launch ship deploy fast"),
        new("🎯", "Direct Hit", "Activities", "target goal bullseye"),
        new("🏆", "Trophy", "Activities", "winner award prize"),
        new("🎉", "Party Popper", "Activities", "celebrate confetti"),
        new("🎨", "Artist Palette", "Activities", "art design paint color"),
        new("🎵", "Musical Note", "Activities", "music audio song"),
        new("🎮", "Video Game", "Activities", "gaming controller play"),
        new("⚽", "Soccer Ball", "Activities", "sport football"),
        new("🧩", "Puzzle Piece", "Activities", "plugin module fit"),
        new("🧪", "Test Tube", "Activities", "experiment lab test"),
        new("🧭", "Compass", "Activities", "navigate explore"),
        new("🏔️", "Snow Mountain", "Activities", "peak hike climb"),
        // Objects
        new("💻", "Laptop", "Objects", "computer code dev"),
        new("📱", "Mobile Phone", "Objects", "smartphone device"),
        new("🔒", "Locked", "Objects", "security padlock safe"),
        new("🔑", "Key", "Objects", "access unlock password"),
        new("💡", "Light Bulb", "Objects", "idea tip bright"),
        new("📌", "Pushpin", "Objects", "pin bookmark save"),
        new("📎", "Paperclip", "Objects", "attach file"),
        new("📦", "Package", "Objects", "box release build"),
        new("🛠️", "Hammer Wrench", "Objects", "tools fix build"),
        new("⏱️", "Stopwatch", "Objects", "timer speed benchmark"),
        new("📣", "Megaphone", "Objects", "announce broadcast"),
        new("🔖", "Bookmark", "Objects", "tag save favorite")
    ];

    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _searchFocused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private NodeId _searchNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Built-in curated emoji entries available for search and browsing.</summary>
    public static IReadOnlyList<ArcEmojiEntry> Catalog => BuiltInCatalog;

    /// <summary>True while the emoji search input has keyboard focus.</summary>
    public bool IsSearchFocused => _searchFocused.Value;

    /// <summary>Clipboard integration used by search input shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Filtered emoji catalog entries matching <see cref="SearchQuery"/> and <see cref="SelectedCategory"/>.</summary>
    public IReadOnlyList<ArcEmojiEntry> FilteredEmojis => ComputeFilteredEntries();

    private bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (SearchQuery ?? string.Empty);
            return string.IsNullOrEmpty(raw);
        }
    }

    private string SelectedEmojiName
    {
        get
        {
            var sel = SelectedEmoji;
            if (string.IsNullOrEmpty(sel)) return "Pick an emoji";
            for (var i = 0; i < BuiltInCatalog.Length; i++)
            {
                if (string.Equals(BuiltInCatalog[i].Glyph, sel, StringComparison.Ordinal))
                {
                    return BuiltInCatalog[i].Name;
                }
            }
            return sel;
        }
    }

    internal EmojiCategoryTab[] CategoryTabs
    {
        get
        {
            var hasRecent = RecentEmojis is { Count: > 0 };
            var count = BuiltInCategories.Length + (hasRecent ? 1 : 0);
            var activeCat = ResolveActiveCategory(hasRecent);
            var tabs = new EmojiCategoryTab[count];
            var idx = 0;
            if (hasRecent)
            {
                tabs[idx++] = new EmojiCategoryTab("Recent", string.Equals(activeCat, "Recent", StringComparison.OrdinalIgnoreCase));
            }
            for (var i = 0; i < BuiltInCategories.Length; i++)
            {
                var name = BuiltInCategories[i];
                tabs[idx++] = new EmojiCategoryTab(name, string.Equals(activeCat, name, StringComparison.OrdinalIgnoreCase));
            }
            return tabs;
        }
    }

    internal EmojiCellView[] VisibleEmojis
    {
        get
        {
            var entries = ComputeFilteredEntries();
            if (entries.Length == 0) return [];

            var sel = SelectedEmoji;
            var cells = new EmojiCellView[entries.Length];
            for (var i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                cells[i] = new EmojiCellView(
                    string.Concat(e.Category, ":", e.Glyph),
                    e.Glyph,
                    e.Name,
                    string.Equals(e.Glyph, sel, StringComparison.Ordinal));
            }
            return cells;
        }
    }

    /// <summary>Selects <paramref name="emoji"/>, updates <see cref="SelectedEmoji"/>, and invokes <see cref="OnSelect"/>.</summary>
    public void SelectEmoji(string emoji)
    {
        if (string.IsNullOrEmpty(emoji)) return;
        SelectedEmoji = emoji;
        OnSelect?.Invoke(emoji);
    }

    /// <summary>Switches the active browsing category and clears any active search query.</summary>
    public void SelectCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        SelectedCategory = category;
        if (!string.IsNullOrEmpty(SearchQuery))
        {
            ClearSearch();
        }
    }

    /// <summary>Sets the filter <see cref="SearchQuery"/>.</summary>
    public void SetSearchQuery(string query)
    {
        SearchQuery = query ?? string.Empty;
        SyncModelFromQuery();
    }

    /// <summary>Clears <see cref="SearchQuery"/>.</summary>
    public void ClearSearch()
    {
        _editModel.SetText(string.Empty, recordUndo: true);
        SearchQuery = string.Empty;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _searchFocused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromQuery();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = _searchNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                SearchQuery = _editModel.Text;
                _editVersion.Value = _editVersion.Peek() + 1;
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;
            _editModel.CompositionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = SearchQuery;
                if (!_editModel.IsComposing) SyncModelFromQuery();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (SearchQuery ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw);
                var display = showingPlaceholder ? SearchPlaceholder : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
                _editModel.CompositionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                _searchNode = NodeId.None;
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = SearchQuery;
            _ = SelectedCategory;
            _ = SelectedEmoji;
            _ = RecentEmojis;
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
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Emoji Picker",
            value: SelectedEmoji ?? SelectedCategory,
            isEnabled: true);
    }

    private string ResolveActiveCategory(bool hasRecent)
    {
        var cat = SelectedCategory;
        if (hasRecent && string.Equals(cat, "Recent", StringComparison.OrdinalIgnoreCase))
        {
            return "Recent";
        }
        for (var i = 0; i < BuiltInCategories.Length; i++)
        {
            if (string.Equals(BuiltInCategories[i], cat, StringComparison.OrdinalIgnoreCase))
            {
                return BuiltInCategories[i];
            }
        }
        return BuiltInCategories[0];
    }

    private ArcEmojiEntry[] ComputeFilteredEntries()
    {
        var query = (SearchQuery ?? string.Empty).Trim();
        if (query.Length > 0)
        {
            var matches = new List<ArcEmojiEntry>(16);
            for (var i = 0; i < BuiltInCatalog.Length; i++)
            {
                var entry = BuiltInCatalog[i];
                if (entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || entry.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || entry.Glyph.Contains(query, StringComparison.Ordinal))
                {
                    matches.Add(entry);
                }
            }
            return matches.ToArray();
        }

        var recent = RecentEmojis;
        var hasRecent = recent is { Count: > 0 };
        var activeCat = ResolveActiveCategory(hasRecent);
        if (hasRecent && string.Equals(activeCat, "Recent", StringComparison.OrdinalIgnoreCase))
        {
            var list = new List<ArcEmojiEntry>(recent!.Count);
            for (var i = 0; i < recent.Count; i++)
            {
                var glyph = recent[i];
                if (string.IsNullOrEmpty(glyph)) continue;
                var label = FindNameForGlyph(glyph);
                list.Add(new ArcEmojiEntry(glyph, label, "Recent", label));
            }
            return list.ToArray();
        }

        var catMatches = new List<ArcEmojiEntry>(16);
        for (var i = 0; i < BuiltInCatalog.Length; i++)
        {
            if (string.Equals(BuiltInCatalog[i].Category, activeCat, StringComparison.OrdinalIgnoreCase))
            {
                catMatches.Add(BuiltInCatalog[i]);
            }
        }
        return catMatches.ToArray();
    }

    private static string FindNameForGlyph(string glyph)
    {
        for (var i = 0; i < BuiltInCatalog.Length; i++)
        {
            if (string.Equals(BuiltInCatalog[i].Glyph, glyph, StringComparison.Ordinal))
            {
                return BuiltInCatalog[i].Name;
            }
        }
        return glyph;
    }

    private void SyncModelFromQuery()
    {
        var target = SearchQuery ?? string.Empty;
        if (string.Equals(_editModel.Text, target, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            _editModel.SetText(target);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void HandleSearchFocus()
    {
        SyncModelFromQuery();
        _searchFocused.Value = true;
    }

    private void HandleSearchBlur()
    {
        _searchFocused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleSearchTextInput(RoutedEvent evt)
    {
        if (string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromQuery();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleSearchKeyDown(RoutedEvent evt)
    {
        SyncModelFromQuery();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && !string.IsNullOrEmpty(SearchQuery))
        {
            evt.PreventDefault();
            ClearSearch();
            return;
        }
        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandleSearchPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _searchNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _searchNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
    }
}
