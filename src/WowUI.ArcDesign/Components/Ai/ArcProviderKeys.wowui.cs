using System.Globalization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Masked AI provider API key manager (<c>ArcProviderKeys.wowui</c> + <c>ArcProviderKeys.wowui.cs</c>)
/// supporting per-key reveal/mask toggle, clipboard copy, rotation, revocation, and add-key triggers.
/// </summary>
public partial class ArcProviderKeys
{
    internal readonly record struct ProviderKeyRow(
        string RowKey,
        ArcProviderKeyItem Item,
        bool IsRevealed,
        bool IsCopied,
        string DisplaySecret);

    private readonly ArcScopedState<int> _stateVersion = new(0);
    private readonly Dictionary<string, bool> _revealedIds = [with(StringComparer.Ordinal)];
    private IClipboard? _explicitClipboard;
    private string? _lastCopiedId;

    /// <summary>Clipboard integration used by <see cref="CopyKey"/> (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    private string ActiveCountLabel
    {
        get
        {
            var src = Keys;
            if (src is null || src.Count == 0) return "0 active";
            var active = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].Active) active++;
            }
            return string.Create(CultureInfo.InvariantCulture, $"{active} active");
        }
    }

    internal ProviderKeyRow[] KeyRows
    {
        get
        {
            _ = _stateVersion.Value;
            var src = Keys;
            if (src is null || src.Count == 0) return [];

            var rows = new ProviderKeyRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var revealed = _revealedIds.TryGetValue(item.Id, out var r) && r;
                var copied = !string.IsNullOrEmpty(_lastCopiedId) && string.Equals(_lastCopiedId, item.Id, StringComparison.Ordinal);
                var display = revealed && !string.IsNullOrEmpty(item.FullValue)
                    ? item.FullValue
                    : ArcAiHelper.MaskProviderKey(item);
                rows[i] = new ProviderKeyRow($"{i}:{item.Id}", item, revealed, copied, display);
            }
            return rows;
        }
    }

    /// <summary>Returns whether the key with <paramref name="keyId"/> is currently revealed.</summary>
    public bool IsKeyRevealed(string keyId)
        => !string.IsNullOrEmpty(keyId) && _revealedIds.TryGetValue(keyId, out var r) && r;

    /// <summary>Toggles visibility of the key matching <paramref name="keyId"/> and raises <see cref="OnRevealToggle"/>.</summary>
    public bool ToggleReveal(string keyId)
    {
        var item = FindKey(keyId);
        if (item is null) return false;
        var next = !IsKeyRevealed(item.Id);
        _revealedIds[item.Id] = next;
        _stateVersion.Value = _stateVersion.Peek() + 1;
        OnRevealToggle?.Invoke(item, next);
        return true;
    }

    /// <summary>Copies the key value to <see cref="Clipboard"/> and raises <see cref="OnCopy"/>.</summary>
    public bool CopyKey(string keyId)
    {
        var item = FindKey(keyId);
        if (item is null) return false;
        var payload = !string.IsNullOrEmpty(item.FullValue) ? item.FullValue : ArcAiHelper.MaskProviderKey(item);
        _ = Clipboard.SetText(payload);
        _lastCopiedId = item.Id;
        _stateVersion.Value = _stateVersion.Peek() + 1;
        OnCopy?.Invoke(item);
        return true;
    }

    /// <summary>Raises <see cref="OnRotate"/> for the key matching <paramref name="keyId"/>.</summary>
    public bool RotateKey(string keyId)
    {
        var item = FindKey(keyId);
        if (item is null) return false;
        OnRotate?.Invoke(item);
        return true;
    }

    /// <summary>Raises <see cref="OnRevoke"/> for the key matching <paramref name="keyId"/>.</summary>
    public bool RevokeKey(string keyId)
    {
        var item = FindKey(keyId);
        if (item is null) return false;
        OnRevoke?.Invoke(item);
        return true;
    }

    /// <summary>Raises <see cref="OnAddKey"/>.</summary>
    public void TriggerAddKey() => OnAddKey?.Invoke();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _stateVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Keys;
            _ = Title;
            _ = _stateVersion.Value;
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
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = Keys?.Count ?? 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "API Keys",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} keys ({ActiveCountLabel})"));
    }

    private ArcProviderKeyItem? FindKey(string keyId)
    {
        var src = Keys;
        if (src is null || string.IsNullOrEmpty(keyId)) return null;
        for (var i = 0; i < src.Count; i++)
        {
            if (string.Equals(src[i].Id, keyId, StringComparison.Ordinal))
            {
                return src[i];
            }
        }
        return null;
    }
}
