using System.Diagnostics.CodeAnalysis;
using WowUI.Controls;
using WowUI.Style;

namespace WowUI.Lucide.Icons;

/// <summary>
/// Pure C# declarative UI factory helpers for mounting Lucide GPU vector icons with the same ergonomics
/// as <see cref="Ui.Svg(NodeVectorPathSpec, float, ColorRgba?)"/> and <see cref="Ui.FontIcon(string, string, float, ColorRgba?)"/>.
/// </summary>
public static class Lucide
{
    /// <summary>
    /// Creates a declarative <see cref="UiComponentNode{TComponent}"/> mounting the strongly-typed Lucide icon
    /// component <typeparamref name="TIcon"/> (for example <c>Lucide.Icon&lt;LucideHouse&gt;(size: 20)</c>).
    /// </summary>
    public static UiComponentNode<TIcon> Icon<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TIcon>(
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
        where TIcon : LucideIconBase, new()
    {
        return Ui.Component(static () => new TIcon()).Configure(icon =>
            ApplyCommonProps(icon, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick));
    }

    /// <summary>
    /// Creates a declarative <see cref="UiComponentNode{TComponent}"/> mounting a <see cref="LucideIcon"/>
    /// bound to an immutable <see cref="LucideIconData"/> descriptor (for example <c>Lucide.Icon(LucideHouse.Data, size: 20)</c>).
    /// </summary>
    public static UiComponentNode<LucideIcon> Icon(
        LucideIconData data,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Ui.Component(static () => new LucideIcon()).Configure(icon =>
        {
            icon.Icon = data;
            ApplyCommonProps(icon, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        });
    }

    /// <summary>
    /// Creates a declarative <see cref="UiComponentNode{TComponent}"/> mounting a <see cref="LucideIcon"/>
    /// whose <see cref="LucideIcon.Icon"/> descriptor updates reactively from <paramref name="dataGetter"/>.
    /// </summary>
    public static UiComponentNode<LucideIcon> Icon(
        Func<LucideIconData?> dataGetter,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(dataGetter);
        return Ui.Component(static () => new LucideIcon())
            .Configure(icon => ApplyCommonProps(icon, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick))
            .Bind(icon => icon.Icon = dataGetter());
    }

    /// <summary>
    /// Creates a declarative <see cref="UiComponentNode{TComponent}"/> mounting a <see cref="LucideIcon"/>
    /// that resolves <paramref name="name"/> against an application-owned <paramref name="registry"/> subset.
    /// </summary>
    public static UiComponentNode<LucideIcon> Icon(
        LucideIconRegistry registry,
        string name,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Ui.Component(static () => new LucideIcon()).Configure(icon =>
        {
            icon.Registry = registry;
            icon.Name = name;
            ApplyCommonProps(icon, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        });
    }

    /// <summary>
    /// Creates a declarative <see cref="UiComponentNode{TComponent}"/> mounting a <see cref="LucideIcon"/>
    /// whose icon name updates reactively from <paramref name="nameGetter"/> against <paramref name="registry"/>.
    /// </summary>
    public static UiComponentNode<LucideIcon> Icon(
        LucideIconRegistry registry,
        Func<string?> nameGetter,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(nameGetter);
        return Ui.Component(static () => new LucideIcon())
            .Configure(icon =>
            {
                icon.Registry = registry;
                ApplyCommonProps(icon, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
            })
            .Bind(icon => icon.Name = nameGetter());
    }

    private static void ApplyCommonProps(
        LucideIconBase icon,
        float? size,
        ColorRgba? color,
        float? strokeWidth,
        bool? absoluteStrokeWidth,
        ColorRgba? fill,
        float rotate,
        bool spin,
        string? className,
        Action? onClick)
    {
        if (size.HasValue) icon.Size = size;
        if (color.HasValue) icon.Color = color;
        if (strokeWidth.HasValue) icon.StrokeWidth = strokeWidth;
        if (absoluteStrokeWidth.HasValue) icon.AbsoluteStrokeWidth = absoluteStrokeWidth;
        if (fill.HasValue) icon.Fill = fill;
        if (rotate != 0f) icon.Rotate = rotate;
        if (spin) icon.Spin = true;
        if (className is not null) icon.ClassName = className;
        if (onClick is not null) icon.OnClick = onClick;
    }
}

/// <summary>
/// <see cref="UiChildrenBuilder"/> extension methods for appending Lucide vector icons inside
/// pure C# declarative UI statement blocks (for example <c>b.Lucide&lt;LucideHouse&gt;(size: 20)</c>).
/// </summary>
public static class LucideUiExtensions
{
    /// <summary>Appends and returns a strongly-typed Lucide icon component <typeparamref name="TIcon"/>.</summary>
    public static UiComponentNode<TIcon> Lucide<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TIcon>(
        this UiChildrenBuilder builder,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
        where TIcon : LucideIconBase, new()
    {
        ArgumentNullException.ThrowIfNull(builder);
        var node = global::WowUI.Lucide.Icons.Lucide.Icon<TIcon>(
            size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        builder.Add(node);
        return node;
    }

    /// <summary>Appends and returns a <see cref="LucideIcon"/> rendering <paramref name="data"/>.</summary>
    public static UiComponentNode<LucideIcon> Lucide(
        this UiChildrenBuilder builder,
        LucideIconData data,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var node = global::WowUI.Lucide.Icons.Lucide.Icon(
            data, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        builder.Add(node);
        return node;
    }

    /// <summary>Appends and returns a <see cref="LucideIcon"/> reactively bound to <paramref name="dataGetter"/>.</summary>
    public static UiComponentNode<LucideIcon> Lucide(
        this UiChildrenBuilder builder,
        Func<LucideIconData?> dataGetter,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var node = global::WowUI.Lucide.Icons.Lucide.Icon(
            dataGetter, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        builder.Add(node);
        return node;
    }

    /// <summary>Appends and returns a <see cref="LucideIcon"/> resolving <paramref name="name"/> against <paramref name="registry"/>.</summary>
    public static UiComponentNode<LucideIcon> Lucide(
        this UiChildrenBuilder builder,
        LucideIconRegistry registry,
        string name,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var node = global::WowUI.Lucide.Icons.Lucide.Icon(
            registry, name, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        builder.Add(node);
        return node;
    }

    /// <summary>Appends and returns a <see cref="LucideIcon"/> reactively resolving <paramref name="nameGetter"/> against <paramref name="registry"/>.</summary>
    public static UiComponentNode<LucideIcon> Lucide(
        this UiChildrenBuilder builder,
        LucideIconRegistry registry,
        Func<string?> nameGetter,
        float? size = null,
        ColorRgba? color = null,
        float? strokeWidth = null,
        bool? absoluteStrokeWidth = null,
        ColorRgba? fill = null,
        float rotate = 0f,
        bool spin = false,
        string? className = null,
        Action? onClick = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var node = global::WowUI.Lucide.Icons.Lucide.Icon(
            registry, nameGetter, size, color, strokeWidth, absoluteStrokeWidth, fill, rotate, spin, className, onClick);
        builder.Add(node);
        return node;
    }
}
