using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Context-aware, zero-reflection C# IntelliSense completion and member resolution engine for
/// <c>&lt;script&gt;</c> blocks, C+D <c>@component</c> bodies, template C# expressions
/// (<c>{expr}</c>, <c>@if (...)</c>, <c>@for (...)</c>, <c>@switch (...)</c>), and C# <c>.cs</c> files
/// referencing <c>.wowui</c> components.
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
        ["IReadOnlySignal"] =
        [
            new("Value", LspCompletionItemKind.Property, "T", "T Value { get; } — reads reactive signal value with fine-grained dependency tracking"),
            new("Peek", LspCompletionItemKind.Method, "T", "T Peek() — reads current value without registering a reactive dependency"),
            new("Subscribe", LspCompletionItemKind.Method, "IDisposable", "IDisposable Subscribe(Action<T> listener)"),
            new("SubscriberCount", LspCompletionItemKind.Property, "int", "int SubscriberCount { get; }")
        ],
        ["Computed"] =
        [
            new("Value", LspCompletionItemKind.Property, "T", "public T Value { get; } — lazily evaluated memoized derived value"),
            new("Peek", LspCompletionItemKind.Method, "T", "public T Peek() — reads without registering a reactive dependency"),
            new("Dispose", LspCompletionItemKind.Method, "void", "public void Dispose()")
        ],
        ["WowComponent"] =
        [
            new("UnmountToken", LspCompletionItemKind.Property, "CancellationToken", "protected CancellationToken UnmountToken { get; } — canceled automatically when component unmounts"),
            new("RootNode", LspCompletionItemKind.Property, "NodeId", "public NodeId RootNode { get; } — root arena node mounted by this component"),
            new("DefaultSlot", LspCompletionItemKind.Property, "object?", "public SlotContent? DefaultSlot { get; set; } — default child slot content"),
            new("OnMounted", LspCompletionItemKind.Method, "void", "protected virtual void OnMounted()"),
            new("OnUnmounting", LspCompletionItemKind.Method, "void", "protected virtual void OnUnmounting()"),
            new("OnParametersUpdated", LspCompletionItemKind.Method, "void", "public virtual void OnParametersUpdated()"),
            new("OnMountedAsync", LspCompletionItemKind.Method, "Task", "protected virtual Task OnMountedAsync(CancellationToken ct)"),
            new("RunAsync", LspCompletionItemKind.Method, "Task", "protected Task RunAsync(Func<CancellationToken, Task> work)"),
            new("SetSlot", LspCompletionItemKind.Method, "void", "public void SetSlot(string name, SlotContent content)"),
            new("GetSlot", LspCompletionItemKind.Method, "object?", "protected SlotContent? GetSlot(string name)"),
            new("HasSlot", LspCompletionItemKind.Method, "bool", "protected bool HasSlot(string name)")
        ],
        ["DeclarativeComponent"] =
        [
            new("Render", LspCompletionItemKind.Method, "UiNode", "protected abstract UiNode Render()"),
            new("BuildStyles", LspCompletionItemKind.Method, "void", "protected virtual void BuildStyles(StyleSheetBuilder css, in AliasToken token)"),
            new("StyleKey", LspCompletionItemKind.Property, "ComponentStyleKey", "public virtual ComponentStyleKey StyleKey { get; }"),
            new("UnmountToken", LspCompletionItemKind.Property, "CancellationToken", "protected CancellationToken UnmountToken { get; }"),
            new("RootNode", LspCompletionItemKind.Property, "NodeId", "public NodeId RootNode { get; }"),
            new("DefaultSlot", LspCompletionItemKind.Property, "object?", "public SlotContent? DefaultSlot { get; set; }"),
            new("OnMounted", LspCompletionItemKind.Method, "void", "protected virtual void OnMounted()"),
            new("OnUnmounting", LspCompletionItemKind.Method, "void", "protected virtual void OnUnmounting()"),
            new("OnParametersUpdated", LspCompletionItemKind.Method, "void", "public virtual void OnParametersUpdated()"),
            new("OnMountedAsync", LspCompletionItemKind.Method, "Task", "protected virtual Task OnMountedAsync(CancellationToken ct)"),
            new("RunAsync", LspCompletionItemKind.Method, "Task", "protected Task RunAsync(Func<CancellationToken, Task> work)")
        ],
        ["AntComponentBase"] =
        [
            new("UnmountToken", LspCompletionItemKind.Property, "CancellationToken", "protected CancellationToken UnmountToken { get; }"),
            new("RootNode", LspCompletionItemKind.Property, "NodeId", "public NodeId RootNode { get; }"),
            new("DefaultSlot", LspCompletionItemKind.Property, "object?", "public SlotContent? DefaultSlot { get; set; }"),
            new("OnMounted", LspCompletionItemKind.Method, "void", "protected virtual void OnMounted()"),
            new("OnUnmounting", LspCompletionItemKind.Method, "void", "protected virtual void OnUnmounting()"),
            new("OnParametersUpdated", LspCompletionItemKind.Method, "void", "public virtual void OnParametersUpdated()"),
            new("OnMountedAsync", LspCompletionItemKind.Method, "Task", "protected virtual Task OnMountedAsync(CancellationToken ct)"),
            new("RunAsync", LspCompletionItemKind.Method, "Task", "protected Task RunAsync(Func<CancellationToken, Task> work)")
        ],
        ["Ui"] =
        [
            new("Div", LspCompletionItemKind.Method, "UiNode", "public static UiNode Div(params UiNode[] children)", IsStatic: true),
            new("Span", LspCompletionItemKind.Method, "UiNode", "public static UiNode Span(params UiNode[] children)", IsStatic: true),
            new("Text", LspCompletionItemKind.Method, "UiNode", "public static UiNode Text(string content)", IsStatic: true),
            new("Button", LspCompletionItemKind.Method, "UiNode", "public static UiNode Button(string label)", IsStatic: true),
            new("Input", LspCompletionItemKind.Method, "UiNode", "public static UiNode Input(Signal<string> binding)", IsStatic: true),
            new("Slot", LspCompletionItemKind.Method, "UiNode", "public static UiNode Slot(string? name = null)", IsStatic: true),
            new("Component", LspCompletionItemKind.Method, "UiNode", "public static UiNode Component<T>(Func<T> factory) where T : WowComponent", IsStatic: true),
            new("If", LspCompletionItemKind.Method, "UiNode", "public static UiNode If(Func<bool> condition, Func<UiNode> whenTrue)", IsStatic: true),
            new("For", LspCompletionItemKind.Method, "UiNode", "public static UiNode For<T, TKey>(Func<IEnumerable<T>> items, Func<T, TKey> keySelector, Func<T, UiNode> render)", IsStatic: true)
        ],
        ["UiAsyncRuntime"] =
        [
            new("RunFireAndForget", LspCompletionItemKind.Method, "void", "public static void RunFireAndForget(Func<Task> taskFactory)", IsStatic: true)
        ],
        ["CancellationToken"] =
        [
            new("None", LspCompletionItemKind.Property, "CancellationToken", "public static CancellationToken None { get; }", IsStatic: true),
            new("IsCancellationRequested", LspCompletionItemKind.Property, "bool", "public bool IsCancellationRequested { get; }"),
            new("CanBeCanceled", LspCompletionItemKind.Property, "bool", "public bool CanBeCanceled { get; }"),
            new("ThrowIfCancellationRequested", LspCompletionItemKind.Method, "void", "public void ThrowIfCancellationRequested()"),
            new("Register", LspCompletionItemKind.Method, "IDisposable", "public CancellationTokenRegistration Register(Action callback)")
        ],
        ["Func"] =
        [
            new("Invoke", LspCompletionItemKind.Method, "T", "public T Invoke(...)")
        ],
        ["Action"] =
        [
            new("Invoke", LspCompletionItemKind.Method, "void", "public void Invoke(...)")
        ],
        ["ElementStateFlags"] =
        [
            new("None", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.None", IsStatic: true),
            new("Hover", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Hover", IsStatic: true),
            new("Active", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Active", IsStatic: true),
            new("Focus", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Focus", IsStatic: true),
            new("FocusVisible", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.FocusVisible", IsStatic: true),
            new("Disabled", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Disabled", IsStatic: true),
            new("Checked", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Checked", IsStatic: true),
            new("Selected", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Selected", IsStatic: true),
            new("Loading", LspCompletionItemKind.Enum, "ElementStateFlags", "ElementStateFlags.Loading", IsStatic: true)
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
        ],
        ["ValueTask"] =
        [
            new("CompletedTask", LspCompletionItemKind.Property, "ValueTask", "public static ValueTask CompletedTask { get; }", IsStatic: true),
            new("IsCompleted", LspCompletionItemKind.Property, "bool", "public bool IsCompleted { get; }"),
            new("Result", LspCompletionItemKind.Property, "T", "public T Result { get; }")
        ],
        ["int"] =
        [
            new("Parse", LspCompletionItemKind.Method, "int", "public static int Parse(string s)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? s, out int result)", IsStatic: true),
            new("MaxValue", LspCompletionItemKind.Field, "int", "public const int MaxValue = 2147483647", IsStatic: true),
            new("MinValue", LspCompletionItemKind.Field, "int", "public const int MinValue = -2147483648", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)"),
            new("CompareTo", LspCompletionItemKind.Method, "int", "public int CompareTo(int value)")
        ],
        ["long"] =
        [
            new("Parse", LspCompletionItemKind.Method, "long", "public static long Parse(string s)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? s, out long result)", IsStatic: true),
            new("MaxValue", LspCompletionItemKind.Field, "long", "public const long MaxValue", IsStatic: true),
            new("MinValue", LspCompletionItemKind.Field, "long", "public const long MinValue", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)")
        ],
        ["float"] =
        [
            new("Parse", LspCompletionItemKind.Method, "float", "public static float Parse(string s)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? s, out float result)", IsStatic: true),
            new("IsNaN", LspCompletionItemKind.Method, "bool", "public static bool IsNaN(float f)", IsStatic: true),
            new("IsFinite", LspCompletionItemKind.Method, "bool", "public static bool IsFinite(float f)", IsStatic: true),
            new("NaN", LspCompletionItemKind.Field, "float", "public const float NaN", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)")
        ],
        ["double"] =
        [
            new("Parse", LspCompletionItemKind.Method, "double", "public static double Parse(string s)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? s, out double result)", IsStatic: true),
            new("IsNaN", LspCompletionItemKind.Method, "bool", "public static bool IsNaN(double d)", IsStatic: true),
            new("IsFinite", LspCompletionItemKind.Method, "bool", "public static bool IsFinite(double d)", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)")
        ],
        ["decimal"] =
        [
            new("Parse", LspCompletionItemKind.Method, "decimal", "public static decimal Parse(string s)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? s, out decimal result)", IsStatic: true),
            new("Zero", LspCompletionItemKind.Field, "decimal", "public const decimal Zero = 0m", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)")
        ],
        ["bool"] =
        [
            new("Parse", LspCompletionItemKind.Method, "bool", "public static bool Parse(string value)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? value, out bool result)", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString()")
        ],
        ["StringBuilder"] =
        [
            new("Append", LspCompletionItemKind.Method, "StringBuilder", "public StringBuilder Append(string? value)"),
            new("AppendLine", LspCompletionItemKind.Method, "StringBuilder", "public StringBuilder AppendLine(string? value = null)"),
            new("Insert", LspCompletionItemKind.Method, "StringBuilder", "public StringBuilder Insert(int index, string? value)"),
            new("Remove", LspCompletionItemKind.Method, "StringBuilder", "public StringBuilder Remove(int startIndex, int length)"),
            new("Replace", LspCompletionItemKind.Method, "StringBuilder", "public StringBuilder Replace(string oldValue, string? newValue)"),
            new("Clear", LspCompletionItemKind.Method, "StringBuilder", "public StringBuilder Clear()"),
            new("Length", LspCompletionItemKind.Property, "int", "public int Length { get; set; }"),
            new("ToString", LspCompletionItemKind.Method, "string", "public override string ToString()")
        ],
        ["DateTime"] =
        [
            new("Now", LspCompletionItemKind.Property, "DateTime", "public static DateTime Now { get; }", IsStatic: true),
            new("UtcNow", LspCompletionItemKind.Property, "DateTime", "public static DateTime UtcNow { get; }", IsStatic: true),
            new("Today", LspCompletionItemKind.Property, "DateTime", "public static DateTime Today { get; }", IsStatic: true),
            new("MinValue", LspCompletionItemKind.Field, "DateTime", "public static readonly DateTime MinValue", IsStatic: true),
            new("MaxValue", LspCompletionItemKind.Field, "DateTime", "public static readonly DateTime MaxValue", IsStatic: true),
            new("Parse", LspCompletionItemKind.Method, "DateTime", "public static DateTime Parse(string s)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? s, out DateTime result)", IsStatic: true),
            new("Year", LspCompletionItemKind.Property, "int", "public int Year { get; }"),
            new("Month", LspCompletionItemKind.Property, "int", "public int Month { get; }"),
            new("Day", LspCompletionItemKind.Property, "int", "public int Day { get; }"),
            new("Hour", LspCompletionItemKind.Property, "int", "public int Hour { get; }"),
            new("Minute", LspCompletionItemKind.Property, "int", "public int Minute { get; }"),
            new("Second", LspCompletionItemKind.Property, "int", "public int Second { get; }"),
            new("DayOfWeek", LspCompletionItemKind.Property, "DayOfWeek", "public DayOfWeek DayOfWeek { get; }"),
            new("Date", LspCompletionItemKind.Property, "DateTime", "public DateTime Date { get; }"),
            new("TimeOfDay", LspCompletionItemKind.Property, "TimeSpan", "public TimeSpan TimeOfDay { get; }"),
            new("AddDays", LspCompletionItemKind.Method, "DateTime", "public DateTime AddDays(double value)"),
            new("AddHours", LspCompletionItemKind.Method, "DateTime", "public DateTime AddHours(double value)"),
            new("AddMinutes", LspCompletionItemKind.Method, "DateTime", "public DateTime AddMinutes(double value)"),
            new("AddSeconds", LspCompletionItemKind.Method, "DateTime", "public DateTime AddSeconds(double value)"),
            new("ToLocalTime", LspCompletionItemKind.Method, "DateTime", "public DateTime ToLocalTime()"),
            new("ToUniversalTime", LspCompletionItemKind.Method, "DateTime", "public DateTime ToUniversalTime()"),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)")
        ],
        ["TimeSpan"] =
        [
            new("Zero", LspCompletionItemKind.Field, "TimeSpan", "public static readonly TimeSpan Zero", IsStatic: true),
            new("FromMilliseconds", LspCompletionItemKind.Method, "TimeSpan", "public static TimeSpan FromMilliseconds(double value)", IsStatic: true),
            new("FromSeconds", LspCompletionItemKind.Method, "TimeSpan", "public static TimeSpan FromSeconds(double value)", IsStatic: true),
            new("FromMinutes", LspCompletionItemKind.Method, "TimeSpan", "public static TimeSpan FromMinutes(double value)", IsStatic: true),
            new("FromHours", LspCompletionItemKind.Method, "TimeSpan", "public static TimeSpan FromHours(double value)", IsStatic: true),
            new("FromDays", LspCompletionItemKind.Method, "TimeSpan", "public static TimeSpan FromDays(double value)", IsStatic: true),
            new("TotalMilliseconds", LspCompletionItemKind.Property, "double", "public double TotalMilliseconds { get; }"),
            new("TotalSeconds", LspCompletionItemKind.Property, "double", "public double TotalSeconds { get; }"),
            new("TotalMinutes", LspCompletionItemKind.Property, "double", "public double TotalMinutes { get; }"),
            new("TotalHours", LspCompletionItemKind.Property, "double", "public double TotalHours { get; }")
        ],
        ["Guid"] =
        [
            new("NewGuid", LspCompletionItemKind.Method, "Guid", "public static Guid NewGuid()", IsStatic: true),
            new("Empty", LspCompletionItemKind.Field, "Guid", "public static readonly Guid Empty", IsStatic: true),
            new("Parse", LspCompletionItemKind.Method, "Guid", "public static Guid Parse(string input)", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse(string? input, out Guid result)", IsStatic: true),
            new("ToString", LspCompletionItemKind.Method, "string", "public string ToString(string? format = null)")
        ],
        ["Path"] =
        [
            new("Combine", LspCompletionItemKind.Method, "string", "public static string Combine(params string[] paths)", IsStatic: true),
            new("Join", LspCompletionItemKind.Method, "string", "public static string Join(params string?[] paths)", IsStatic: true),
            new("GetFileName", LspCompletionItemKind.Method, "string", "public static string GetFileName(string path)", IsStatic: true),
            new("GetFileNameWithoutExtension", LspCompletionItemKind.Method, "string", "public static string GetFileNameWithoutExtension(string path)", IsStatic: true),
            new("GetExtension", LspCompletionItemKind.Method, "string", "public static string GetExtension(string path)", IsStatic: true),
            new("GetDirectoryName", LspCompletionItemKind.Method, "string?", "public static string? GetDirectoryName(string? path)", IsStatic: true),
            new("GetFullPath", LspCompletionItemKind.Method, "string", "public static string GetFullPath(string path)", IsStatic: true)
        ],
        ["File"] =
        [
            new("Exists", LspCompletionItemKind.Method, "bool", "public static bool Exists(string? path)", IsStatic: true),
            new("ReadAllText", LspCompletionItemKind.Method, "string", "public static string ReadAllText(string path)", IsStatic: true),
            new("ReadAllTextAsync", LspCompletionItemKind.Method, "Task<string>", "public static Task<string> ReadAllTextAsync(string path, CancellationToken ct = default)", IsStatic: true),
            new("WriteAllText", LspCompletionItemKind.Method, "void", "public static void WriteAllText(string path, string? contents)", IsStatic: true),
            new("WriteAllTextAsync", LspCompletionItemKind.Method, "Task", "public static Task WriteAllTextAsync(string path, string? contents, CancellationToken ct = default)", IsStatic: true),
            new("ReadAllBytes", LspCompletionItemKind.Method, "byte[]", "public static byte[] ReadAllBytes(string path)", IsStatic: true),
            new("Delete", LspCompletionItemKind.Method, "void", "public static void Delete(string path)", IsStatic: true)
        ],
        ["Directory"] =
        [
            new("Exists", LspCompletionItemKind.Method, "bool", "public static bool Exists(string? path)", IsStatic: true),
            new("CreateDirectory", LspCompletionItemKind.Method, "DirectoryInfo", "public static DirectoryInfo CreateDirectory(string path)", IsStatic: true),
            new("GetFiles", LspCompletionItemKind.Method, "string[]", "public static string[] GetFiles(string path, string searchPattern = \"*\")", IsStatic: true),
            new("GetDirectories", LspCompletionItemKind.Method, "string[]", "public static string[] GetDirectories(string path)", IsStatic: true)
        ],
        ["Environment"] =
        [
            new("NewLine", LspCompletionItemKind.Property, "string", "public static string NewLine { get; }", IsStatic: true),
            new("CurrentDirectory", LspCompletionItemKind.Property, "string", "public static string CurrentDirectory { get; set; }", IsStatic: true),
            new("MachineName", LspCompletionItemKind.Property, "string", "public static string MachineName { get; }", IsStatic: true),
            new("UserName", LspCompletionItemKind.Property, "string", "public static string UserName { get; }", IsStatic: true),
            new("GetEnvironmentVariable", LspCompletionItemKind.Method, "string?", "public static string? GetEnvironmentVariable(string variable)", IsStatic: true)
        ],
        ["JsonSerializer"] =
        [
            new("Serialize", LspCompletionItemKind.Method, "string", "public static string Serialize<T>(T value, JsonTypeInfo<T> jsonTypeInfo)", IsStatic: true),
            new("Deserialize", LspCompletionItemKind.Method, "T?", "public static T? Deserialize<T>(string json, JsonTypeInfo<T> jsonTypeInfo)", IsStatic: true)
        ],
        ["Regex"] =
        [
            new("IsMatch", LspCompletionItemKind.Method, "bool", "public static bool IsMatch(string input, string pattern)", IsStatic: true),
            new("Match", LspCompletionItemKind.Method, "Match", "public static Match Match(string input, string pattern)", IsStatic: true),
            new("Matches", LspCompletionItemKind.Method, "MatchCollection", "public static MatchCollection Matches(string input, string pattern)", IsStatic: true),
            new("Replace", LspCompletionItemKind.Method, "string", "public static string Replace(string input, string pattern, string replacement)", IsStatic: true)
        ],
        ["HttpClient"] =
        [
            new("GetStringAsync", LspCompletionItemKind.Method, "Task<string>", "public Task<string> GetStringAsync(string? requestUri, CancellationToken ct = default)"),
            new("GetAsync", LspCompletionItemKind.Method, "Task<HttpResponseMessage>", "public Task<HttpResponseMessage> GetAsync(string? requestUri, CancellationToken ct = default)"),
            new("PostAsync", LspCompletionItemKind.Method, "Task<HttpResponseMessage>", "public Task<HttpResponseMessage> PostAsync(string? requestUri, HttpContent? content, CancellationToken ct = default)"),
            new("BaseAddress", LspCompletionItemKind.Property, "Uri?", "public Uri? BaseAddress { get; set; }"),
            new("Timeout", LspCompletionItemKind.Property, "TimeSpan", "public TimeSpan Timeout { get; set; }"),
            new("Dispose", LspCompletionItemKind.Method, "void", "public void Dispose()")
        ],
        ["CancellationTokenSource"] =
        [
            new("Token", LspCompletionItemKind.Property, "CancellationToken", "public CancellationToken Token { get; }"),
            new("Cancel", LspCompletionItemKind.Method, "void", "public void Cancel()"),
            new("CancelAfter", LspCompletionItemKind.Method, "void", "public void CancelAfter(int millisecondsDelay)"),
            new("IsCancellationRequested", LspCompletionItemKind.Property, "bool", "public bool IsCancellationRequested { get; }"),
            new("Dispose", LspCompletionItemKind.Method, "void", "public void Dispose()")
        ],
        ["Exception"] =
        [
            new("Message", LspCompletionItemKind.Property, "string", "public virtual string Message { get; }"),
            new("StackTrace", LspCompletionItemKind.Property, "string?", "public virtual string? StackTrace { get; }"),
            new("InnerException", LspCompletionItemKind.Property, "Exception?", "public Exception? InnerException { get; }"),
            new("ToString", LspCompletionItemKind.Method, "string", "public override string ToString()")
        ],
        ["HashSet"] =
        [
            new("Add", LspCompletionItemKind.Method, "bool", "public bool Add(T item)"),
            new("Remove", LspCompletionItemKind.Method, "bool", "public bool Remove(T item)"),
            new("Contains", LspCompletionItemKind.Method, "bool", "public bool Contains(T item)"),
            new("Clear", LspCompletionItemKind.Method, "void", "public void Clear()"),
            new("Count", LspCompletionItemKind.Property, "int", "public int Count { get; }")
        ],
        ["IEnumerable"] =
        [
            new("GetEnumerator", LspCompletionItemKind.Method, "IEnumerator<T>", "IEnumerator<T> GetEnumerator()")
        ],
        ["IReadOnlyList"] =
        [
            new("Count", LspCompletionItemKind.Property, "int", "int Count { get; }")
        ],
        ["IList"] =
        [
            new("Add", LspCompletionItemKind.Method, "void", "void Add(T item)"),
            new("Remove", LspCompletionItemKind.Method, "bool", "bool Remove(T item)"),
            new("Clear", LspCompletionItemKind.Method, "void", "void Clear()"),
            new("Contains", LspCompletionItemKind.Method, "bool", "bool Contains(T item)"),
            new("Count", LspCompletionItemKind.Property, "int", "int Count { get; }")
        ],
        ["Enum"] =
        [
            new("Parse", LspCompletionItemKind.Method, "TEnum", "public static TEnum Parse<TEnum>(string value) where TEnum : struct", IsStatic: true),
            new("TryParse", LspCompletionItemKind.Method, "bool", "public static bool TryParse<TEnum>(string? value, out TEnum result) where TEnum : struct", IsStatic: true),
            new("GetValues", LspCompletionItemKind.Method, "TEnum[]", "public static TEnum[] GetValues<TEnum>() where TEnum : struct", IsStatic: true),
            new("GetNames", LspCompletionItemKind.Method, "string[]", "public static string[] GetNames<TEnum>() where TEnum : struct", IsStatic: true)
        ],
        ["Convert"] =
        [
            new("ToInt32", LspCompletionItemKind.Method, "int", "public static int ToInt32(object? value)", IsStatic: true),
            new("ToDouble", LspCompletionItemKind.Method, "double", "public static double ToDouble(object? value)", IsStatic: true),
            new("ToBoolean", LspCompletionItemKind.Method, "bool", "public static bool ToBoolean(object? value)", IsStatic: true),
            new("ToBase64String", LspCompletionItemKind.Method, "string", "public static string ToBase64String(byte[] inArray)", IsStatic: true),
            new("FromBase64String", LspCompletionItemKind.Method, "byte[]", "public static byte[] FromBase64String(string s)", IsStatic: true)
        ],
        ["Nullable"] =
        [
            new("HasValue", LspCompletionItemKind.Property, "bool", "public bool HasValue { get; }"),
            new("Value", LspCompletionItemKind.Property, "T", "public T Value { get; }"),
            new("GetValueOrDefault", LspCompletionItemKind.Method, "T", "public T GetValueOrDefault(T defaultValue = default)")
        ],
        ["Array"] =
        [
            new("Length", LspCompletionItemKind.Property, "int", "public int Length { get; }"),
            new("Empty", LspCompletionItemKind.Method, "T[]", "public static T[] Empty<T>()", IsStatic: true),
            new("Sort", LspCompletionItemKind.Method, "void", "public static void Sort<T>(T[] array)", IsStatic: true),
            new("IndexOf", LspCompletionItemKind.Method, "int", "public static int IndexOf<T>(T[] array, T value)", IsStatic: true)
        ],
        ["ThemeEngine"] =
        [
            new("Resolve", LspCompletionItemKind.Method, "ResolvedTheme", "public static ResolvedTheme Resolve(ThemeConfig? config = null)", IsStatic: true)
        ],
        ["Debug"] =
        [
            new("WriteLine", LspCompletionItemKind.Method, "void", "public static void WriteLine(string? message)", IsStatic: true),
            new("Assert", LspCompletionItemKind.Method, "void", "public static void Assert(bool condition, string? message = null)", IsStatic: true)
        ]
    };

    private static readonly BuiltInMember[] LinqExtensionMembers =
    [
        new("Where", LspCompletionItemKind.Method, "IEnumerable<T>", "(extension) IEnumerable<T> Where(Func<T, bool> predicate)"),
        new("Select", LspCompletionItemKind.Method, "IEnumerable<TResult>", "(extension) IEnumerable<TResult> Select<TResult>(Func<T, TResult> selector)"),
        new("First", LspCompletionItemKind.Method, "T", "(extension) T First(Func<T, bool>? predicate = null)"),
        new("FirstOrDefault", LspCompletionItemKind.Method, "T?", "(extension) T? FirstOrDefault(Func<T, bool>? predicate = null)"),
        new("Last", LspCompletionItemKind.Method, "T", "(extension) T Last(Func<T, bool>? predicate = null)"),
        new("LastOrDefault", LspCompletionItemKind.Method, "T?", "(extension) T? LastOrDefault(Func<T, bool>? predicate = null)"),
        new("SingleOrDefault", LspCompletionItemKind.Method, "T?", "(extension) T? SingleOrDefault(Func<T, bool>? predicate = null)"),
        new("Any", LspCompletionItemKind.Method, "bool", "(extension) bool Any(Func<T, bool>? predicate = null)"),
        new("All", LspCompletionItemKind.Method, "bool", "(extension) bool All(Func<T, bool> predicate)"),
        new("Count", LspCompletionItemKind.Method, "int", "(extension) int Count(Func<T, bool>? predicate = null)"),
        new("OrderBy", LspCompletionItemKind.Method, "IEnumerable<T>", "(extension) IOrderedEnumerable<T> OrderBy<TKey>(Func<T, TKey> keySelector)"),
        new("OrderByDescending", LspCompletionItemKind.Method, "IEnumerable<T>", "(extension) IOrderedEnumerable<T> OrderByDescending<TKey>(Func<T, TKey> keySelector)"),
        new("Distinct", LspCompletionItemKind.Method, "IEnumerable<T>", "(extension) IEnumerable<T> Distinct()"),
        new("Take", LspCompletionItemKind.Method, "IEnumerable<T>", "(extension) IEnumerable<T> Take(int count)"),
        new("Skip", LspCompletionItemKind.Method, "IEnumerable<T>", "(extension) IEnumerable<T> Skip(int count)"),
        new("ToList", LspCompletionItemKind.Method, "List<T>", "(extension) List<T> ToList()"),
        new("ToArray", LspCompletionItemKind.Method, "T[]", "(extension) T[] ToArray()"),
        new("Sum", LspCompletionItemKind.Method, "int", "(extension) numeric Sum(Func<T, ...> selector)"),
        new("Min", LspCompletionItemKind.Method, "T?", "(extension) T? Min()"),
        new("Max", LspCompletionItemKind.Method, "T?", "(extension) T? Max()")
    ];

    private static readonly BuiltInMember[] ObjectBaseMembers =
    [
        new("ToString", LspCompletionItemKind.Method, "string", "public virtual string? ToString()"),
        new("Equals", LspCompletionItemKind.Method, "bool", "public virtual bool Equals(object? obj)"),
        new("GetHashCode", LspCompletionItemKind.Method, "int", "public virtual int GetHashCode()"),
        new("GetType", LspCompletionItemKind.Method, "Type", "public Type GetType()")
    ];

    private static readonly HashSet<string> EnumerableCollectionTypes = new(StringComparer.Ordinal)
    {
        "List", "ObservableCollection", "IEnumerable", "IReadOnlyList", "IList", "ICollection", "IReadOnlyCollection", "HashSet", "Queue", "Stack", "Array"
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

    private const string CurrentComponentTypeSentinel = "__WOWUI_CURRENT_COMPONENT__";

    internal static readonly Dictionary<string, string> WellKnownTypeNamespaces = new(StringComparer.Ordinal)
    {
        ["Signal"] = "WowUI.Reactive",
        ["IReadOnlySignal"] = "WowUI.Reactive",
        ["Computed"] = "WowUI.Reactive",
        ["ReactiveEffect"] = "WowUI.Reactive",
        ["ReactiveScheduler"] = "WowUI.Reactive",
        ["WowComponent"] = "WowUI.Core",
        ["WowPreviewAttribute"] = "WowUI.Core",
        ["NodeId"] = "WowUI.Core",
        ["NodeArena"] = "WowUI.Core",
        ["RoutedEvent"] = "WowUI.Core",
        ["VirtualKey"] = "WowUI.Core",
        ["KeyModifiers"] = "WowUI.Core",
        ["ElementStateFlags"] = "WowUI.Core",
        ["DisposableBag"] = "WowUI.Core",
        ["ColorRgba"] = "WowUI.Style",
        ["FastColor"] = "WowUI.Style",
        ["ThemeConfig"] = "WowUI.Style",
        ["ThemeEngine"] = "WowUI.Style",
        ["ResolvedTheme"] = "WowUI.Style",
        ["AliasToken"] = "WowUI.Style",
        ["SeedToken"] = "WowUI.Style",
        ["SeedTokenPatch"] = "WowUI.Style",
        ["StyleSheetBuilder"] = "WowUI.Style",
        ["DeclarativeComponent"] = "WowUI.Controls",
        ["Ui"] = "WowUI.Controls",
        ["UiNode"] = "WowUI.Controls",
        ["UiAsyncRuntime"] = "WowUI.Controls",
        ["ObservableObject"] = "CommunityToolkit.Mvvm.ComponentModel",
        ["RelayCommand"] = "CommunityToolkit.Mvvm.Input",
        ["AsyncRelayCommand"] = "CommunityToolkit.Mvvm.Input",
        ["ICommand"] = "System.Windows.Input",
        ["ObservableCollection"] = "System.Collections.ObjectModel",
        ["List"] = "System.Collections.Generic",
        ["Dictionary"] = "System.Collections.Generic",
        ["HashSet"] = "System.Collections.Generic",
        ["Task"] = "System.Threading.Tasks",
        ["ValueTask"] = "System.Threading.Tasks",
        ["CancellationToken"] = "System.Threading",
        ["CancellationTokenSource"] = "System.Threading",
        ["StringBuilder"] = "System.Text",
        ["JsonSerializer"] = "System.Text.Json",
        ["Regex"] = "System.Text.RegularExpressions",
        ["HttpClient"] = "System.Net.Http",
        ["Path"] = "System.IO",
        ["File"] = "System.IO",
        ["Directory"] = "System.IO",
        ["Debug"] = "System.Diagnostics",
        ["IEnumerable"] = "System.Collections.Generic",
        ["IReadOnlyList"] = "System.Collections.Generic",
        ["IList"] = "System.Collections.Generic",
        ["DateTime"] = "System",
        ["TimeSpan"] = "System",
        ["Guid"] = "System",
        ["Environment"] = "System",
        ["Convert"] = "System",
        ["Exception"] = "System",
        ["Enum"] = "System",
        ["Math"] = "System",
        ["MathF"] = "System",
        ["Console"] = "System"
    };

    /// <summary>Returns the canonical namespace for a well-known WowUI/BCL type name, if known.</summary>
    public static bool TryGetWellKnownNamespace(string simpleTypeName, out string ns)
        => WellKnownTypeNamespaces.TryGetValue(simpleTypeName, out ns!);

    public static List<LspCompletionItem> GetScriptCompletions(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string source,
        int offset,
        string linePrefix,
        IReadOnlyList<LspCompletionItem> scriptBuiltIns)
    {
        var enclosingType = FindEnclosingNestedType(indexed, offset);
        var locals = CollectEnclosingScopeLocals(workspace, source, indexed, enclosingType, offset);

        // 1. Dot member-access completion: e.g. SaveCommand.|, Vm.|, Vm.SaveCommand.|, e.|, ColorRgba.|, this.|, base.|
        if (TryExtractMemberAccessChain(linePrefix, out var chain))
        {
            return ResolveMemberChainCompletions(workspace, indexed, enclosingType, locals, chain, offset);
        }

        var items = new List<LspCompletionItem>(64);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

        // 1b. Target-typed `= new |` constructor suggestion (e.g. `List<string> items = new |`)
        if (TryExtractNewTargetType(linePrefix, out var targetNewType))
        {
            AddUnique(new LspCompletionItem(
                targetNewType,
                LspCompletionItemKind.Class,
                $"Construct new {targetNewType}(...)",
                InsertText: targetNewType + "()",
                SortText: "00_" + targetNewType));
        }

        // 2a. Local variables & method/setter parameters
        for (var i = 0; i < locals.Count; i++)
        {
            var local = locals[i];
            AddUnique(new LspCompletionItem(
                local.Name,
                LspCompletionItemKind.Variable,
                local.IsParameter ? $"(parameter) {local.TypeName} {local.Name}" : $"(local) {local.TypeName} {local.Name}",
                SortText: "0_" + local.Name));
        }

        // 2b. Inside nested type (e.g. SaveFormViewModel)
        var activePrefix = ExtractTrailingIdent(linePrefix);
        if (enclosingType is not null)
        {
            AddTypeMembers(enclosingType.Members, "0_", AddUnique);
            AddInheritedMembers(workspace, indexed, enclosingType, "1_", AddUnique);
            AddNestedTypesAndWorkspaceTypes(workspace, indexed, "2_", AddUnique, activePrefix);
            for (var i = 0; i < scriptBuiltIns.Count; i++)
            {
                AddUnique(AttachWellKnownAutoUsing(indexed, scriptBuiltIns[i] with { SortText = "2_" + scriptBuiltIns[i].Label }));
            }
            AddKeywords(AddUnique);
            return items;
        }

        // 2c. Top-level <script> or @component body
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
        AddTypeMembers(workspace.GetCodeBehindMembers(indexed), "1_", AddUnique);

        // Inherited component base members (e.g. UnmountToken, OnMounted, RunAsync)
        var baseType = !string.IsNullOrWhiteSpace(indexed.Ast.BaseType) ? indexed.Ast.BaseType!.Trim() : "WowComponent";
        CollectAllMembersForType(workspace, indexed, baseType, staticOnly: false, item =>
        {
            AddUnique(item with { SortText = "2_" + item.Label });
        });

        AddNestedTypesAndWorkspaceTypes(workspace, indexed, "2_", AddUnique, activePrefix);
        for (var i = 0; i < scriptBuiltIns.Count; i++)
        {
            AddUnique(AttachWellKnownAutoUsing(indexed, scriptBuiltIns[i] with { SortText = "2_" + scriptBuiltIns[i].Label }));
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

        if (TryExtractMemberAccessChain(linePrefix, out var chain))
        {
            return ResolveMemberChainCompletions(workspace, indexed, enclosingType: null, locals, chain, offset);
        }

        var items = new List<LspCompletionItem>(64);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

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

        AddTypeMembers(indexed.ScriptMembers, "2_", AddUnique);
        AddTypeMembers(workspace.GetCodeBehindMembers(indexed), "2_", AddUnique);

        // Also offer in-scope + auto-importable types/enums (e.g. AntButtonType, ColorRgba, VirtualKey) and basic literals
        var activePrefix = ExtractTrailingIdent(linePrefix);
        AddNestedTypesAndWorkspaceTypes(workspace, indexed, "3_", AddUnique, activePrefix);
        AddUnique(new LspCompletionItem("true", LspCompletionItemKind.Keyword, "C# boolean literal", SortText: "5_true"));
        AddUnique(new LspCompletionItem("false", LspCompletionItemKind.Keyword, "C# boolean literal", SortText: "5_false"));
        AddUnique(new LspCompletionItem("null", LspCompletionItemKind.Keyword, "C# null literal", SortText: "5_null"));
        AddUnique(new LspCompletionItem("new", LspCompletionItemKind.Keyword, "C# object creation", SortText: "5_new"));
        return items;
    }

    public static List<LspCompletionItem> GetComponentHeaderTypeCompletions(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed)
    {
        var items = new List<LspCompletionItem>(48);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

        string[] primitives = ["string", "int", "bool", "float", "double", "decimal", "object"];
        for (var i = 0; i < primitives.Length; i++)
        {
            AddUnique(new LspCompletionItem(primitives[i], LspCompletionItemKind.Keyword, "C# primitive type", SortText: "0_" + primitives[i]));
        }

        string[] commonTypes = ["IReadOnlySignal", "Signal", "Action", "Func", "Task", "ValueTask", "CancellationToken", "ColorRgba", "NodeId", "RoutedEvent", "List", "Dictionary"];
        for (var i = 0; i < commonTypes.Length; i++)
        {
            AddUnique(new LspCompletionItem(commonTypes[i], LspCompletionItemKind.Class, $"type {commonTypes[i]}", SortText: "1_" + commonTypes[i]));
        }

        AddNestedTypesAndWorkspaceTypes(workspace, indexed, "1_", AddUnique);
        return items;
    }

    /// <summary>
    /// Provides bidirectional C# -> <c>.wowui</c> completions inside a <c>.cs</c> file:
    /// object initializer properties for <c>new WowUiComponent { ... }</c>, component class names after <c>new </c>,
    /// and slot names inside <c>.Slot("...")</c>.
    /// </summary>
    public static List<LspCompletionItem> GetCSharpFileCompletions(
        WorkspaceSymbolIndex workspace,
        IndexedCSharpFile csFile,
        string source,
        int offset,
        string linePrefix)
    {
        var items = new List<LspCompletionItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

        // 1. Inside .Slot("|" chained after Ui.Component(() => new EditorCard ...))
        if (TryFindSlotStringContextInCSharp(source, offset, out var slotTargetType))
        {
            var slotContract = workspace.ResolveComponentFromCSharpFile(csFile, slotTargetType);
            if (slotContract is not null)
            {
                for (var i = 0; i < slotContract.StaticSlots.Count; i++)
                {
                    var s = slotContract.StaticSlots[i];
                    if (!string.IsNullOrEmpty(s.Name))
                    {
                        AddUnique(new LspCompletionItem(
                            s.Name!,
                            LspCompletionItemKind.Property,
                            $"Named slot of {slotContract.FullName}",
                            SortText: "0_" + s.Name));
                    }
                }
                if (items.Count > 0) return items;
            }
        }

        // 2. Inside `new ComponentName { ... }` object initializer at property name position
        if (TryFindEnclosingObjectInitializer(source, offset, out var initTypeName, out var atMemberNamePos) && atMemberNamePos)
        {
            var contract = workspace.ResolveComponentFromCSharpFile(csFile, initTypeName);
            if (contract is not null)
            {
                for (var i = 0; i < contract.Parameters.Count; i++)
                {
                    var p = contract.Parameters[i];
                    var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                    AddUnique(new LspCompletionItem(
                        p.Name,
                        p.IsEventDelegate ? LspCompletionItemKind.Event : LspCompletionItemKind.Property,
                        $"{contract.Name}.{p.Name}: {p.TypeName}{defStr}",
                        InsertText: $"{p.Name} = ",
                        SortText: "0_" + p.Name));
                }
                return items;
            }
        }

        // 3. After `new ` -> offer visible .wowui component class names
        if (IsAfterNewKeyword(linePrefix))
        {
            var visible = workspace.GetVisibleComponentsForCSharpFile(csFile);
            for (var i = 0; i < visible.Count; i++)
            {
                var c = visible[i];
                AddUnique(new LspCompletionItem(
                    c.Name,
                    LspCompletionItemKind.Class,
                    $"WowUI component ({c.FullName})",
                    SortText: "0_" + c.Name));
            }
        }

        return items;
    }

    internal static bool TryFindEnclosingObjectInitializer(
        string source,
        int offset,
        out string typeName,
        out bool atMemberNamePosition)
    {
        typeName = string.Empty;
        atMemberNamePosition = false;
        if (string.IsNullOrEmpty(source) || offset <= 0) return false;

        var pos = Math.Min(offset - 1, source.Length - 1);
        var braceDepth = 0;
        var parenDepth = 0;
        var sawEqualsInCurrentEntry = false;
        var openBracePos = -1;

        while (pos >= 0)
        {
            var c = source[pos];
            if (c == '}') { braceDepth++; pos--; continue; }
            if (c == '{')
            {
                if (braceDepth == 0)
                {
                    openBracePos = pos;
                    break;
                }
                braceDepth--;
                pos--;
                continue;
            }
            if (c == ')') { parenDepth++; pos--; continue; }
            if (c == '(')
            {
                if (parenDepth == 0) return false;
                parenDepth--;
                pos--;
                continue;
            }

            if (braceDepth == 0 && parenDepth == 0)
            {
                if (c == ',')
                {
                    // Previous member entry finished; everything before this comma doesn't affect current entry
                    sawEqualsInCurrentEntry = false;
                    // Keep walking backwards to find the enclosing '{'
                    pos--;
                    while (pos >= 0)
                    {
                        var ch = source[pos];
                        if (ch == '}') braceDepth++;
                        else if (ch == '{')
                        {
                            if (braceDepth == 0) { openBracePos = pos; break; }
                            braceDepth--;
                        }
                        pos--;
                    }
                    break;
                }
                if (c == '=' && (pos == 0 || source[pos - 1] != '=') && (pos + 1 >= source.Length || source[pos + 1] != '>'))
                {
                    sawEqualsInCurrentEntry = true;
                }
            }
            pos--;
        }

        if (openBracePos <= 0) return false;

        // Inspect tokens immediately preceding `{` for `new TypeName` or `new TypeName()`
        var back = openBracePos - 1;
        while (back >= 0 && char.IsWhiteSpace(source[back])) back--;

        // Skip optional constructor args `(...)`
        if (back >= 0 && source[back] == ')')
        {
            var pDepth = 1;
            back--;
            while (back >= 0 && pDepth > 0)
            {
                if (source[back] == ')') pDepth++;
                else if (source[back] == '(') pDepth--;
                back--;
            }
            while (back >= 0 && char.IsWhiteSpace(source[back])) back--;
        }

        // Skip optional generic args `<...>`
        if (back >= 0 && source[back] == '>')
        {
            var aDepth = 1;
            back--;
            while (back >= 0 && aDepth > 0)
            {
                if (source[back] == '>') aDepth++;
                else if (source[back] == '<') aDepth--;
                back--;
            }
            while (back >= 0 && char.IsWhiteSpace(source[back])) back--;
        }

        var nameEnd = back + 1;
        while (back >= 0 && (WorkspaceSymbolIndex.IsIdentPart(source[back]) || source[back] == '.'))
        {
            back--;
        }
        var nameStart = back + 1;
        if (nameEnd <= nameStart) return false;
        var candidate = source.Substring(nameStart, nameEnd - nameStart);

        while (back >= 0 && char.IsWhiteSpace(source[back])) back--;
        var kwEnd = back + 1;
        while (back >= 0 && WorkspaceSymbolIndex.IsIdentPart(source[back])) back--;
        var kwStart = back + 1;
        if (kwEnd <= kwStart || !source.AsSpan(kwStart, kwEnd - kwStart).SequenceEqual("new".AsSpan()))
        {
            return false;
        }

        typeName = candidate;
        atMemberNamePosition = !sawEqualsInCurrentEntry;
        return true;
    }

    internal static bool TryFindSlotStringContextInCSharp(string source, int offset, out string componentTypeName)
    {
        componentTypeName = string.Empty;
        if (string.IsNullOrEmpty(source) || offset <= 0) return false;

        // Check if cursor is inside `.Slot("..."`
        var lineStart = source.LastIndexOf('\n', Math.Min(offset - 1, source.Length - 1));
        var start = lineStart < 0 ? 0 : lineStart + 1;
        var prefix = source.Substring(start, Math.Min(offset, source.Length) - start);
        var slotIdx = prefix.LastIndexOf(".Slot(", StringComparison.Ordinal);
        if (slotIdx < 0) return false;

        var afterSlot = prefix.Substring(slotIdx + ".Slot(".Length).TrimStart();
        if (!afterSlot.StartsWith('"')) return false;
        // Must still be inside the first string literal (or right on it)
        var secondQuote = afterSlot.IndexOf('"', 1);
        if (secondQuote >= 0 && afterSlot.IndexOf(',', secondQuote) >= 0) return false;

        // Look backwards from `.Slot(` for `new <ComponentName>` within preceding 600 chars
        var searchStart = Math.Max(0, start + slotIdx - 600);
        var slice = source.Substring(searchStart, start + slotIdx - searchStart);
        var compIdx = slice.LastIndexOf("Ui.Component", StringComparison.Ordinal);
        if (compIdx < 0) return false;

        var newIdx = slice.IndexOf("new ", compIdx, StringComparison.Ordinal);
        if (newIdx < 0) return false;
        var p = newIdx + 4;
        while (p < slice.Length && char.IsWhiteSpace(slice[p])) p++;
        var tStart = p;
        while (p < slice.Length && (WorkspaceSymbolIndex.IsIdentPart(slice[p]) || slice[p] == '.')) p++;
        if (p <= tStart) return false;
        componentTypeName = slice.Substring(tStart, p - tStart);
        return true;
    }

    private static bool IsAfterNewKeyword(string linePrefix)
    {
        var pos = linePrefix.Length;
        while (pos > 0 && WorkspaceSymbolIndex.IsIdentPart(linePrefix[pos - 1])) pos--;
        if (pos == 0 || !char.IsWhiteSpace(linePrefix[pos - 1])) return false;
        while (pos > 0 && char.IsWhiteSpace(linePrefix[pos - 1])) pos--;
        var end = pos;
        while (pos > 0 && WorkspaceSymbolIndex.IsIdentPart(linePrefix[pos - 1])) pos--;
        return end - pos == 3 && linePrefix.AsSpan(pos, 3).SequenceEqual("new".AsSpan());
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

    internal static IndexedScriptMember? ResolveMemberInEnclosingScope(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string ident,
        int offset)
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

        var codeBehind = workspace.GetCodeBehindMembers(indexed);
        for (var i = 0; i < codeBehind.Count; i++)
        {
            if (string.Equals(codeBehind[i].Name, ident, StringComparison.Ordinal))
            {
                return codeBehind[i];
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

    /// <summary>
    /// Resolves a chained dot-member reference under the cursor (e.g. <c>T.MyPlugins</c>, <c>Drafts.SaveAsync</c>,
    /// <c>Copy.Value.Saving</c>) to its declaring <see cref="IndexedScriptMember"/> across workspace <c>.cs</c> types.
    /// </summary>
    internal static bool TryResolveChainedMemberAtCursor(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string source,
        int offset,
        string lineText,
        int col,
        out IndexedScriptMember? member,
        out string? ownerTypeName)
    {
        member = null;
        ownerTypeName = null;
        if (string.IsNullOrEmpty(lineText)) return false;

        // Extract identifier around col
        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !WorkspaceSymbolIndex.IsIdentPart(lineText[probe]) && WorkspaceSymbolIndex.IsIdentPart(lineText[probe - 1]))
        {
            probe--;
        }
        if (probe < 0 || !WorkspaceSymbolIndex.IsIdentPart(lineText[probe])) return false;

        var idStart = probe;
        while (idStart > 0 && WorkspaceSymbolIndex.IsIdentPart(lineText[idStart - 1])) idStart--;
        var idEnd = probe + 1;
        while (idEnd < lineText.Length && WorkspaceSymbolIndex.IsIdentPart(lineText[idEnd])) idEnd++;

        var memberName = lineText.Substring(idStart, idEnd - idStart);
        var beforeIdent = lineText.Substring(0, idStart);
        if (!TryExtractMemberAccessChain(beforeIdent, out var chain) || chain.Count == 0)
        {
            return false;
        }

        var enclosingType = FindEnclosingNestedType(indexed, offset);
        var inCSharpBody = enclosingType is not null ||
            (!indexed.Ast.ScriptSpan.IsEmpty && offset >= indexed.Ast.ScriptSpan.StartOffset && offset <= indexed.Ast.ScriptSpan.EndOffset) ||
            (!indexed.Ast.ComponentBodySpan.IsEmpty && offset >= indexed.Ast.ComponentBodySpan.StartOffset && offset <= indexed.Ast.ComponentBodySpan.EndOffset && (indexed.Ast.ReturnSpan.IsEmpty || offset < indexed.Ast.ReturnSpan.StartOffset));
        var locals = inCSharpBody
            ? CollectEnclosingScopeLocals(workspace, source, indexed, enclosingType, offset)
            : CollectTemplateLoopLocals(indexed, offset);

        var currentType = ResolveRootIdentifierType(workspace, indexed, enclosingType, locals, chain[0], offset, out _);
        for (var i = 1; i < chain.Count && !string.IsNullOrEmpty(currentType); i++)
        {
            currentType = ResolveMemberType(workspace, indexed, currentType!, chain[i]);
        }

        if (string.IsNullOrEmpty(currentType)) return false;

        if (currentType == CurrentComponentTypeSentinel)
        {
            var localMatch = ResolveMemberInEnclosingScope(workspace, indexed, memberName, offset);
            if (localMatch is not null)
            {
                member = localMatch;
                ownerTypeName = indexed.ComponentName;
                return true;
            }
            return false;
        }

        var found = FindIndexedMemberOnType(workspace, indexed, currentType!, memberName, out var owner);
        if (found is not null)
        {
            member = found;
            ownerTypeName = owner;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Determines whether an attribute event binding expression (e.g. <c>SaveTxtAsync</c>, <c>OnSave</c>,
    /// <c>async () => ...</c>) produces or represents an async <c>Task</c>/<c>ValueTask</c> delegate,
    /// used to diagnose sync/async delegate mismatches (<c>WOW029</c>).
    /// </summary>
    internal static bool IsAsyncDelegateExpression(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string rawExpr,
        int offset)
    {
        if (string.IsNullOrWhiteSpace(rawExpr)) return false;
        var expr = rawExpr.Trim();
        if (expr.Length >= 2 && expr[0] == '{' && expr[expr.Length - 1] == '}')
        {
            expr = expr.Substring(1, expr.Length - 2).Trim();
        }
        if (expr.Length == 0) return false;

        // Explicit async lambda: `async () => ...` or `async e => ...`
        if (expr.StartsWith("async ", StringComparison.Ordinal) || expr.StartsWith("async(", StringComparison.Ordinal))
        {
            return true;
        }

        // Ignore compound / lambda sync wrappers like `() => UiAsyncRuntime.RunFireAndForget(...)`
        if (expr.Contains("=>", StringComparison.Ordinal) || expr.Contains('(', StringComparison.Ordinal))
        {
            return false;
        }

        // Single identifier: check @param, <script>, .wowui.cs code-behind
        if (IsValidIdentifier(expr))
        {
            for (var i = 0; i < indexed.Params.Count; i++)
            {
                if (string.Equals(indexed.Params[i].Name, expr, StringComparison.Ordinal))
                {
                    WorkspaceSymbolIndex.ClassifyDelegateType(indexed.Params[i].TypeName, out _, out var isAsync, out _);
                    return isAsync;
                }
            }

            var member = ResolveMemberInEnclosingScope(workspace, indexed, expr, offset);
            if (member is not null)
            {
                return IsAsyncMemberOrDelegate(member);
            }
            return false;
        }

        // Dotted chain: e.g. Vm.SaveAsync or Drafts.SaveAsync
        var dot = expr.LastIndexOf('.');
        if (dot > 0 && dot + 1 < expr.Length)
        {
            var memberName = expr.Substring(dot + 1).Trim();
            var containerExpr = expr.Substring(0, dot).Trim();
            var locals = CollectTemplateLoopLocals(indexed, offset);
            var containerType = ResolveExpressionChainType(workspace, indexed, enclosingType: null, locals, containerExpr, offset, depth: 0, resolvingLoopVars: null);
            if (!string.IsNullOrEmpty(containerType))
            {
                var found = FindIndexedMemberOnType(workspace, indexed, containerType!, memberName, out _);
                if (found is not null)
                {
                    return IsAsyncMemberOrDelegate(found);
                }
            }
        }

        return false;
    }

    private static bool IsAsyncMemberOrDelegate(IndexedScriptMember member)
    {
        if (member.Kind == ScriptMemberKind.Method)
        {
            var retSimple = WorkspaceSymbolIndex.StripTypeDecorators(member.TypeName);
            return retSimple is "Task" or "ValueTask";
        }

        WorkspaceSymbolIndex.ClassifyDelegateType(member.TypeName, out _, out var isAsync, out _);
        return isAsync;
    }

    // =========================================================================
    // Dot-chain extraction and chained type resolution
    // =========================================================================

    private static bool TryExtractMemberAccessChain(string linePrefix, out List<string> segments)
    {
        segments = [];
        if (string.IsNullOrEmpty(linePrefix)) return false;

        var pos = linePrefix.Length;
        while (pos > 0 && WorkspaceSymbolIndex.IsIdentPart(linePrefix[pos - 1]))
        {
            pos--;
        }

        if (pos <= 0 || linePrefix[pos - 1] != '.')
        {
            return false;
        }

        while (pos > 0 && linePrefix[pos - 1] == '.')
        {
            pos--;
            if (pos > 0 && linePrefix[pos - 1] == '?') pos--;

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
        var currentType = ResolveRootIdentifierType(workspace, indexed, enclosingType, locals, rootName, offset, out isStaticAccess);

        for (var i = 1; i < chain.Count && !string.IsNullOrEmpty(currentType); i++)
        {
            currentType = ResolveMemberType(workspace, indexed, currentType!, chain[i]);
            isStaticAccess = false;
        }

        if (string.IsNullOrEmpty(currentType))
        {
            return items;
        }

        if (currentType == CurrentComponentTypeSentinel)
        {
            for (var i = 0; i < indexed.Params.Count; i++)
            {
                var p = indexed.Params[i];
                AddUnique(new LspCompletionItem(p.Name, LspCompletionItemKind.Property, $"@param {p.TypeName} {p.Name}", SortText: "0_" + p.Name));
            }
            AddTypeMembers(indexed.ScriptMembers, "0_", AddUnique);
            AddTypeMembers(workspace.GetCodeBehindMembers(indexed), "0_", AddUnique);
            var baseType = !string.IsNullOrWhiteSpace(indexed.Ast.BaseType) ? indexed.Ast.BaseType!.Trim() : "WowComponent";
            CollectAllMembersForType(workspace, indexed, baseType, staticOnly: false, item => AddUnique(item with { SortText = "1_" + item.Label }));
            return items;
        }

        // If static access targeted an unimported type (e.g. `AntButtonType.` or `Path.`), attach auto-@using edit!
        LspTextEdit? autoUsingEdit = null;
        if (isStaticAccess && chain.Count == 1)
        {
            autoUsingEdit = ResolveAutoUsingEditForStaticRoot(workspace, indexed, rootName);
        }

        CollectAllMembersForType(workspace, indexed, currentType!, isStaticAccess, item =>
        {
            if (autoUsingEdit is not null && item.AdditionalTextEdits is null)
            {
                AddUnique(item with { AdditionalTextEdits = [autoUsingEdit] });
            }
            else
            {
                AddUnique(item);
            }
        });
        return items;
    }

    private static LspTextEdit? ResolveAutoUsingEditForStaticRoot(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string rootTypeName)
    {
        if (TryGetWellKnownNamespace(rootTypeName, out var wkNs))
        {
            return AutoImportHelper.CreateAddUsingEdit(indexed, wkNs);
        }

        var matches = workspace.FindTypesBySimpleName(rootTypeName);
        if (matches.Count == 1 && !string.IsNullOrWhiteSpace(matches[0].Namespace))
        {
            return AutoImportHelper.CreateAddUsingEdit(indexed, matches[0].Namespace);
        }

        var comps = workspace.FindComponentsBySimpleName(rootTypeName);
        if (comps.Count == 1 && !string.IsNullOrWhiteSpace(comps[0].Namespace))
        {
            return AutoImportHelper.CreateAddUsingEdit(indexed, comps[0].Namespace);
        }

        return null;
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
            return enclosingType is not null ? enclosingType.Name : CurrentComponentTypeSentinel;
        }
        if (rootName == "base")
        {
            if (enclosingType is not null)
            {
                return enclosingType.BaseTypes.Count > 0 ? enclosingType.BaseTypes[0] : null;
            }
            return !string.IsNullOrWhiteSpace(indexed.Ast.BaseType) ? indexed.Ast.BaseType!.Trim() : "WowComponent";
        }

        // 1. Local variables & parameters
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

        // 3. @param / @component(...) parameters
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            if (string.Equals(indexed.Params[i].Name, rootName, StringComparison.Ordinal))
            {
                return indexed.Params[i].TypeName;
            }
        }

        // 4. Top-level <script> / @component members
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

        // 4b. Paired .wowui.cs / partial class code-behind members
        var codeBehind = workspace.GetCodeBehindMembers(indexed);
        for (var i = 0; i < codeBehind.Count; i++)
        {
            var m = codeBehind[i];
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

        // 4c. Inherited component base members (e.g. UnmountToken -> CancellationToken)
        var baseType = !string.IsNullOrWhiteSpace(indexed.Ast.BaseType) ? indexed.Ast.BaseType!.Trim() : "WowComponent";
        var inheritedType = FindMemberTypeOnType(workspace, indexed, baseType, rootName);
        if (!string.IsNullOrEmpty(inheritedType)) return inheritedType;

        // 5. @for loop variables in template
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

        // 6. Static type name (ColorRgba., DateTime., Path., AntButtonType., workspace/metadata .cs class, etc.)
        var normalizedRoot = NormalizeTypeAlias(rootName);
        if (BuiltInTypeMembers.ContainsKey(normalizedRoot) ||
            workspace.ResolveAllCSharpTypeParts(indexed, rootName).Count > 0 ||
            workspace.FindTypesBySimpleName(rootName).Count > 0 ||
            workspace.FindComponentsBySimpleName(rootName).Count > 0)
        {
            isStaticAccess = true;
            return normalizedRoot;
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
        if (containerRawType == CurrentComponentTypeSentinel)
        {
            for (var i = 0; i < indexed.Params.Count; i++)
            {
                if (string.Equals(indexed.Params[i].Name, memberName, StringComparison.Ordinal))
                {
                    return indexed.Params[i].TypeName;
                }
            }
            var mem = ResolveMemberInEnclosingScope(workspace, indexed, memberName, offset: -1);
            if (mem is not null) return mem.TypeName;
            var baseType = !string.IsNullOrWhiteSpace(indexed.Ast.BaseType) ? indexed.Ast.BaseType!.Trim() : "WowComponent";
            return FindMemberTypeOnType(workspace, indexed, baseType, memberName);
        }

        var isArray = containerRawType.TrimEnd('?', '!').EndsWith("[]", StringComparison.Ordinal);
        var genericArg = isArray ? ExtractElementType(containerRawType) : ExtractFirstGenericArg(containerRawType);
        var simple = isArray ? "Array" : NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(containerRawType));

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

        if (isArray || EnumerableCollectionTypes.Contains(simple))
        {
            for (var i = 0; i < LinqExtensionMembers.Length; i++)
            {
                if (string.Equals(LinqExtensionMembers[i].Name, memberName, StringComparison.Ordinal))
                {
                    return SubstituteGeneric(LinqExtensionMembers[i].ReturnType, genericArg);
                }
            }
        }

        for (var i = 0; i < ObjectBaseMembers.Length; i++)
        {
            if (string.Equals(ObjectBaseMembers[i].Name, memberName, StringComparison.Ordinal))
            {
                return ObjectBaseMembers[i].ReturnType;
            }
        }

        var resolved = FindMemberTypeOnType(workspace, indexed, simple, memberName);
        return resolved is null ? null : SubstituteGeneric(resolved, genericArg);
    }

    private static IndexedScriptMember? FindIndexedMemberOnType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string typeName,
        string memberName,
        out string? ownerTypeName)
    {
        ownerTypeName = null;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(typeName)));

        var depth = 0;
        while (queue.Count > 0 && depth < 8)
        {
            depth++;
            var cur = queue.Dequeue();
            if (string.IsNullOrEmpty(cur) || !visited.Add(cur)) continue;

            var parts = workspace.ResolveAllCSharpTypeParts(indexed, cur);
            for (var p = 0; p < parts.Count; p++)
            {
                var csType = parts[p];
                for (var i = 0; i < csType.Members.Count; i++)
                {
                    if (string.Equals(csType.Members[i].Name, memberName, StringComparison.Ordinal))
                    {
                        ownerTypeName = csType.Name;
                        return csType.Members[i];
                    }
                }
                for (var i = 0; i < csType.BaseTypes.Count; i++)
                {
                    queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(csType.BaseTypes[i])));
                }
            }
        }

        return null;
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

        var depth = 0;
        while (queue.Count > 0 && depth < 8)
        {
            depth++;
            var cur = queue.Dequeue();
            if (string.IsNullOrEmpty(cur) || !visited.Add(cur)) continue;

            var parts = workspace.ResolveAllCSharpTypeParts(indexed, cur);
            for (var p = 0; p < parts.Count; p++)
            {
                var csType = parts[p];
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

            // Also resolve .wowui component contract members (@param + script + code-behind)
            var compContract = ResolveComponentForType(workspace, indexed, cur);
            if (compContract is not null)
            {
                for (var i = 0; i < compContract.Parameters.Count; i++)
                {
                    if (string.Equals(compContract.Parameters[i].Name, memberName, StringComparison.Ordinal))
                    {
                        return compContract.Parameters[i].TypeName;
                    }
                }
                for (var i = 0; i < compContract.CodeBehindMembers.Count; i++)
                {
                    if (string.Equals(compContract.CodeBehindMembers[i].Name, memberName, StringComparison.Ordinal))
                    {
                        return compContract.CodeBehindMembers[i].TypeName;
                    }
                }
                if (compContract.WowDocument is { } wowDoc && !string.IsNullOrWhiteSpace(wowDoc.Ast.BaseType))
                {
                    queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(wowDoc.Ast.BaseType!)));
                }
                else
                {
                    queue.Enqueue("WowComponent");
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
        var trimmedRaw = rawTypeName.Trim();
        var isNullableValue = trimmedRaw.EndsWith('?');
        var isArray = trimmedRaw.TrimEnd('?', '!').EndsWith("[]", StringComparison.Ordinal);
        var genericArg = isArray ? ExtractElementType(trimmedRaw) : ExtractFirstGenericArg(trimmedRaw);
        var rootSimple = isArray ? "Array" : NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(trimmedRaw));
        var isEnumerable = isArray || EnumerableCollectionTypes.Contains(rootSimple);

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(rootSimple);

        var depth = 0;
        while (queue.Count > 0 && depth < 8)
        {
            var cur = queue.Dequeue();
            if (string.IsNullOrEmpty(cur) || !visited.Add(cur)) continue;
            var sortPrefix = depth == 0 ? "0_" : "1_";
            depth++;

            var parts = workspace.ResolveAllCSharpTypeParts(indexed, cur);
            if (parts.Count == 0)
            {
                var unimportedParts = workspace.FindTypesBySimpleName(cur);
                if (unimportedParts.Count > 0) parts = unimportedParts;
            }
            for (var p = 0; p < parts.Count; p++)
            {
                var csType = parts[p];
                for (var i = 0; i < csType.Members.Count; i++)
                {
                    var m = csType.Members[i];
                    var isMemberStatic = m.IsStatic || csType.Kind == "enum";
                    if (staticOnly && !isMemberStatic) continue;
                    if (!staticOnly && isMemberStatic && csType.Kind != "enum") continue;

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
                    var bt = NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(csType.BaseTypes[i]));
                    if (EnumerableCollectionTypes.Contains(bt)) isEnumerable = true;
                    queue.Enqueue(bt);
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

            // Also collect .wowui component contract members (@param, writable/read-only properties, events, methods)
            var compContract = ResolveComponentForType(workspace, indexed, cur);
            if (compContract is not null)
            {
                if (!staticOnly)
                {
                    for (var i = 0; i < compContract.Parameters.Count; i++)
                    {
                        var p = compContract.Parameters[i];
                        var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                        emit(new LspCompletionItem(
                            p.Name,
                            p.IsEventDelegate ? LspCompletionItemKind.Event : LspCompletionItemKind.Property,
                            $"{compContract.Name}.{p.Name}: {SubstituteGeneric(p.TypeName, genericArg)}{defStr}",
                            SortText: sortPrefix + p.Name));
                    }
                    for (var i = 0; i < compContract.ReadOnlyProperties.Count; i++)
                    {
                        var rp = compContract.ReadOnlyProperties[i];
                        emit(new LspCompletionItem(
                            rp.Name,
                            LspCompletionItemKind.Property,
                            $"{compContract.Name}.{rp.Name}: {SubstituteGeneric(rp.TypeName, genericArg)} {{ get; }}",
                            SortText: sortPrefix + rp.Name));
                    }
                }

                for (var i = 0; i < compContract.CodeBehindMembers.Count; i++)
                {
                    var m = compContract.CodeBehindMembers[i];
                    if (staticOnly && !m.IsStatic) continue;
                    if (!staticOnly && m.IsStatic) continue;
                    if (m.Signature.StartsWith("private ", StringComparison.Ordinal) &&
                        !string.Equals(m.SourceUri, indexed.Uri, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    emit(new LspCompletionItem(
                        m.Name,
                        MapMemberKind(m.Kind),
                        SubstituteGeneric(m.Signature, genericArg),
                        SortText: sortPrefix + m.Name));
                }

                if (compContract.WowDocument is { } wowDoc && !string.IsNullOrWhiteSpace(wowDoc.Ast.BaseType))
                {
                    queue.Enqueue(NormalizeTypeAlias(WorkspaceSymbolIndex.StripTypeDecorators(wowDoc.Ast.BaseType!)));
                }
                else
                {
                    queue.Enqueue("WowComponent");
                }
            }
        }

        if (!staticOnly)
        {
            if (isNullableValue && rootSimple is "int" or "long" or "float" or "double" or "decimal" or "bool" or "DateTime" or "TimeSpan" or "Guid")
            {
                var nullableBuiltIns = BuiltInTypeMembers["Nullable"];
                for (var i = 0; i < nullableBuiltIns.Length; i++)
                {
                    emit(new LspCompletionItem(
                        nullableBuiltIns[i].Name,
                        nullableBuiltIns[i].Kind,
                        SubstituteGeneric(nullableBuiltIns[i].Detail, rootSimple),
                        SortText: "0_" + nullableBuiltIns[i].Name));
                }
            }

            if (isEnumerable)
            {
                var linqEdit = AutoImportHelper.CreateAddUsingEdit(indexed, "System.Linq");
                var linqEdits = linqEdit is not null ? (IReadOnlyList<LspTextEdit>)[linqEdit] : null;
                for (var i = 0; i < LinqExtensionMembers.Length; i++)
                {
                    var l = LinqExtensionMembers[i];
                    emit(new LspCompletionItem(
                        l.Name,
                        l.Kind,
                        SubstituteGeneric(l.Detail, genericArg),
                        SortText: "2_" + l.Name,
                        AdditionalTextEdits: linqEdits));
                }
            }

            for (var i = 0; i < ObjectBaseMembers.Length; i++)
            {
                var ob = ObjectBaseMembers[i];
                emit(new LspCompletionItem(ob.Name, ob.Kind, ob.Detail, SortText: "3_" + ob.Name));
            }
        }
    }

    private static ComponentContract? ResolveComponentForType(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string simpleTypeName)
    {
        var res = workspace.ResolveComponentContract(indexed, simpleTypeName);
        if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
        {
            return res.Contract;
        }
        var any = workspace.FindComponentsBySimpleName(simpleTypeName);
        return any.Count == 1 ? any[0] : null;
    }

    /// <summary>
    /// Computes LSP <c>textDocument/signatureHelp</c> for method invocations inside <c>&lt;script&gt;</c>,
    /// C+D <c>@component</c> bodies, or template <c>{...}</c> expressions.
    /// </summary>
    public static LspSignatureHelp? GetSignatureHelp(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string source,
        int offset,
        string linePrefix)
    {
        if (!TryExtractInvocationBeforeCursor(linePrefix, out var calleeExpr, out var activeParamIndex))
        {
            return null;
        }

        var enclosingType = FindEnclosingNestedType(indexed, offset);
        var locals = CollectEnclosingScopeLocals(workspace, source, indexed, enclosingType, offset);
        var signatures = new List<LspSignatureInformation>(4);
        var seenLabels = new HashSet<string>(StringComparer.Ordinal);

        void TryAddMethodSignature(string signatureText, string? doc)
        {
            if (string.IsNullOrWhiteSpace(signatureText) || !signatureText.Contains('(')) return;
            if (!seenLabels.Add(signatureText)) return;
            var parameters = ParseSignatureParameters(signatureText);
            signatures.Add(new LspSignatureInformation(signatureText, doc, parameters));
        }

        var dot = calleeExpr.LastIndexOf('.');
        if (dot > 0)
        {
            var targetExpr = calleeExpr.Substring(0, dot).Trim();
            var methodName = calleeExpr.Substring(dot + 1).Trim();
            if (string.IsNullOrEmpty(methodName)) return null;

            var targetType = ResolveExpressionChainType(workspace, indexed, enclosingType, locals, targetExpr, offset, depth: 0, resolvingLoopVars: null);
            var isStatic = false;
            if (string.IsNullOrEmpty(targetType))
            {
                targetType = ResolveRootIdentifierType(workspace, indexed, enclosingType, locals, targetExpr, offset, out isStatic);
                if (string.IsNullOrEmpty(targetType) && WorkspaceSymbolIndex.IsIdentStart(targetExpr[0]))
                {
                    targetType = targetExpr;
                    isStatic = true;
                }
            }

            if (!string.IsNullOrEmpty(targetType))
            {
                CollectAllMembersForType(workspace, indexed, targetType!, isStatic, item =>
                {
                    if (item.Kind == LspCompletionItemKind.Method && string.Equals(item.Label, methodName, StringComparison.Ordinal))
                    {
                        TryAddMethodSignature(item.Detail, item.Documentation);
                    }
                });
                if (signatures.Count == 0 && !isStatic)
                {
                    CollectAllMembersForType(workspace, indexed, targetType!, staticOnly: true, item =>
                    {
                        if (item.Kind == LspCompletionItemKind.Method && string.Equals(item.Label, methodName, StringComparison.Ordinal))
                        {
                            TryAddMethodSignature(item.Detail, item.Documentation);
                        }
                    });
                }
            }
        }
        else
        {
            var methodName = calleeExpr.Trim();
            if (string.IsNullOrEmpty(methodName)) return null;

            // Search current component script members, .wowui.cs code-behind, and base class
            for (var i = 0; i < indexed.ScriptMembers.Count; i++)
            {
                var m = indexed.ScriptMembers[i];
                if (m.Kind == ScriptMemberKind.Method && string.Equals(m.Name, methodName, StringComparison.Ordinal))
                {
                    TryAddMethodSignature(m.Signature, $"Method on {indexed.ComponentName}");
                }
            }
            var cb = workspace.GetCodeBehindMembers(indexed);
            for (var i = 0; i < cb.Count; i++)
            {
                var m = cb[i];
                if (m.Kind == ScriptMemberKind.Method && string.Equals(m.Name, methodName, StringComparison.Ordinal))
                {
                    TryAddMethodSignature(m.Signature, $"Code-behind method on {indexed.ComponentName}");
                }
            }
            var baseType = !string.IsNullOrWhiteSpace(indexed.Ast.BaseType) ? indexed.Ast.BaseType!.Trim() : "WowComponent";
            CollectAllMembersForType(workspace, indexed, baseType, staticOnly: false, item =>
            {
                if (item.Kind == LspCompletionItemKind.Method && string.Equals(item.Label, methodName, StringComparison.Ordinal))
                {
                    TryAddMethodSignature(item.Detail, item.Documentation);
                }
            });
        }

        if (signatures.Count == 0) return null;
        return new LspSignatureHelp(signatures, ActiveSignature: 0, ActiveParameter: Math.Max(0, activeParamIndex));
    }

    private static bool TryExtractInvocationBeforeCursor(string linePrefix, out string calleeExpr, out int activeParamIndex)
    {
        calleeExpr = string.Empty;
        activeParamIndex = 0;
        if (string.IsNullOrEmpty(linePrefix)) return false;

        var parenDepth = 0;
        var angleDepth = 0;
        var openParenPos = -1;
        var commas = 0;
        var inString = false;

        for (var i = linePrefix.Length - 1; i >= 0; i--)
        {
            var c = linePrefix[i];
            if (c == '"' && (i == 0 || linePrefix[i - 1] != '\\'))
            {
                inString = !inString;
                continue;
            }
            if (inString) continue;

            if (c == ')') parenDepth++;
            else if (c == '(')
            {
                if (parenDepth == 0)
                {
                    openParenPos = i;
                    break;
                }
                parenDepth--;
            }
            else if (c == '>') angleDepth++;
            else if (c == '<' && angleDepth > 0) angleDepth--;
            else if (c == ',' && parenDepth == 0 && angleDepth == 0)
            {
                commas++;
            }
        }

        if (openParenPos <= 0) return false;
        var end = openParenPos;
        while (end > 0 && char.IsWhiteSpace(linePrefix[end - 1])) end--;
        var start = end;
        while (start > 0 && (WorkspaceSymbolIndex.IsIdentPart(linePrefix[start - 1]) || linePrefix[start - 1] == '.'))
        {
            start--;
        }
        if (start >= end) return false;

        calleeExpr = linePrefix.Substring(start, end - start);
        if (calleeExpr is "if" or "for" or "foreach" or "while" or "switch" or "return" or "catch") return false;
        activeParamIndex = commas;
        return true;
    }

    private static List<LspParameterInformation> ParseSignatureParameters(string signatureText)
    {
        var list = new List<LspParameterInformation>();
        var open = signatureText.IndexOf('(');
        var close = signatureText.LastIndexOf(')');
        if (open < 0 || close <= open + 1) return list;

        var inner = signatureText.Substring(open + 1, close - open - 1);
        var depth = 0;
        var segStart = 0;
        for (var i = 0; i <= inner.Length; i++)
        {
            var c = i < inner.Length ? inner[i] : ',';
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ')' or ']' && depth > 0) depth--;
            else if (c == ',' && depth == 0)
            {
                var paramText = inner.Substring(segStart, i - segStart).Trim();
                if (!string.IsNullOrEmpty(paramText))
                {
                    list.Add(new LspParameterInformation(paramText));
                }
                segStart = i + 1;
            }
        }
        return list;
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
        WorkspaceSymbolIndex workspace,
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

        var scanEnd = Math.Min(offset, source.Length);

        if (enclosingMember is not null)
        {
            if (enclosingMember.Kind == ScriptMemberKind.Property)
            {
                var bodySlice = source.Substring(enclosingMember.StartOffset, Math.Max(0, scanEnd - enclosingMember.StartOffset));
                if (bodySlice.Contains("set", StringComparison.Ordinal) || bodySlice.Contains("init", StringComparison.Ordinal))
                {
                    locals.Add(new LocalSymbol("value", enclosingMember.TypeName, IsParameter: true));
                }
            }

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

            var bodyBrace = source.IndexOf('{', enclosingMember.StartOffset);
            if (bodyBrace >= 0 && bodyBrace < scanEnd)
            {
                ScanLocalDeclarations(workspace, indexed, enclosingType, source, bodyBrace + 1, scanEnd, offset, locals);
            }
            return locals;
        }

        // Fault-tolerant fallback when typing inside an UNCLOSED method body (e.g. `public void OnClick(RoutedEvent e) { |`)!
        var regionStart = enclosingType is not null
            ? Math.Max(0, enclosingType.BodyStartOffset)
            : (WowUiLanguageService.TryFindComponentBodyOpenBrace(source, indexed.Ast, out var compOpen)
                ? compOpen + 1
                : (!indexed.Ast.ScriptSpan.IsEmpty ? indexed.Ast.ScriptSpan.StartOffset : 0));

        if (regionStart < scanEnd && TryFindEnclosingUnclosedMethodBody(source, regionStart, scanEnd, out var methodOpenParen, out var methodCloseParen, out var methodBodyBrace))
        {
            if (methodOpenParen >= 0 && methodCloseParen > methodOpenParen)
            {
                ParseParameterDeclarations(source, methodOpenParen + 1, methodCloseParen, locals);
            }
            if (methodBodyBrace >= 0 && methodBodyBrace < scanEnd)
            {
                ScanLocalDeclarations(workspace, indexed, enclosingType, source, methodBodyBrace + 1, scanEnd, offset, locals);
            }
        }

        return locals;
    }

    private static bool TryFindEnclosingUnclosedMethodBody(
        string source,
        int regionStart,
        int offset,
        out int openParen,
        out int closeParen,
        out int bodyBrace)
    {
        openParen = closeParen = bodyBrace = -1;
        var braceStack = new Stack<int>(8);
        for (var i = regionStart; i < offset; i++)
        {
            var c = source[i];
            if (c == '/' && i + 1 < offset && source[i + 1] == '/')
            {
                while (i < offset && source[i] != '\n') i++;
                continue;
            }
            if (c == '"' || c == '\'')
            {
                var q = c;
                i++;
                while (i < offset)
                {
                    if (source[i] == '\\' && i + 1 < offset) { i += 2; continue; }
                    if (source[i] == q) break;
                    i++;
                }
                continue;
            }
            if (c == '{') braceStack.Push(i);
            else if (c == '}' && braceStack.Count > 0) braceStack.Pop();
        }

        if (braceStack.Count == 0) return false;
        var arr = braceStack.ToArray();
        bodyBrace = arr[^1];

        var p = bodyBrace - 1;
        while (p >= regionStart && char.IsWhiteSpace(source[p])) p--;
        if (p >= regionStart && source[p] == ')')
        {
            closeParen = p;
            var depth = 1;
            p--;
            while (p >= regionStart && depth > 0)
            {
                if (source[p] == ')') depth++;
                else if (source[p] == '(') depth--;
                if (depth == 0)
                {
                    openParen = p;
                    break;
                }
                p--;
            }
        }

        return true;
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

    private static void ScanLocalDeclarations(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        string src,
        int start,
        int end,
        int offset,
        List<LocalSymbol> locals)
    {
        var pos = start;
        while (pos < end)
        {
            var lineEnd = pos;
            while (lineEnd < end && src[lineEnd] != '\n' && src[lineEnd] != ';') lineEnd++;
            var line = src.Substring(pos, lineEnd - pos).Trim();
            if (line.Length > 3 && !line.StartsWith("//", StringComparison.Ordinal))
            {
                if (TryParseForeachLocal(workspace, indexed, enclosingType, locals, line, offset, out var foreachLocal))
                {
                    locals.Add(foreachLocal);
                    pos = lineEnd + 1;
                    continue;
                }

                if (TryParseCatchLocal(line, out var catchLocal))
                {
                    locals.Add(catchLocal);
                    pos = lineEnd + 1;
                    continue;
                }

                var cleanLine = line;
                if (cleanLine.StartsWith("using ", StringComparison.Ordinal))
                {
                    cleanLine = cleanLine.Substring(6).TrimStart();
                }

                var eq = FindAssignmentEquals(cleanLine);
                if (eq > 0)
                {
                    var lhs = cleanLine.Substring(0, eq).Trim();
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
                            var rhs = cleanLine.Substring(eq + 1).Trim();
                            var resolvedType = typePart == "var"
                                ? InferTypeFromRhs(workspace, indexed, enclosingType, locals, rhs, offset)
                                : typePart;
                            locals.Add(new LocalSymbol(namePart, resolvedType, IsParameter: false));
                        }
                    }
                }
            }
            pos = lineEnd + 1;
        }
    }

    private static int FindAssignmentEquals(string line)
    {
        var angleDepth = 0;
        var parenDepth = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '<') angleDepth++;
            else if (c == '>' && angleDepth > 0) angleDepth--;
            else if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == '=' && angleDepth == 0 && parenDepth == 0)
            {
                var prev = i > 0 ? line[i - 1] : '\0';
                var next = i + 1 < line.Length ? line[i + 1] : '\0';
                if (prev is '!' or '=' or '<' or '>' or '+' or '-' or '*' or '/' or '?' or '&' or '|' or '^') continue;
                if (next is '=' or '>') continue;
                return i;
            }
        }
        return -1;
    }

    private static bool TryParseForeachLocal(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        List<LocalSymbol> locals,
        string line,
        int offset,
        out LocalSymbol local)
    {
        local = default;
        if (!line.StartsWith("foreach", StringComparison.Ordinal)) return false;
        var open = line.IndexOf('(');
        var close = line.LastIndexOf(')');
        if (open < 0 || close <= open + 4) return false;

        var inner = line.Substring(open + 1, close - open - 1).Trim();
        var inIdx = inner.IndexOf(" in ", StringComparison.Ordinal);
        if (inIdx <= 0) return false;

        var lhs = inner.Substring(0, inIdx).Trim();
        var sourceExpr = inner.Substring(inIdx + 4).Trim();
        var lastSpace = lhs.LastIndexOfAny([' ', '\t']);
        if (lastSpace <= 0) return false;

        var typePart = lhs.Substring(0, lastSpace).Trim();
        var namePart = lhs.Substring(lastSpace + 1).Trim();
        if (!IsValidIdentifier(namePart)) return false;

        var resolvedType = typePart;
        if (typePart == "var")
        {
            var colType = ResolveExpressionChainType(workspace, indexed, enclosingType, locals, sourceExpr, offset, depth: 0, resolvingLoopVars: null);
            resolvedType = ExtractElementType(colType) ?? "object";
        }
        local = new LocalSymbol(namePart, resolvedType, IsParameter: false);
        return true;
    }

    private static bool TryParseCatchLocal(string line, out LocalSymbol local)
    {
        local = default;
        if (!line.StartsWith("catch", StringComparison.Ordinal)) return false;
        var open = line.IndexOf('(');
        var close = line.IndexOf(')', Math.Max(0, open));
        if (open < 0 || close <= open + 2) return false;

        var inner = line.Substring(open + 1, close - open - 1).Trim();
        var parts = inner.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && IsValidIdentifier(parts[1]))
        {
            local = new LocalSymbol(parts[1], parts[0], IsParameter: false);
            return true;
        }
        return false;
    }

    private static string InferTypeFromRhs(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        IndexedCSharpType? enclosingType,
        List<LocalSymbol> locals,
        string rhs,
        int offset)
    {
        if (string.IsNullOrWhiteSpace(rhs)) return "var";

        var isAwaited = false;
        if (rhs.StartsWith("await ", StringComparison.Ordinal))
        {
            isAwaited = true;
            rhs = rhs.Substring(6).TrimStart();
        }

        if (rhs == "UnmountToken") return "CancellationToken";
        if (rhs.StartsWith("new ", StringComparison.Ordinal))
        {
            var rest = rhs.Substring(4).TrimStart();
            var stop = rest.IndexOfAny(['(', '{', '[', ';']);
            var candidate = (stop > 0 ? rest.Substring(0, stop) : rest).Trim();
            if (!string.IsNullOrEmpty(candidate)) return candidate;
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

        var chainExpr = rhs.TrimEnd(';').Trim();
        var resolved = ResolveExpressionChainType(workspace, indexed, enclosingType, locals, chainExpr, offset, depth: 0, resolvingLoopVars: null);
        if (!string.IsNullOrEmpty(resolved))
        {
            if (isAwaited)
            {
                var simple = WorkspaceSymbolIndex.StripTypeDecorators(resolved!);
                if (simple is "Task" or "ValueTask")
                {
                    return ExtractFirstGenericArg(resolved!) ?? "void";
                }
            }
            return resolved!;
        }

        return "var";
    }

    private static bool TryExtractNewTargetType(string linePrefix, out string targetType)
    {
        targetType = string.Empty;
        var trimmed = linePrefix.TrimEnd();
        if (!trimmed.EndsWith("new", StringComparison.Ordinal) &&
            !linePrefix.EndsWith("new ", StringComparison.Ordinal))
        {
            return false;
        }

        var newIdx = linePrefix.LastIndexOf("new", StringComparison.Ordinal);
        if (newIdx <= 0) return false;
        var beforeNew = linePrefix.Substring(0, newIdx).TrimEnd();
        if (!beforeNew.EndsWith('=')) return false;

        var lhs = beforeNew.Substring(0, beforeNew.Length - 1).Trim();
        var braceIdx = lhs.IndexOf('{');
        if (braceIdx > 0) lhs = lhs.Substring(0, braceIdx).Trim();

        var lastSpace = lhs.LastIndexOfAny([' ', '\t']);
        if (lastSpace <= 0) return false;
        var beforeName = lhs.Substring(0, lastSpace).Trim();
        var tokens = SplitTypePrefixTokens(beforeName);
        if (tokens.Count == 0) return false;
        var candidate = tokens[^1];
        if (candidate is "var" or "return" or "throw" or "yield") return false;
        if (!IsLikelyTypeExpression(candidate)) return false;

        targetType = candidate;
        return true;
    }

    private static List<string> SplitTypePrefixTokens(string text)
    {
        var result = new List<string>(4);
        var angleDepth = 0;
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var c = i < text.Length ? text[i] : ' ';
            if (c == '<') angleDepth++;
            else if (c == '>' && angleDepth > 0) angleDepth--;
            if (angleDepth == 0 && char.IsWhiteSpace(c))
            {
                if (start >= 0)
                {
                    result.Add(text.Substring(start, i - start));
                    start = -1;
                }
            }
            else if (start < 0)
            {
                start = i;
            }
        }
        return result;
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

    private static LspCompletionItem AttachWellKnownAutoUsing(IndexedWowDocument indexed, LspCompletionItem item)
    {
        if (item.AdditionalTextEdits is not null) return item;
        if (WellKnownTypeNamespaces.TryGetValue(item.Label, out var ns))
        {
            var edit = AutoImportHelper.CreateAddUsingEdit(indexed, ns);
            if (edit is not null)
            {
                return item with
                {
                    Detail = $"{item.Detail} (auto @using {ns})",
                    AdditionalTextEdits = [edit]
                };
            }
        }
        return item;
    }

    private static string ExtractTrailingIdent(string linePrefix)
    {
        if (string.IsNullOrEmpty(linePrefix)) return string.Empty;
        var end = linePrefix.Length;
        var start = end;
        while (start > 0 && WorkspaceSymbolIndex.IsIdentPart(linePrefix[start - 1]))
        {
            start--;
        }
        return start < end ? linePrefix.Substring(start, end - start) : string.Empty;
    }

    private static void AddNestedTypesAndWorkspaceTypes(
        WorkspaceSymbolIndex workspace,
        IndexedWowDocument indexed,
        string sortPrefix,
        Action<LspCompletionItem> emit,
        string? filterPrefix = null)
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
                var item = new LspCompletionItem(kv.Key, LspCompletionItemKind.Class, $"type {kv.Key}", SortText: sortPrefix + kv.Key);
                emit(AttachWellKnownAutoUsing(indexed, item));
            }
        }

        var hasPrefix = !string.IsNullOrEmpty(filterPrefix);
        var inScopeCount = 0;
        var unimportedCount = 0;
        var seenTypes = new HashSet<string>(StringComparer.Ordinal);

        // 1. In-scope workspace & PE metadata types first
        foreach (var wt in workspace.AllWorkspaceCSharpTypes)
        {
            if (inScopeCount >= 300) break;
            if (string.IsNullOrEmpty(wt.Name)) continue;
            if (hasPrefix && !wt.Name.Contains(filterPrefix!, StringComparison.OrdinalIgnoreCase)) continue;

            var isVisible = AutoImportHelper.IsNamespaceVisible(indexed, wt.Namespace);
            if (!isVisible) continue;

            var key = $"{wt.Namespace}.{wt.Name}";
            if (!seenTypes.Add(key)) continue;

            var kind = wt.Kind == "enum" ? LspCompletionItemKind.Enum : LspCompletionItemKind.Class;
            emit(new LspCompletionItem(wt.Name, kind, $"{wt.Signature} ({wt.Namespace})", SortText: sortPrefix + wt.Name));
            inScopeCount++;
        }

        // 2. Unimported workspace & PE metadata types (components, enums, ViewModels) with auto-@using AdditionalTextEdits!
        foreach (var wt in workspace.AllWorkspaceCSharpTypes)
        {
            if (unimportedCount >= 300) break;
            if (string.IsNullOrEmpty(wt.Name) || string.IsNullOrEmpty(wt.Namespace)) continue;
            if (hasPrefix && !wt.Name.Contains(filterPrefix!, StringComparison.OrdinalIgnoreCase)) continue;
            if (AutoImportHelper.IsNamespaceVisible(indexed, wt.Namespace)) continue;

            var key = $"{wt.Namespace}.{wt.Name}";
            if (!seenTypes.Add(key)) continue;

            var edit = AutoImportHelper.CreateAddUsingEdit(indexed, wt.Namespace);
            var kind = wt.Kind == "enum" ? LspCompletionItemKind.Enum : LspCompletionItemKind.Class;
            emit(new LspCompletionItem(
                wt.Name,
                kind,
                $"{wt.Signature} — auto @using {wt.Namespace}",
                Documentation: $"Auto-imports `@using {wt.Namespace};`.\n\n```csharp\n{wt.Signature}\n```",
                SortText: "4_" + wt.Name,
                AdditionalTextEdits: edit is not null ? [edit] : null));
            unimportedCount++;
        }

        // 3. Also include .wowui components not already represented as C# types
        var allComps = workspace.GetAllComponentContracts();
        for (var i = 0; i < allComps.Count && unimportedCount < 450; i++)
        {
            var c = allComps[i];
            if (string.IsNullOrEmpty(c.Name) || string.IsNullOrEmpty(c.Namespace)) continue;
            if (hasPrefix && !c.Name.Contains(filterPrefix!, StringComparison.OrdinalIgnoreCase)) continue;
            var key = $"{c.Namespace}.{c.Name}";
            if (!seenTypes.Add(key)) continue;

            var isVisible = AutoImportHelper.IsNamespaceVisible(indexed, c.Namespace);
            var edit = isVisible ? null : AutoImportHelper.CreateAddUsingEdit(indexed, c.Namespace);
            emit(new LspCompletionItem(
                c.Name,
                LspCompletionItemKind.Class,
                isVisible
                    ? $"WowUI component ({c.FullName})"
                    : $"WowUI component — auto @using {c.Namespace}",
                Documentation: isVisible
                    ? $"Component `{c.FullName}`."
                    : $"Auto-imports `@using {c.Namespace};` for `{c.FullName}`.",
                SortText: (isVisible ? sortPrefix : "4_") + c.Name,
                AdditionalTextEdits: edit is not null ? [edit] : null));
            unimportedCount++;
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
        var simple = WorkspaceSymbolIndex.StripTypeDecorators(trimmed);
        if (simple is "Signal" or "IReadOnlySignal" or "Computed")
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

    internal static bool IsValidIdentifier(string s)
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
        if (s.Contains('(') || s.Contains('"')) return false;
        var angleDepth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '<') angleDepth++;
            else if (c == '>' && angleDepth > 0) angleDepth--;
            else if (char.IsWhiteSpace(c) && angleDepth == 0) return false;
        }
        return WorkspaceSymbolIndex.IsIdentStart(s[0]);
    }
}
