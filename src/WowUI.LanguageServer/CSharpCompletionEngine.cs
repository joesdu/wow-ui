using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Context-aware, zero-reflection C# IntelliSense completion engine for <c>&lt;script&gt;</c> blocks
/// and <c>&lt;template&gt;</c> C# expressions (<c>{expr}</c>, <c>@if (...)</c>, <c>@for (...)</c>, <c>@switch (...)</c>).
/// Supports enclosing nested types, inheritance chains (e.g. <c>ObservableObject</c>), chained dot-member
/// completions (<c>Vm.SaveCommand.</c>, <c>UserName.Value.</c>, <c>e.</c>, <c>ColorRgba.</c>),
/// method/setter parameters (<c>value</c>, <c>e</c>), local variables, workspace <c>.cs</c> types, and C# keywords.
/// </summary>
internal static class CSharpCompletionEngine
{
    private readonly record struct BuiltInMember(string Name, int Kind, string ReturnType, string Detail, bool IsStatic = false);

    private static readonly Dictionary<string, BuiltInMember[]> BuiltInTypeMembers = new(StringComparer.Ordinal)
    {
        ["ObservableObject"] =
        [
            new("SetProperty", LspCompletionItemKind.Method, "bool", "protected bool SetProperty<T>(ref T field, T newValue, [CallerMemberName] string? propertyName = null)"),
            new("OnPropertyChanged", LspCompletionItemKind.Method, "void", "protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)"),
            new("PropertyChanged", LspCompletionItemKind.Event, "PropertyChangedEventHandler?", "event PropertyChangedEventHandler? PropertyChanged")
        ],
        ["RelayCommand"] =
        [
            new("NotifyCanExecuteChanged", LspCompletionItemKind.Method, "void", "public void NotifyCanExecuteChanged()"),
            new("CanExecute", LspCompletionItemKind.Method, "bool", "public bool CanExecute(object? parameter)"),
            new("Execute", LspCompletionItemKind.Method, "void", "public void Execute(object? parameter)"),
            new("CanExecuteChanged", LspCompletionItemKind.Event, "EventHandler?", "event EventHandler? CanExecuteChanged")
        ],
        ["AsyncRelayCommand"] =
        [
            new("ExecuteAsync", LspCompletionItemKind.Method, "Task", "public Task ExecuteAsync(object? parameter)"),
            new("Cancel", LspCompletionItemKind.Method, "void", "public void Cancel()"),
            new("NotifyCanExecuteChanged", LspCompletionItemKind.Method, "void", "public void NotifyCanExecuteChanged()"),
            new("IsRunning", LspCompletionItemKind.Property, "bool", "public bool IsRunning { get; }"),
            new("CanBeCanceled", LspCompletionItemKind.Property, "bool", "public bool CanBeCanceled { get; }"),
            new("IsCancellationRequested", LspCompletionItemKind.Property, "bool", "public bool IsCancellationRequested { get; }"),
            new("CanExecute", LspCompletionItemKind.Method, "bool", "public bool CanExecute(object? parameter)"),
            new("Execute", LspCompletionItemKind.Method, "void", "public void Execute(object? parameter)")
        ],
        ["ICommand"] =
        [
            new("CanExecute", LspCompletionItemKind.Method, "bool", "bool CanExecute(object? parameter)"),
            new("Execute", LspCompletionItemKind.Method, "void", "void Execute(object? parameter)"),
            new("CanExecuteChanged", LspCompletionItemKind.Event, "EventHandler?", "event EventHandler? CanExecuteChanged")
        ],
        ["Signal"] =
        [
            new("Value", LspCompletionItemKind.Property, "T", "public T Value { get; set; } — reads with dependency tracking or notifies observers on change"),
            new("Peek", LspCompletionItemKind.Method, "T", "public T Peek() — reads current value without registering a reactive dependency"),
            new("Set", LspCompletionItemKind.Method, "void", "public void Set(T value) — updates signal value"),
            new("Subscribe", LspCompletionItemKind.Method, "IDisposable", "public IDisposable Subscribe(Action<T> listener)"),
            new("SubscriberCount", LspCompletionItemKind.Property, "int", "public int SubscriberCount { get; }")
        ],
        ["Computed"] =
        [
            new("Value", LspCompletionItemKind.Property, "T", "public T Value { get; } — lazily evaluated memoized derived value"),
            new("Peek", LspCompletionItemKind.Method, "T", "public T Peek() — reads without registering a reactive dependency"),
            new("Dispose", LspCompletionItemKind.Method, "void", "public void Dispose()")
        ],
        ["ColorRgba"] =
        [
            new("FromHex", LspCompletionItemKind.Method, "ColorRgba", "public static ColorRgba FromHex(string hex)", IsStatic: true),
            new("FromRgba", LspCompletionItemKind.Method, "ColorRgba", "public static ColorRgba FromRgba(byte r, byte g, byte b, byte a = 255)", IsStatic: true),
            new("White", LspCompletionItemKind.Property, "ColorRgba", "public static ColorRgba White { get; }", IsStatic: true),
            new("Black", LspCompletionItemKind.Property, "ColorRgba", "public static ColorRgba Black { get; }", IsStatic: true),
            new("Transparent", LspCompletionItemKind.Property, "ColorRgba", "public static ColorRgba Transparent { get; }", IsStatic: true),
            new("WithAlpha", LspCompletionItemKind.Method, "ColorRgba", "public ColorRgba WithAlpha(byte alpha)"),
            new("R", LspCompletionItemKind.Property, "byte", "public byte R { get; }"),
            new("G", LspCompletionItemKind.Property, "byte", "public byte G { get; }"),
            new("B", LspCompletionItemKind.Property, "byte", "public byte B { get; }"),
            new("A", LspCompletionItemKind.Property, "byte", "public byte A { get; }"),
            new("Packed", LspCompletionItemKind.Property, "uint", "public uint Packed { get; }")
        ],
        ["FastColor"] =
        [
            new("Lighten", LspCompletionItemKind.Method, "ColorRgba", "public static ColorRgba Lighten(ColorRgba color, float amount)", IsStatic: true),
            new("Darken", LspCompletionItemKind.Method, "ColorRgba", "public static ColorRgba Darken(ColorRgba color, float amount)", IsStatic: true),
            new("Mix", LspCompletionItemKind.Method, "ColorRgba", "public static ColorRgba Mix(ColorRgba a, ColorRgba b, float weight)", IsStatic: true),
            new("WithAlpha", LspCompletionItemKind.Method, "ColorRgba", "public static ColorRgba WithAlpha(ColorRgba color, float alpha)", IsStatic: true)
        ],
        ["RoutedEvent"] =
        [
            new("PointerX", LspCompletionItemKind.Property, "float", "public float PointerX { get; }"),
            new("PointerY", LspCompletionItemKind.Property, "float", "public float PointerY { get; }"),
            new("ClickCount", LspCompletionItemKind.Property, "int", "public int ClickCount { get; }"),
            new("KeyCode", LspCompletionItemKind.Property, "int", "public int KeyCode { get; }"),
            new("Modifiers", LspCompletionItemKind.Property, "KeyModifiers", "public KeyModifiers Modifiers { get; }"),
            new("Target", LspCompletionItemKind.Property, "NodeId", "public NodeId Target { get; }"),
            new("CurrentTarget", LspCompletionItemKind.Property, "NodeId", "public NodeId CurrentTarget { get; }"),
            new("Handled", LspCompletionItemKind.Property, "bool", "public bool Handled { get; }"),
            new("DefaultPrevented", LspCompletionItemKind.Property, "bool", "public bool DefaultPrevented { get; }"),
            new("StopPropagation", LspCompletionItemKind.Method, "void", "public void StopPropagation()"),
            new("StopImmediatePropagation", LspCompletionItemKind.Method, "void", "public void StopImmediatePropagation()"),
            new("PreventDefault", LspCompletionItemKind.Method, "void", "public void PreventDefault()")
        ],
        ["VirtualKey"] =
        [
            new("Enter", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Enter", IsStatic: true),
            new("Escape", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Escape", IsStatic: true),
            new("Space", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Space", IsStatic: true),
            new("Tab", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Tab", IsStatic: true),
            new("Backspace", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Backspace", IsStatic: true),
            new("Delete", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Delete", IsStatic: true),
            new("Left", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Left", IsStatic: true),
            new("Right", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Right", IsStatic: true),
            new("Up", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Up", IsStatic: true),
            new("Down", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Down", IsStatic: true),
            new("Home", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.Home", IsStatic: true),
            new("End", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.End", IsStatic: true),
            new("F12", LspCompletionItemKind.Enum, "VirtualKey", "VirtualKey.F12", IsStatic: true)
        ],
        ["KeyModifiers"] =
        [
            new("None", LspCompletionItemKind.Enum, "KeyModifiers", "KeyModifiers.None", IsStatic: true),
            new("Shift", LspCompletionItemKind.Enum, "KeyModifiers", "KeyModifiers.Shift", IsStatic: true),
            new("Control", LspCompletionItemKind.Enum, "KeyModifiers", "KeyModifiers.Control", IsStatic: true),
            new("Alt", LspCompletionItemKind.Enum, "KeyModifiers", "KeyModifiers.Alt", IsStatic: true),
            new("Meta", LspCompletionItemKind.Enum, "KeyModifiers", "KeyModifiers.Meta", IsStatic: true)
        ],
        ["NodeId"] =
        [
            new("None", LspCompletionItemKind.Property, "NodeId", "public static NodeId None { get; }", IsStatic: true),
            new("IsNone", LspCompletionItemKind.Property, "bool", "public bool IsNone { get; }"),
            new("Index", LspCompletionItemKind.Property, "int", "public int Index { get; }"),
            new("Generation", LspCompletionItemKind.Property, "int", "public int Generation { get; }")
        ],
        ["List"] =
        [
            new("Add", LspCompletionItemKind.Method, "void", "public void Add(T item)"),
            new("AddRange", LspCompletionItemKind.Method, "void", "public void AddRange(IEnumerable<T> collection)"),
            new("Insert", LspCompletionItemKind.Method, "void", "public void Insert(int index, T item)"),
            new("Remove", LspCompletionItemKind.Method, "bool", "public bool Remove(T item)"),
            new("RemoveAt", LspCompletionItemKind.Method, "void", "public void RemoveAt(int index)"),
            new("Clear", LspCompletionItemKind.Method, "void", "public void Clear()"),
            new("Contains", LspCompletionItemKind.Method, "bool", "public bool Contains(T item)"),
            new("IndexOf", LspCompletionItemKind.Method, "int", "public int IndexOf(T item)"),
            new("Find", LspCompletionItemKind.Method, "T?", "public T? Find(Predicate<T> match)"),
            new("Sort", LspCompletionItemKind.Method, "void", "public void Sort()"),
            new("Count", LspCompletionItemKind.Property, "int", "public int Count { get; }")
        ],
        ["ObservableCollection"] =
        [
            new("Add", LspCompletionItemKind.Method, "void", "public void Add(T item)"),
            new("Insert", LspCompletionItemKind.Method, "void", "public void Insert(int index, T item)"),
            new("Remove", LspCompletionItemKind.Method, "bool", "public bool Remove(T item)"),
            new("RemoveAt", LspCompletionItemKind.Method, "void", "public void RemoveAt(int index)"),
            new("Move", LspCompletionItemKind.Method, "void", "public void Move(int oldIndex, int newIndex)"),
            new("Clear", LspCompletionItemKind.Method, "void", "public void Clear()"),
            new("Contains", LspCompletionItemKind.Method, "bool", "public bool Contains(T item)"),
            new("Count", LspCompletionItemKind.Property, "int", "public int Count { get; }")
        ],
        ["Dictionary"] =
        [
            new("Add", LspCompletionItemKind.Method, "void", "public void Add(TKey key, TValue value)"),
            new("TryGetValue", LspCompletionItemKind.Method, "bool", "public bool TryGetValue(TKey key, out TValue value)"),
            new("ContainsKey", LspCompletionItemKind.Method, "bool", "public bool ContainsKey(TKey key)"),
            new("Remove", LspCompletionItemKind.Method, "bool", "public bool Remove(TKey key)"),
            new("Clear", LspCompletionItemKind.Method, "void", "public void Clear()"),
            new("Count", LspCompletionItemKind.Property, "int", "public int Count { get; }"),
            new("Keys", LspCompletionItemKind.Property, "KeyCollection", "public KeyCollection Keys { get; }"),
            new("Values", LspCompletionItemKind.Property, "ValueCollection", "public ValueCollection Values { get; }")
        ],
        ["string"] =
        [
            new("Length", LspCompletionItemKind.Property, "int", "public int Length { get; }"),
            new("Trim", LspCompletionItemKind.Method, "string", "public string Trim()"),
            new("ToLowerInvariant", LspCompletionItemKind.Method, "string", "public string ToLowerInvariant()"),
            new("ToUpperInvariant", LspCompletionItemKind.Method, "string", "public string ToUpperInvariant()"),
            new("Contains", LspCompletionItemKind.Method, "bool", "public bool Contains(string value)"),
            new("StartsWith", LspCompletionItemKind.Method, "bool", "public bool StartsWith(string value)"),
            new("EndsWith", LspCompletionItemKind.Method, "bool", "public bool EndsWith(string value)"),
            new("Substring", LspCompletionItemKind.Method, "string", "public string Substring(int startIndex)"),
            new("Replace", LspCompletionItemKind.Method, "string", "public string Replace(string oldValue, string? newValue)"),
            new("Split", LspCompletionItemKind.Method, "string[]", "public string[] Split(char separator)"),
            new("IsNullOrEmpty", LspCompletionItemKind.Method, "bool", "public static bool IsNullOrEmpty(string? value)", IsStatic: true),
            new("IsNullOrWhiteSpace", LspCompletionItemKind.Method, "bool", "public static bool IsNullOrWhiteSpace(string? value)", IsStatic: true),
            new("Join", LspCompletionItemKind.Method, "string", "public static string Join(string? separator, IEnumerable<string?> values)", IsStatic: true),
            new("Empty", LspCompletionItemKind.Field, "string", "public static readonly string Empty", IsStatic: true)
        ],
        ["MathF"] =
        [
            new("Max", LspCompletionItemKind.Method, "float", "public static float Max(float x, float y)", IsStatic: true),
            new("Min", LspCompletionItemKind.Method, "float", "public static float Min(float x, float y)", IsStatic: true),
            new("Abs", LspCompletionItemKind.Method, "float", "public static float Abs(float x)", IsStatic: true),
            new("Round", LspCompletionItemKind.Method, "float", "public static float Round(float x)", IsStatic: true),
            new("Floor", LspCompletionItemKind.Method, "float", "public static float Floor(float x)", IsStatic: true),
            new("Ceiling", LspCompletionItemKind.Method, "float", "public static float Ceiling(float x)", IsStatic: true),
            new("PI", LspCompletionItemKind.Field, "float", "public const float PI = 3.1415927f", IsStatic: true)
        ],
        ["Math"] =
        [
            new("Max", LspCompletionItemKind.Method, "int", "public static T Max(T val1, T val2)", IsStatic: true),
            new("Min", LspCompletionItemKind.Method, "int", "public static T Min(T val1, T val2)", IsStatic: true),
            new("Clamp", LspCompletionItemKind.Method, "int", "public static T Clamp(T value, T min, T max)", IsStatic: true),
            new("Abs", LspCompletionItemKind.Method, "double", "public static double Abs(double value)", IsStatic: true),
            new("Round", LspCompletionItemKind.Method, "double", "public static double Round(double a)", IsStatic: true)
        ],
        ["Console"] =
        [
            new("WriteLine", LspCompletionItemKind.Method, "void", "public static void WriteLine(string? value)", IsStatic: true),
            new("Write", LspCompletionItemKind.Method, "void", "public static void Write(string? value)", IsStatic: true)
        ],
        ["Task"] =
        [
            new("CompletedTask", LspCompletionItemKind.Property, "Task", "public static Task CompletedTask { get; }", IsStatic: true),
            new("Delay", LspCompletionItemKind.Method, "Task", "public static Task Delay(int millisecondsDelay)", IsStatic: true),
            new("Run", LspCompletionItemKind.Method, "Task", "public static Task Run(Action action)", IsStatic: true),
            new("FromResult", LspCompletionItemKind.Method, "Task<T>", "public static Task<T> FromResult<T>(T result)", IsStatic: true),
            new("IsCompleted", LspCompletionItemKind.Property, "bool", "public bool IsCompleted { get; }"),
            new("Result", LspCompletionItemKind.Property, "T", "public T Result { get; }")
        ]
    };

    private static readonly LspCompletionItem[] CSharpKeywordCompletions =
    [
        new("public", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_public"),
        new("private", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_private"),
        new("protected", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_protected"),
        new("internal", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_internal"),
        new("static", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_static"),
        new("readonly", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_readonly"),
        new("sealed", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_sealed"),
        new("override", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_override"),
        new("async", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_async"),
        new("await", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_await"),
        new("class", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_class"),
        new("struct", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_struct"),
        new("record", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_record"),
        new("interface", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_interface"),
        new("enum", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_enum"),
        new("void", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_void"),
        new("var", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_var"),
        new("string", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_string"),
        new("int", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_int"),
        new("float", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_float"),
        new("double", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_double"),
        new("decimal", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_decimal"),
        new("bool", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_bool"),
        new("if", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_if"),
        new("else", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_else"),
        new("for", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_for"),
        new("foreach", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_foreach"),
        new("while", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_while"),
        new("switch", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_switch"),
        new("return", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_return"),
        new("new", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_new"),
        new("ref", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_ref"),
        new("out", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_out"),
        new("in", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_in"),
        new("this", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_this"),
        new("base", LspCompletionItemKind.Keyword, "C# keyword", SortText: "3_base"),
        new("true", LspCompletionItemKind.Keyword, "C# boolean literal", SortText: "3_true"),
        new("false", LspCompletionItemKind.Keyword, "C# boolean literal", SortText: "3_false"),
        new("null", LspCompletionItemKind.Keyword, "C# null literal", SortText: "3_null"),
        new("get", LspCompletionItemKind.Keyword, "C# accessor keyword", SortText: "3_get"),
        new("set", LspCompletionItemKind.Keyword, "C# accessor keyword", SortText: "3_set"),
        new("init", LspCompletionItemKind.Keyword, "C# accessor keyword", SortText: "3_init"),
        new("nameof", LspCompletionItemKind.Keyword, "C# operator", SortText: "3_nameof"),
        new("typeof", LspCompletionItemKind.Keyword, "C# operator", SortText: "3_typeof")
    ];

    public static List<LspCompletionItem> GetScriptCompletions(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string source,
        int offset,
        string linePrefix,
        IReadOnlyList<LspCompletionItem> scriptBuiltIns)
    {
        var enclosingType = FindEnclosingNestedType(indexed, offset);
        var locals = CollectEnclosingScopeLocals(source, indexed, enclosingType, offset);

        // 1. Dot member-access completion: e.g. SaveCommand.|, Vm.|, Vm.SaveCommand.|, e.|, ColorRgba.|, this.|, base.|
        if (TryExtractMemberAccessChain(linePrefix, out var chain))
        {
            return ResolveMemberChainCompletions(workspace, indexed, enclosingType, locals, chain, offset);
        }

        // 2. Identifier completion in scope
        var items = new List<LspCompletionItem>(64);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label))
            {
                items.Add(item);
            }
        }

        // 2a. Local variables & method/setter parameters (highest priority: 0_)
        for (var i = 0; i < locals.Count; i++)
        {
            var local = locals[i];
            AddUnique(new LspCompletionItem(
                local.Name,
                local.IsParameter ? LspCompletionItemKind.Variable : LspCompletionItemKind.Variable,
                local.IsParameter ? $"(parameter) {local.TypeName} {local.Name}" : $"(local) {local.TypeName} {local.Name}",
                SortText: "0_" + local.Name));
        }

        // 2b. If inside a nested class/struct/record (e.g. SaveFormViewModel):
        //     surface its own members FIRST, then inherited base-class members (ObservableObject)!
        if (enclosingType is not null)
        {
            AddTypeMembers(enclosingType.Members, "0_", AddUnique);
            AddInheritedMembers(workspace, indexed, enclosingType, "1_", AddUnique);

            // Outer component @param / <script> members and nested types at lower priority
            AddNestedTypesAndWorkspaceTypes(workspace, indexed, "2_", AddUnique);
            for (var i = 0; i < scriptBuiltIns.Count; i++)
            {
                AddUnique(scriptBuiltIns[i] with { SortText = "2_" + scriptBuiltIns[i].Label });
            }
            AddKeywords(AddUnique);
            return items;
        }

        // 2c. Top-level <script> (component body): @param + component members + nested types + built-ins + keywords
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            var p = indexed.Params[i];
            var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
            AddUnique(new LspCompletionItem(
                p.Name,
                LspCompletionItemKind.Property,
                $"@param {p.TypeName} {p.Name}{defStr}",
                SortText: "0_" + p.Name));
        }

        AddTypeMembers(indexed.ScriptMembers, "1_", AddUnique);
        AddNestedTypesAndWorkspaceTypes(workspace, indexed, "2_", AddUnique);
        for (var i = 0; i < scriptBuiltIns.Count; i++)
        {
            AddUnique(scriptBuiltIns[i] with { SortText = "2_" + scriptBuiltIns[i].Label });
        }
        AddKeywords(AddUnique);
        return items;
    }

    public static List<LspCompletionItem> GetTemplateExpressionCompletions(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        int offset,
        string linePrefix)
    {
        var locals = CollectTemplateLoopLocals(indexed, offset);

        // 1. Dot member-access completion inside {Vm.|}, bind:value={UserName.|}, onClick={() => EventLog.|}, @if (Vm.CanSave)
        if (TryExtractMemberAccessChain(linePrefix, out var chain))
        {
            return ResolveMemberChainCompletions(workspace, indexed, enclosingType: null, locals, chain, offset);
        }

        var items = new List<LspCompletionItem>(32);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

        // @for loop variables in scope
        for (var i = 0; i < indexed.LoopVariables.Count; i++)
        {
            var lv = indexed.LoopVariables[i];
            if (offset >= lv.ScopeStartOffset && offset <= lv.ScopeEndOffset)
            {
                AddUnique(new LspCompletionItem(
                    lv.Name,
                    LspCompletionItemKind.Variable,
                    lv.IsIndex ? "@for index (int)" : $"@for item from {lv.SourceExpression}",
                    SortText: "0_" + lv.Name));
            }
        }

        // @param properties
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            var p = indexed.Params[i];
            var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
            AddUnique(new LspCompletionItem(
                p.Name,
                LspCompletionItemKind.Property,
                $"@param {p.TypeName} {p.Name}{defStr}",
                SortText: "1_" + p.Name));
        }

        // Top-level <script> members
        AddTypeMembers(indexed.ScriptMembers, "2_", AddUnique);
        return items;
    }

    internal static IndexedCSharpType? FindEnclosingNestedType(IndexedWowDocument indexed, int offset)
    {
        IndexedCSharpType? best = null;
        var bestLen = int.MaxValue;
        for (var i = 0; i < indexed.NestedTypes.Count; i++)
        {
            var t = indexed.NestedTypes[i];
            if (offset >= t.BodyStartOffset && offset <= t.BodyEndOffset)
            {
                var len = t.BodyEndOffset - t.BodyStartOffset;
                if (len < bestLen)
                {
                    bestLen = len;
                    best = t;
                }
            }
        }
        return best;
    }

    internal static IndexedScriptMember? ResolveMemberInEnclosingScope(IndexedWowDocument indexed, string ident, int offset)
    {
        var enclosing = FindEnclosingNestedType(indexed, offset);
        if (enclosing is not null)
        {
            for (var i = 0; i < enclosing.Members.Count; i++)
            {
                if (string.Equals(enclosing.Members[i].Name, ident, StringComparison.Ordinal))
                {
                    return enclosing.Members[i];
                }
            }
        }

        for (var i = 0; i < indexed.ScriptMembers.Count; i++)
        {
            if (string.Equals(indexed.ScriptMembers[i].Name, ident, StringComparison.Ordinal))
            {
                return indexed.ScriptMembers[i];
            }
        }

        for (var i = 0; i < indexed.NestedTypes.Count; i++)
        {
            var t = indexed.NestedTypes[i];
            for (var j = 0; j < t.Members.Count; j++)
            {
                if (string.Equals(t.Members[j].Name, ident, StringComparison.Ordinal))
                {
                    return t.Members[j];
                }
            }
        }

        return null;
    }

    // =========================================================================
    // Dot-chain extraction and chained type resolution
    // =========================================================================

    private static bool TryExtractMemberAccessChain(string linePrefix, out List<string> segments)
    {
        segments = [];
        if (string.IsNullOrEmpty(linePrefix)) return false;

        var pos = linePrefix.Length;
        // Skip partial identifier currently being typed after the last '.' (e.g. `SaveCommand.Not|`)
        while (pos > 0 && WorkspaceSymbolIndex.IsIdentPart(linePrefix[pos - 1]))
        {
            pos--;
        }

        if (pos <= 0 || linePrefix[pos - 1] != '.')
        {
            return false;
        }

        // Walk backwards across `.ident` or `?.ident` segments
        while (pos > 0 && linePrefix[pos - 1] == '.')
        {
            pos--; // consume '.'
            if (pos > 0 && linePrefix[pos - 1] == '?') pos--; // consume optional '?' in '?.'

            // Skip optional call args `(...)` or indexer `[...]` attached to segment
            while (pos > 0 && (linePrefix[pos - 1] == ')' || linePrefix[pos - 1] == ']'))
            {
                var close = linePrefix[pos - 1];
                var open = close == ')' ? '(' : '[';
                var depth = 1;
                pos--;
                while (pos > 0 && depth > 0)
                {
                    pos--;
                    if (linePrefix[pos] == close) depth++;
                    else if (linePrefix[pos] == open) depth--;
                }
            }

            var endIdent = pos;
            while (pos > 0 && WorkspaceSymbolIndex.IsIdentPart(linePrefix[pos - 1]))
            {
                pos--;
            }

            if (endIdent == pos)
            {
                break;
            }

            segments.Add(linePrefix.Substring(pos, endIdent - pos));
        }

        if (segments.Count == 0) return false;
        segments.Reverse();
        return true;
    }

    private static List<LspCompletionItem> ResolveMemberChainCompletions(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        List<LocalSymbol> locals,
        List<string> chain,
        int offset)
    {
        var items = new List<LspCompletionItem>(32);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

        var rootName = chain[0];
        var isStaticAccess = false;
        string? currentType = ResolveRootIdentifierType(workspace, indexed, enclosingType, locals, rootName, offset, out isStaticAccess);

        // Walk intermediate segments: e.g. `Vm` -> `SaveCommand` -> `RelayCommand`
        for (var i = 1; i < chain.Count && !string.IsNullOrEmpty(currentType); i++)
        {
            currentType = ResolveMemberType(workspace, indexed, currentType!, chain[i]);
            isStaticAccess = false;
        }

        if (string.IsNullOrEmpty(currentType))
        {
            return items;
        }

        CollectAllMembersForType(workspace, indexed, currentType!, isStaticAccess, AddUnique);
        return items;
    }

    private static string? ResolveRootIdentifierType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        List<LocalSymbol> locals,
        string rootName,
        int offset,
        out bool isStaticAccess,
        int depth = 0,
        HashSet<string>? resolvingLoopVars = null)
    {
        isStaticAccess = false;
        if (depth > 8 || string.IsNullOrWhiteSpace(rootName))
        {
            return null;
        }

        if (rootName == "this")
        {
            return enclosingType?.Name;
        }
        if (rootName == "base")
        {
            return enclosingType is not null && enclosingType.BaseTypes.Count > 0
                ? enclosingType.BaseTypes[0]
                : null;
        }

        // 1. Local variables & parameters (skip untyped "var" placeholders from @for so step 5 resolves their element type)
        for (var i = locals.Count - 1; i >= 0; i--)
        {
            if (string.Equals(locals[i].Name, rootName, StringComparison.Ordinal))
            {
                if (!string.Equals(locals[i].TypeName, "var", StringComparison.Ordinal))
                {
                    return locals[i].TypeName;
                }
                break;
            }
        }

        // 2. Enclosing nested type's members & inherited members
        if (enclosingType is not null)
        {
            var memberType = FindMemberTypeOnType(workspace, indexed, enclosingType.Name, rootName);
            if (!string.IsNullOrEmpty(memberType)) return memberType;
        }

        // 3. @param properties
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            if (string.Equals(indexed.Params[i].Name, rootName, StringComparison.Ordinal))
            {
                return indexed.Params[i].TypeName;
            }
        }

        // 4. Top-level <script> members
        for (var i = 0; i < indexed.ScriptMembers.Count; i++)
        {
            var m = indexed.ScriptMembers[i];
            if (string.Equals(m.Name, rootName, StringComparison.Ordinal))
            {
                if (m.Kind == ScriptMemberKind.Type)
                {
                    isStaticAccess = true;
                    return m.Name;
                }
                return m.TypeName;
            }
        }

        // 5. @for loop variables in template (supports dotted SourceExpression like `Vm.Items` or `Items.Value` with cycle guard)
        for (var i = indexed.LoopVariables.Count - 1; i >= 0; i--)
        {
            var lv = indexed.LoopVariables[i];
            if (offset >= lv.ScopeStartOffset && offset <= lv.ScopeEndOffset &&
                string.Equals(lv.Name, rootName, StringComparison.Ordinal))
            {
                if (lv.IsIndex) return "int";
                resolvingLoopVars ??= new HashSet<string>(StringComparer.Ordinal);
                if (!resolvingLoopVars.Add(lv.Name))
                {
                    return null;
                }
                try
                {
                    var sourceType = ResolveExpressionChainType(
                        workspace,
                        indexed,
                        enclosingType,
                        locals,
                        lv.SourceExpression,
                        offset,
                        depth + 1,
                        resolvingLoopVars);
                    return ExtractElementType(sourceType);
                }
                finally
                {
                    resolvingLoopVars.Remove(lv.Name);
                }
            }
        }

        // 6. Static type name (ColorRgba., MathF., Console., VirtualKey., workspace .cs class, etc.)
        if (BuiltInTypeMembers.ContainsKey(rootName) || workspace.ResolveCSharpType(indexed, rootName) is not null)
        {
            isStaticAccess = true;
            return rootName;
        }

        return null;
    }

    private static string? ResolveExpressionChainType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        List<LocalSymbol> locals,
        string sourceExpression,
        int offset,
        int depth,
        HashSet<string>? resolvingLoopVars)
    {
        var trimmed = sourceExpression.Trim();
        if (trimmed.Length == 0 || depth > 8) return null;

        // Strip trailing null-forgiving '!' or empty invocation '()' on segments
        var rawSegments = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rawSegments.Length == 0) return null;

        var firstSeg = CleanSegmentIdentifier(rawSegments[0]);
        if (string.IsNullOrEmpty(firstSeg)) return null;

        var currentType = ResolveRootIdentifierType(
            workspace,
            indexed,
            enclosingType,
            locals,
            firstSeg,
            offset,
            out _,
            depth,
            resolvingLoopVars);

        for (var i = 1; i < rawSegments.Length && !string.IsNullOrEmpty(currentType); i++)
        {
            var seg = CleanSegmentIdentifier(rawSegments[i]);
            if (string.IsNullOrEmpty(seg)) return null;
            currentType = ResolveMemberType(workspace, indexed, currentType!, seg);
        }

        return currentType;
    }

    private static string CleanSegmentIdentifier(string segment)
    {
        var s = segment.Trim().TrimEnd('!', '?');
        var parenIdx = s.IndexOf('(');
        if (parenIdx > 0) s = s.Substring(0, parenIdx).Trim();
        var bracketIdx = s.IndexOf('[');
        if (bracketIdx > 0) s = s.Substring(0, bracketIdx).Trim();
        return s.TrimEnd('!', '?');
    }

    private static string? ResolveMemberType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string containerRawType,
        string memberName)
    {
        var genericArg = ExtractFirstGenericArg(containerRawType);
        var simple = NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(containerRawType));

        // 1. Built-in type catalog (supports generic T substitution like Signal<ColorRgba>.Value -> ColorRgba)
        if (BuiltInTypeMembers.TryGetValue(simple, out var builtIns))
        {
            for (var i = 0; i < builtIns.Length; i++)
            {
                if (string.Equals(builtIns[i].Name, memberName, StringComparison.Ordinal))
                {
                    return SubstituteGeneric(builtIns[i].ReturnType, genericArg);
                }
            }
        }

        // 2. Indexed type + base types
        var resolved = FindMemberTypeOnType(workspace, indexed, simple, memberName);
        return resolved is null ? null : SubstituteGeneric(resolved, genericArg);
    }

    private static string? FindMemberTypeOnType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string typeName,
        string memberName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(typeName)));

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (string.IsNullOrEmpty(cur) || !visited.Add(cur)) continue;

            var csType = workspace.ResolveCSharpType(indexed, cur);
            if (csType is not null)
            {
                for (var i = 0; i < csType.Members.Count; i++)
                {
                    if (string.Equals(csType.Members[i].Name, memberName, StringComparison.Ordinal))
                    {
                        return csType.Members[i].TypeName;
                    }
                }
                for (var i = 0; i < csType.BaseTypes.Count; i++)
                {
                    queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(csType.BaseTypes[i])));
                }
            }

            if (BuiltInTypeMembers.TryGetValue(cur, out var builtIns))
            {
                for (var i = 0; i < builtIns.Length; i++)
                {
                    if (string.Equals(builtIns[i].Name, memberName, StringComparison.Ordinal))
                    {
                        return builtIns[i].ReturnType;
                    }
                }
            }
        }

        return null;
    }

    private static void CollectAllMembersForType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string rawTypeName,
        bool staticOnly,
        Action<LspCompletionItem> emit)
    {
        var genericArg = ExtractFirstGenericArg(rawTypeName);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(rawTypeName)));

        var depth = 0;
        while (queue.Count > 0 && depth < 8)
        {
            var cur = queue.Dequeue();
            if (string.IsNullOrEmpty(cur) || !visited.Add(cur)) continue;
            var sortPrefix = depth == 0 ? "0_" : "1_";
            depth++;

            var csType = workspace.ResolveCSharpType(indexed, cur);
            if (csType is not null)
            {
                for (var i = 0; i < csType.Members.Count; i++)
                {
                    var m = csType.Members[i];
                    var isMemberStatic = m.Signature.Contains(" static ", StringComparison.Ordinal) ||
                                         m.Signature.StartsWith("static ", StringComparison.Ordinal) ||
                                         m.Signature.Contains(" const ", StringComparison.Ordinal) ||
                                         csType.Kind == "enum";
                    if (staticOnly && !isMemberStatic) continue;
                    if (!staticOnly && isMemberStatic && csType.Kind != "enum") continue;

                    // Skip private members of external types when accessing via dot on another instance
                    if (m.Signature.StartsWith("private ", StringComparison.Ordinal) &&
                        !string.Equals(csType.Uri, indexed.Uri, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    emit(new LspCompletionItem(
                        m.Name,
                        MapMemberKind(m.Kind),
                        SubstituteGeneric(m.Signature, genericArg),
                        SortText: sortPrefix + m.Name));
                }

                for (var i = 0; i < csType.BaseTypes.Count; i++)
                {
                    queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(csType.BaseTypes[i])));
                }
            }

            if (BuiltInTypeMembers.TryGetValue(cur, out var builtIns))
            {
                for (var i = 0; i < builtIns.Length; i++)
                {
                    var b = builtIns[i];
                    if (staticOnly && !b.IsStatic) continue;
                    if (!staticOnly && b.IsStatic) continue;

                    emit(new LspCompletionItem(
                        b.Name,
                        b.Kind,
                        SubstituteGeneric(b.Detail, genericArg),
                        SortText: sortPrefix + b.Name));
                }
            }
        }
    }

    // =========================================================================
    // Enclosing scope parameter / local variable extraction
    // =========================================================================

    private readonly record struct LocalSymbol(string Name, string TypeName, bool IsParameter);

    private static List<LocalSymbol> CollectTemplateLoopLocals(IndexedWowDocument indexed, int offset)
    {
        var list = new List<LocalSymbol>();
        for (var i = 0; i < indexed.LoopVariables.Count; i++)
        {
            var lv = indexed.LoopVariables[i];
            if (offset >= lv.ScopeStartOffset && offset <= lv.ScopeEndOffset)
            {
                list.Add(new LocalSymbol(lv.Name, lv.IsIndex ? "int" : "var", IsParameter: false));
            }
        }
        return list;
    }

    private static List<LocalSymbol> CollectEnclosingScopeLocals(
        string source,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        int offset)
    {
        var locals = new List<LocalSymbol>();
        var members = enclosingType is not null ? enclosingType.Members : indexed.ScriptMembers;

        IndexedScriptMember? enclosingMember = null;
        for (var i = 0; i < members.Count; i++)
        {
            var m = members[i];
            if (m.EndOffset > m.StartOffset && offset >= m.StartOffset && offset <= m.EndOffset)
            {
                enclosingMember = m;
                break;
            }
        }

        if (enclosingMember is null) return locals;

        // 1. Property setter implicit `value` parameter
        if (enclosingMember.Kind == ScriptMemberKind.Property)
        {
            var bodySlice = source.Substring(enclosingMember.StartOffset, Math.Max(0, Math.Min(offset, source.Length) - enclosingMember.StartOffset));
            if (bodySlice.Contains("set", StringComparison.Ordinal) || bodySlice.Contains("init", StringComparison.Ordinal))
            {
                locals.Add(new LocalSymbol("value", enclosingMember.TypeName, IsParameter: true));
            }
        }

        // 2. Method parameters: `public void OnRoutedClick(RoutedEvent e)`
        if (enclosingMember.Kind == ScriptMemberKind.Method)
        {
            var openParen = source.IndexOf('(', enclosingMember.StartOffset);
            if (openParen >= 0 && openParen < offset)
            {
                var closeParen = FindMatchingClose(source, openParen + 1, Math.Min(source.Length, enclosingMember.EndOffset), '(', ')');
                if (closeParen > openParen)
                {
                    ParseParameterDeclarations(source, openParen + 1, closeParen, locals);
                }
            }
        }

        // 3. Local variable declarations before `offset`: `var x = ...;`, `Type y = ...;`
        var scanStart = enclosingMember.StartOffset;
        var scanEnd = Math.Min(offset, source.Length);
        var bodyBrace = source.IndexOf('{', scanStart);
        if (bodyBrace >= 0 && bodyBrace < scanEnd)
        {
            ScanLocalDeclarations(source, bodyBrace + 1, scanEnd, locals);
        }

        return locals;
    }

    private static void ParseParameterDeclarations(string src, int start, int end, List<LocalSymbol> locals)
    {
        var pos = start;
        var segStart = pos;
        var angleDepth = 0;
        while (pos <= end)
        {
            var atEnd = pos == end;
            var c = atEnd ? ',' : src[pos];
            if (!atEnd && c == '<') angleDepth++;
            else if (!atEnd && c == '>' && angleDepth > 0) angleDepth--;
            else if (atEnd || (c == ',' && angleDepth == 0))
            {
                var raw = src.Substring(segStart, Math.Max(0, pos - segStart));
                var eq = raw.IndexOf('=');
                if (eq >= 0) raw = raw.Substring(0, eq);
                raw = raw.Trim();
                // Strip leading parameter modifiers (ref/out/in/params/this)
                var parts = raw.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    var name = parts[^1];
                    var typeStartIdx = 0;
                    while (typeStartIdx < parts.Length - 1 && parts[typeStartIdx] is "ref" or "out" or "in" or "params" or "this" or "scoped")
                    {
                        typeStartIdx++;
                    }
                    if (typeStartIdx < parts.Length - 1 && WorkspaceSymbolIndex.IsIdentStart(name[0]))
                    {
                        var typeName = string.Join(" ", parts, typeStartIdx, parts.Length - 1 - typeStartIdx);
                        locals.Add(new LocalSymbol(name, typeName, IsParameter: true));
                    }
                }
                segStart = pos + 1;
            }
            pos++;
        }
    }

    private static void ScanLocalDeclarations(string src, int start, int end, List<LocalSymbol> locals)
    {
        var pos = start;
        while (pos < end)
        {
            var lineEnd = pos;
            while (lineEnd < end && src[lineEnd] != '\n' && src[lineEnd] != ';') lineEnd++;
            var line = src.Substring(pos, lineEnd - pos).Trim();
            if (line.Length > 4 && !line.StartsWith("//", StringComparison.Ordinal))
            {
                // Match `var name = ...` or `TypeName name = ...`
                var eq = line.IndexOf('=');
                if (eq > 0 && (eq + 1 >= line.Length || (line[eq + 1] != '=' && line[eq + 1] != '>')))
                {
                    var lhs = line.Substring(0, eq).Trim();
                    var lastSpace = lhs.LastIndexOfAny([' ', '\t']);
                    if (lastSpace > 0 && lastSpace + 1 < lhs.Length)
                    {
                        var typePart = lhs.Substring(0, lastSpace).Trim();
                        var namePart = lhs.Substring(lastSpace + 1).Trim();
                        if (typePart.StartsWith("const ", StringComparison.Ordinal))
                        {
                            typePart = typePart.Substring("const ".Length).Trim();
                        }
                        if (IsValidIdentifier(namePart) && IsLikelyTypeExpression(typePart))
                        {
                            var resolvedType = typePart == "var"
                                ? InferTypeFromRhs(line.Substring(eq + 1).Trim())
                                : typePart;
                            locals.Add(new LocalSymbol(namePart, resolvedType, IsParameter: false));
                        }
                    }
                }
            }
            pos = lineEnd + 1;
        }
    }

    private static string InferTypeFromRhs(string rhs)
    {
        if (rhs.StartsWith("new ", StringComparison.Ordinal))
        {
            var rest = rhs.Substring(4).TrimStart();
            var stop = rest.IndexOfAny(['(', '{', ' ', '\t']);
            return stop > 0 ? rest.Substring(0, stop) : rest;
        }
        if (rhs.StartsWith('"') || rhs.StartsWith("$\"", StringComparison.Ordinal) || rhs.StartsWith("@\"", StringComparison.Ordinal))
        {
            return "string";
        }
        if (rhs == "true" || rhs == "false") return "bool";
        if (rhs.Length > 0 && char.IsAsciiDigit(rhs[0]))
        {
            if (rhs.EndsWith('f') || rhs.EndsWith('F')) return "float";
            if (rhs.EndsWith('m') || rhs.EndsWith('M')) return "decimal";
            if (rhs.Contains('.')) return "double";
            return "int";
        }
        return "var";
    }

    // =========================================================================
    // Helper utilities
    // =========================================================================

    private static void AddTypeMembers(IReadOnlyList<IndexedScriptMember> members, string sortPrefix, Action<LspCompletionItem> emit)
    {
        for (var i = 0; i < members.Count; i++)
        {
            var m = members[i];
            emit(new LspCompletionItem(
                m.Name,
                MapMemberKind(m.Kind),
                m.Signature,
                SortText: sortPrefix + m.Name));
        }
    }

    private static void AddInheritedMembers(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType type,
        string sortPrefix,
        Action<LspCompletionItem> emit)
    {
        for (var i = 0; i < type.BaseTypes.Count; i++)
        {
            CollectAllMembersForType(workspace, indexed, type.BaseTypes[i], staticOnly: false, item =>
            {
                emit(item with { SortText = sortPrefix + item.Label });
            });
        }
    }

    private static void AddNestedTypesAndWorkspaceTypes(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string sortPrefix,
        Action<LspCompletionItem> emit)
    {
        for (var i = 0; i < indexed.NestedTypes.Count; i++)
        {
            var t = indexed.NestedTypes[i];
            emit(new LspCompletionItem(t.Name, LspCompletionItemKind.Class, t.Signature, SortText: sortPrefix + t.Name));
        }

        foreach (var kv in BuiltInTypeMembers)
        {
            if (char.IsUpper(kv.Key[0]))
            {
                emit(new LspCompletionItem(kv.Key, LspCompletionItemKind.Class, $"type {kv.Key}", SortText: sortPrefix + kv.Key));
            }
        }

        var addedWorkspace = 0;
        foreach (var wt in workspace.AllWorkspaceCSharpTypes)
        {
            if (addedWorkspace >= 120) break;
            if (!string.IsNullOrEmpty(wt.Namespace) &&
                !string.Equals(wt.Namespace, indexed.Namespace, StringComparison.Ordinal) &&
                !indexed.Ast.Usings.Contains(wt.Namespace))
            {
                continue;
            }
            emit(new LspCompletionItem(wt.Name, LspCompletionItemKind.Class, wt.Signature, SortText: sortPrefix + wt.Name));
            addedWorkspace++;
        }
    }

    private static void AddKeywords(Action<LspCompletionItem> emit)
    {
        for (var i = 0; i < CSharpKeywordCompletions.Length; i++)
        {
            emit(CSharpKeywordCompletions[i]);
        }
    }

    private static int MapMemberKind(ScriptMemberKind kind) => kind switch
    {
        ScriptMemberKind.Method => LspCompletionItemKind.Method,
        ScriptMemberKind.Property => LspCompletionItemKind.Property,
        ScriptMemberKind.Type => LspCompletionItemKind.Class,
        _ => LspCompletionItemKind.Field
    };

    private static string NormalizeTypeAlias(string typeName) => typeName switch
    {
        "String" => "string",
        "Int32" => "int",
        "Single" => "float",
        "Double" => "double",
        "Boolean" => "bool",
        _ => typeName
    };

    private static string? ExtractFirstGenericArg(string rawType)
    {
        var lt = rawType.IndexOf('<');
        var gt = rawType.LastIndexOf('>');
        if (lt < 0 || gt <= lt + 1) return null;
        var inner = rawType.Substring(lt + 1, gt - lt - 1).Trim();
        var depth = 0;
        for (var i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '<') depth++;
            else if (inner[i] == '>' && depth > 0) depth--;
            else if (inner[i] == ',' && depth == 0) return inner.Substring(0, i).Trim();
        }
        return inner;
    }

    private static string? ExtractElementType(string? collectionType)
    {
        if (string.IsNullOrEmpty(collectionType)) return null;
        var trimmed = collectionType.Trim();
        if (trimmed.EndsWith("[]", StringComparison.Ordinal))
        {
            return trimmed.Substring(0, trimmed.Length - 2);
        }
        // Unwrap Signal<List<T>> -> List<T> -> T
        var simple = WorkspaceSymbolIndex.StripTypeDecorators(trimmed);
        if (simple is "Signal" or "Computed")
        {
            return ExtractElementType(ExtractFirstGenericArg(trimmed));
        }
        return ExtractFirstGenericArg(trimmed);
    }

    private static string SubstituteGeneric(string text, string? genericArg)
    {
        if (string.IsNullOrEmpty(genericArg)) return text;
        if (text == "T") return genericArg!;
        if (text == "T?") return genericArg + "?";
        return text;
    }

    private static int FindMatchingClose(string s, int start, int end, char open, char close)
    {
        var depth = 1;
        for (var i = start; i < end; i++)
        {
            if (s[i] == open) depth++;
            else if (s[i] == close)
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static bool IsValidIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s) || !WorkspaceSymbolIndex.IsIdentStart(s[0])) return false;
        for (var i = 1; i < s.Length; i++)
        {
            if (!WorkspaceSymbolIndex.IsIdentPart(s[i])) return false;
        }
        return true;
    }

    private static bool IsLikelyTypeExpression(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (s is "return" or "if" or "else" or "case" or "await" or "throw" or "yield") return false;
        if (s.Contains(' ') || s.Contains('(') || s.Contains('"')) return false;
        return WorkspaceSymbolIndex.IsIdentStart(s[0]);
    }
}
