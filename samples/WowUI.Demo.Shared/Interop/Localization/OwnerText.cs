namespace WowUI.Demo.Shared.Interop.Localization;

/// <summary>
/// Localized UI copy shared by the C+D, pure C#, and bidirectional component interop samples.
/// </summary>
/// <param name="MyPlugins">Page header title.</param>
/// <param name="Description">Card title for the plugin description input.</param>
/// <param name="Save">Default save action button label.</param>
/// <param name="Saving">In-flight save action button label.</param>
public sealed record OwnerText(
    string MyPlugins,
    string Description,
    string Save,
    string Saving)
{
    /// <summary>Simplified Chinese (<c>zh-CN</c>) copy preset.</summary>
    public static OwnerText ZhCN { get; } = new(
        MyPlugins: "我的插件",
        Description: "插件说明",
        Save: "保存",
        Saving: "保存中...");

    /// <summary>US English (<c>en-US</c>) copy preset.</summary>
    public static OwnerText EnUS { get; } = new(
        MyPlugins: "My Plugins",
        Description: "Plugin Description",
        Save: "Save",
        Saving: "Saving...");
}
