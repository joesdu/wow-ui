using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.DevTools;

public sealed partial class DevToolsAgent
{
    private const int MaxUndoHistory = 64;

    private sealed class NodeEditState
    {
        public bool HasBaseline;
        public ExtendedLayoutStyle Baseline;
        public Dictionary<string, string>? ActiveExtProps;
        public Dictionary<string, StyleOverrideDto>? DisabledInline;

        public bool IsEmpty => (ActiveExtProps is null || ActiveExtProps.Count == 0)
            && (DisabledInline is null || DisabledInline.Count == 0);
    }

    private sealed class RuleEditState
    {
        public StyleDeclaration? OriginalSnapshot;
        public Dictionary<string, string>? DisabledProps;
    }

    private sealed class UndoEntry(string label, Action undoAction, Action redoAction)
    {
        public string Label { get; } = label;
        public Action UndoAction { get; } = undoAction;
        public Action RedoAction { get; } = redoAction;
    }

    private readonly Dictionary<uint, NodeEditState> _nodeEdits = new();
    private readonly Dictionary<ulong, RuleEditState> _ruleEdits = new();
    private readonly List<UndoEntry> _undoStack = new(16);
    private readonly List<UndoEntry> _redoStack = new(16);
    private bool _isReplayingHistory;

    /// <summary>True when at least one DevTools edit can be undone.</summary>
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>True when at least one undone DevTools edit can be redone.</summary>
    public bool CanRedo => _redoStack.Count > 0;

    /// <summary>Human-readable label of the most recent undoable DevTools edit, or null.</summary>
    public string? LastUndoLabel => _undoStack.Count > 0 ? _undoStack[^1].Label : null;

    /// <summary>Human-readable label of the most recent redoable DevTools edit, or null.</summary>
    public string? LastRedoLabel => _redoStack.Count > 0 ? _redoStack[^1].Label : null;

    private static ulong PackRuleKey(ushort scopeId, int sheetIndex, int ruleIndex)
        => ((ulong)scopeId << 48) | (((ulong)(uint)(sheetIndex + 1) & 0xFFFFFFUL) << 24) | ((uint)ruleIndex & 0xFFFFFFUL);

    private void RecordUndo(string label, Action undoAction, Action redoAction)
    {
        if (_isReplayingHistory) return;
        _redoStack.Clear();
        if (_undoStack.Count >= MaxUndoHistory)
        {
            _undoStack.RemoveAt(0);
        }
        _undoStack.Add(new UndoEntry(label, undoAction, redoAction));
    }

    private NodeEditState GetOrCreateNodeEdit(NodeId target)
    {
        if (!_nodeEdits.TryGetValue(target.RawValue, out var st))
        {
            st = new NodeEditState();
            _nodeEdits[target.RawValue] = st;
        }
        return st;
    }

    private void PruneNodeEditIfEmpty(uint rawId)
    {
        if (_nodeEdits.TryGetValue(rawId, out var st) && st.IsEmpty)
        {
            _nodeEdits.Remove(rawId);
        }
    }

    private void RecordNodeStyleUndo(
        string label,
        NodeId target,
        StyleDeclaration? beforeDecl,
        NodeVisualStyle beforeVisual,
        ExtendedLayoutStyle beforeExt,
        StyleDeclaration? afterDecl,
        NodeVisualStyle afterVisual,
        ExtendedLayoutStyle afterExt)
    {
        RecordUndo(label,
            () => RestoreNodeVisualAndLayout(target, beforeDecl, beforeVisual, beforeExt),
            () => RestoreNodeVisualAndLayout(target, afterDecl, afterVisual, afterExt));
    }

    private void RestoreNodeVisualAndLayout(
        NodeId target,
        StyleDeclaration? decl,
        NodeVisualStyle visual,
        ExtendedLayoutStyle ext)
    {
        if (!_arena.IsAlive(target)) return;
        StyleResolver.SetInlineStyle(_arena, target, decl?.Clone());
        StyleResolver.SetInlineTransform(_arena, target, visual.TranslateX, visual.TranslateY, visual.Opacity);
        LayoutStyleTable.SetStyle(_arena, target, in ext);
        StyleResolver.ResolveNode(_arena, target);
        MarkNodeAndParentLayoutDirty(target);
        _pipeline.RequestFrame();
    }

    private bool TryExecuteExtendedCommand(string rawCmd, DevToolsCommandDto command, NodeId root, out DevToolsCommandResultDto result)
    {
        if (rawCmd.Equals("applyCssText", StringComparison.OrdinalIgnoreCase)) { result = HandleApplyCssText(command); return true; }
        if (rawCmd.Equals("toggleInlineProperty", StringComparison.OrdinalIgnoreCase)) { result = HandleToggleInlineProperty(command); return true; }
        if (rawCmd.Equals("setRuleStyle", StringComparison.OrdinalIgnoreCase)) { result = HandleSetRuleStyle(command, root); return true; }
        if (rawCmd.Equals("toggleRuleProperty", StringComparison.OrdinalIgnoreCase)) { result = HandleToggleRuleProperty(command, root); return true; }
        if (rawCmd.Equals("removeRuleProperty", StringComparison.OrdinalIgnoreCase)) { result = HandleRemoveRuleProperty(command, root); return true; }
        if (rawCmd.Equals("resetRuleStyle", StringComparison.OrdinalIgnoreCase)) { result = HandleResetRuleStyle(command, root); return true; }
        if (rawCmd.Equals("setName", StringComparison.OrdinalIgnoreCase)) { result = HandleSetName(command); return true; }
        if (rawCmd.Equals("setAttribute", StringComparison.OrdinalIgnoreCase)) { result = HandleSetAttribute(command); return true; }
        if (rawCmd.Equals("removeAttribute", StringComparison.OrdinalIgnoreCase)) { result = HandleRemoveAttribute(command); return true; }
        if (rawCmd.Equals("toggleHidden", StringComparison.OrdinalIgnoreCase)) { result = HandleToggleHidden(command); return true; }
        if (rawCmd.Equals("insertElement", StringComparison.OrdinalIgnoreCase)) { result = HandleInsertElement(command, root); return true; }
        if (rawCmd.Equals("duplicateNode", StringComparison.OrdinalIgnoreCase)) { result = HandleDuplicateNode(command, root); return true; }
        if (rawCmd.Equals("deleteNode", StringComparison.OrdinalIgnoreCase)) { result = HandleDeleteNode(command, root); return true; }
        if (rawCmd.Equals("moveNode", StringComparison.OrdinalIgnoreCase)) { result = HandleMoveNode(command); return true; }
        if (rawCmd.Equals("exportCss", StringComparison.OrdinalIgnoreCase)) { result = HandleExportCss(command); return true; }
        if (rawCmd.Equals("undo", StringComparison.OrdinalIgnoreCase)) { result = HandleUndo(command); return true; }
        if (rawCmd.Equals("redo", StringComparison.OrdinalIgnoreCase)) { result = HandleRedo(command); return true; }

        result = default!;
        return false;
    }

    private DevToolsCommandResultDto ApplySingleInlineProperty(
        NodeId target,
        string rawProp,
        string rawValue,
        DevToolsCommandDto command,
        bool recordUndo = true)
    {
        var prop = (rawProp ?? string.Empty).Trim();
        var val = (rawValue ?? string.Empty).Trim();
        if (prop.Length == 0)
        {
            return new DevToolsCommandResultDto(false, command.Command, "Property name cannot be empty.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var canonical = DevToolsCssEngine.NormalizePropertyName(prop);
        var beforeDecl = StyleResolver.GetInlineStyle(_arena, target);
        var beforeVisual = _arena.GetVisualStyle(target);
        var beforeExt = LayoutStyleTable.GetStyle(_arena, target);

        if (_nodeEdits.TryGetValue(target.RawValue, out var existEdit) && existEdit.DisabledInline is not null)
        {
            existEdit.DisabledInline.Remove(canonical);
            PruneNodeEditIfEmpty(target.RawValue);
        }

        if (canonical == "opacity")
        {
            if (!DevToolsCssEngine.TryParseNumber(val, allowPxSuffix: false, out var opacity))
                return InvalidStyleValue(command, prop, val);
            var clamped = Math.Clamp(opacity, 0f, 1f);
            StyleResolver.SetInlineTransform(_arena, target, beforeVisual.TranslateX, beforeVisual.TranslateY, clamped);
            _pipeline.RequestFrame();
            if (recordUndo)
            {
                RecordNodeStyleUndo($"style opacity:{clamped:0.##}", target, beforeDecl, beforeVisual, beforeExt,
                    StyleResolver.GetInlineStyle(_arena, target), _arena.GetVisualStyle(target), LayoutStyleTable.GetStyle(_arena, target));
            }
            return StyleApplied(command, target, prop, clamped.ToString("0.###", CultureInfo.InvariantCulture));
        }

        if (canonical is "translate-x" or "translate-y")
        {
            if (!DevToolsCssEngine.TryParseNumber(val, allowPxSuffix: true, out var delta))
                return InvalidStyleValue(command, prop, val);
            var tx = canonical == "translate-x" ? delta : beforeVisual.TranslateX;
            var ty = canonical == "translate-y" ? delta : beforeVisual.TranslateY;
            StyleResolver.SetInlineTransform(_arena, target, tx, ty, beforeVisual.Opacity);
            _pipeline.RequestFrame();
            if (recordUndo)
            {
                RecordNodeStyleUndo($"style {canonical}:{val}", target, beforeDecl, beforeVisual, beforeExt,
                    StyleResolver.GetInlineStyle(_arena, target), _arena.GetVisualStyle(target), LayoutStyleTable.GetStyle(_arena, target));
            }
            return StyleApplied(command, target, prop, val);
        }

        var isReverseFlexDir = canonical == "flex-direction"
            && (val.Equals("row-reverse", StringComparison.OrdinalIgnoreCase) || val.Equals("column-reverse", StringComparison.OrdinalIgnoreCase));

        if (DevToolsCssEngine.IsExtendedLayoutProperty(canonical) || isReverseFlexDir)
        {
            var st = GetOrCreateNodeEdit(target);
            if (!st.HasBaseline)
            {
                st.Baseline = beforeExt;
                st.HasBaseline = true;
            }
            ref var ext = ref LayoutStyleTable.Edit(_arena, target);
            if (!DevToolsCssEngine.TryApplyToExtendedLayout(ref ext, canonical, val, out var extErr))
            {
                return new DevToolsCommandResultDto(false, command.Command, extErr, command.RequestId, Overlay.SelectedNode.RawValue);
            }
            (st.ActiveExtProps ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[canonical] = val;
            var afterExt = ext;
            MarkNodeAndParentLayoutDirty(target);
            _pipeline.RequestFrame();

            if (recordUndo)
            {
                RecordNodeStyleUndo($"style {canonical}:{val}", target, beforeDecl, beforeVisual, beforeExt,
                    StyleResolver.GetInlineStyle(_arena, target), _arena.GetVisualStyle(target), afterExt);
            }
            return StyleApplied(command, target, prop, val);
        }

        if (canonical == "flex-direction"
            && _nodeEdits.TryGetValue(target.RawValue, out var fdSt)
            && fdSt.ActiveExtProps is not null
            && fdSt.ActiveExtProps.Remove("flex-direction"))
        {
            ref var fdExt = ref LayoutStyleTable.Edit(_arena, target);
            DevToolsCssEngine.RestoreExtendedProperty(ref fdExt, in fdSt.Baseline, "flex-direction");
            PruneNodeEditIfEmpty(target.RawValue);
        }

        var decl = beforeDecl?.Clone() ?? new StyleDeclaration();
        if (!DevToolsCssEngine.TryApplyToStyleDeclaration(decl, canonical, val, _arena, target, out var errMsg))
        {
            return new DevToolsCommandResultDto(false, command.Command, errMsg, command.RequestId, Overlay.SelectedNode.RawValue);
        }

        StyleResolver.SetInlineStyle(_arena, target, decl);
        _arena.MarkDirty(target, DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline.RequestFrame();

        if (recordUndo)
        {
            RecordNodeStyleUndo($"style {canonical}:{val}", target, beforeDecl, beforeVisual, beforeExt,
                decl.Clone(), _arena.GetVisualStyle(target), LayoutStyleTable.GetStyle(_arena, target));
        }

        return StyleApplied(command, target, prop, val);
    }

    private DevToolsCommandResultDto HandleApplyCssText(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "applyCssText", out var target, out var err)) return err!;
        var pairs = DevToolsCssEngine.ParseCssDeclarationBlock(command.CssText ?? command.Value ?? string.Empty);
        if (pairs.Count == 0)
        {
            return new DevToolsCommandResultDto(false, "applyCssText", "No valid 'property: value' declarations found.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var beforeDecl = StyleResolver.GetInlineStyle(_arena, target);
        var beforeVisual = _arena.GetVisualStyle(target);
        var beforeExt = LayoutStyleTable.GetStyle(_arena, target);
        var appliedCount = 0;
        string? firstErr = null;

        for (var i = 0; i < pairs.Count; i++)
        {
            var (p, v) = pairs[i];
            var subRes = ApplySingleInlineProperty(target, p, v, command, recordUndo: false);
            if (subRes.Success) appliedCount++;
            else firstErr ??= subRes.Message;
        }

        if (appliedCount == 0)
        {
            return new DevToolsCommandResultDto(false, "applyCssText", firstErr ?? "Failed to apply declarations.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        RecordNodeStyleUndo($"paste {appliedCount} CSS decl(s)", target, beforeDecl, beforeVisual, beforeExt,
            StyleResolver.GetInlineStyle(_arena, target), _arena.GetVisualStyle(target), LayoutStyleTable.GetStyle(_arena, target));

        var msg = firstErr is not null
            ? $"Applied {appliedCount}/{pairs.Count} declaration(s) (skipped: {firstErr})."
            : $"Applied {appliedCount} CSS declaration(s) to {target}.";
        return new DevToolsCommandResultDto(true, "applyCssText", msg, command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleToggleInlineProperty(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "toggleInlineProperty", out var target, out var err)) return err!;
        var rawProp = (command.Property ?? string.Empty).Trim();
        if (rawProp.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "toggleInlineProperty", "Property is required.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var canonical = DevToolsCssEngine.NormalizePropertyName(rawProp);
        StyleOverrideDto? savedEntry = null;
        var hasDisabled = _nodeEdits.TryGetValue(target.RawValue, out var editSt)
            && editSt.DisabledInline is not null
            && editSt.DisabledInline.TryGetValue(canonical, out savedEntry);

        var wantEnabled = command.Enabled ?? hasDisabled;
        if (wantEnabled)
        {
            if (!hasDisabled || savedEntry is null)
            {
                return new DevToolsCommandResultDto(true, "toggleInlineProperty", $"{rawProp} is already enabled.", command.RequestId, Overlay.SelectedNode.RawValue);
            }

            editSt!.DisabledInline!.Remove(canonical);
            PruneNodeEditIfEmpty(target.RawValue);

            var res = ApplySingleInlineProperty(target, savedEntry.Property, savedEntry.Value, command, recordUndo: true);
            return res with { Command = "toggleInlineProperty", Message = $"Enabled {savedEntry.Property}: {savedEntry.Value}." };
        }
        else
        {
            var currentVal = ReadActiveInlinePropertyValue(target, canonical);
            if (currentVal is null)
            {
                return new DevToolsCommandResultDto(false, "toggleInlineProperty", $"Inline property '{rawProp}' is not currently active.", command.RequestId, Overlay.SelectedNode.RawValue);
            }

            var beforeDecl = StyleResolver.GetInlineStyle(_arena, target);
            var beforeVisual = _arena.GetVisualStyle(target);
            var beforeExt = LayoutStyleTable.GetStyle(_arena, target);

            var st = GetOrCreateNodeEdit(target);
            (st.DisabledInline ??= new Dictionary<string, StyleOverrideDto>(StringComparer.OrdinalIgnoreCase))[canonical] = new StyleOverrideDto(rawProp, currentVal, Enabled: false);

            RemoveInlinePropertyCore(target, canonical);
            RecordNodeStyleUndo($"disable {rawProp}", target, beforeDecl, beforeVisual, beforeExt,
                StyleResolver.GetInlineStyle(_arena, target), _arena.GetVisualStyle(target), LayoutStyleTable.GetStyle(_arena, target));

            return new DevToolsCommandResultDto(true, "toggleInlineProperty", $"Disabled {rawProp} (uncheck).", command.RequestId, Overlay.SelectedNode.RawValue);
        }
    }

    private string? ReadActiveInlinePropertyValue(NodeId target, string canonical)
    {
        if (canonical == "opacity") return FormattableString.Invariant($"{_arena.GetVisualStyle(target).Opacity:0.##}");
        if (canonical == "translate-x") return DevToolsCssEngine.FormatPx(_arena.GetVisualStyle(target).TranslateX);
        if (canonical == "translate-y") return DevToolsCssEngine.FormatPx(_arena.GetVisualStyle(target).TranslateY);
        if (_nodeEdits.TryGetValue(target.RawValue, out var st)
            && st.ActiveExtProps is not null
            && st.ActiveExtProps.TryGetValue(canonical, out var extVal))
        {
            return extVal;
        }
        var decl = StyleResolver.GetInlineStyle(_arena, target);
        return decl is not null ? DevToolsCssEngine.ReadFromStyleDeclaration(decl, canonical) : null;
    }

    private void RemoveInlinePropertyCore(NodeId target, string canonical)
    {
        if (canonical is "opacity" or "translate-x" or "translate-y")
        {
            var visual = _arena.GetVisualStyle(target);
            var tx = canonical == "translate-x" ? 0f : visual.TranslateX;
            var ty = canonical == "translate-y" ? 0f : visual.TranslateY;
            var op = canonical == "opacity" ? 1f : visual.Opacity;
            StyleResolver.SetInlineTransform(_arena, target, tx, ty, op);
        }

        if (_nodeEdits.TryGetValue(target.RawValue, out var st)
            && st.ActiveExtProps is not null
            && st.ActiveExtProps.Remove(canonical))
        {
            ref var ext = ref LayoutStyleTable.Edit(_arena, target);
            DevToolsCssEngine.RestoreExtendedProperty(ref ext, in st.Baseline, canonical);
            PruneNodeEditIfEmpty(target.RawValue);
            MarkNodeAndParentLayoutDirty(target);
        }

        var decl = StyleResolver.GetInlineStyle(_arena, target);
        if (decl is not null)
        {
            _ = DevToolsCssEngine.TryRemoveFromStyleDeclaration(decl, canonical);
            StyleResolver.SetInlineStyle(_arena, target, decl);
        }

        StyleResolver.ResolveNode(_arena, target);
        _arena.MarkDirty(target, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline.RequestFrame();
    }

    private void ClearExtendedAndDisabledOverrides(NodeId target)
    {
        if (_nodeEdits.Remove(target.RawValue, out var st) && st.HasBaseline)
        {
            LayoutStyleTable.SetStyle(_arena, target, in st.Baseline);
            MarkNodeAndParentLayoutDirty(target);
        }
    }

    private void MarkNodeAndParentLayoutDirty(NodeId target)
    {
        _arena.MarkDirty(target, DirtyFlags.Layout | DirtyFlags.Paint);
        var parent = _arena.GetTopology(target).Parent;
        if (!parent.IsNone && _arena.IsAlive(parent))
        {
            _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    // ─── Matched Stylesheet Rule Live Editing ───────────────────────────────────────────

    private bool TryResolveRuleAddress(
        DevToolsCommandDto command,
        string cmdName,
        out ushort scopeId,
        out int sheetIndex,
        out int ruleIndex,
        out ulong ruleKey,
        out DevToolsCommandResultDto? error)
    {
        scopeId = 0;
        sheetIndex = -1;
        ruleIndex = -1;
        ruleKey = 0;
        error = null;
        if (!command.RuleIndex.HasValue || command.RuleIndex.Value < 0)
        {
            error = new DevToolsCommandResultDto(false, cmdName, $"{cmdName} requires a valid ruleIndex.", command.RequestId, Overlay.SelectedNode.RawValue);
            return false;
        }
        scopeId = command.ScopeId ?? (ushort)0;
        sheetIndex = command.SheetIndex ?? (scopeId != 0 ? -1 : 0);
        ruleIndex = command.RuleIndex.Value;
        ruleKey = PackRuleKey(scopeId, sheetIndex, ruleIndex);
        return true;
    }

    private RuleEditState EnsureOriginalRuleSnapshot(ushort scopeId, int sheetIndex, int ruleIndex, ulong ruleKey)
    {
        if (!_ruleEdits.TryGetValue(ruleKey, out var st))
        {
            st = new RuleEditState
            {
                OriginalSnapshot = StyleResolver.TryCloneStyleRuleDeclaration(_arena, scopeId, sheetIndex, ruleIndex)
            };
            _ruleEdits[ruleKey] = st;
        }
        return st;
    }

    private void ApplyRuleSnapshotAndResolve(ushort scopeId, int sheetIndex, int ruleIndex, StyleDeclaration snapshot, NodeId root)
    {
        if (StyleResolver.TryEditStyleRule(_arena, scopeId, sheetIndex, ruleIndex, d => d.CopyFrom(snapshot)))
        {
            ReResolveAfterRuleEdit(root);
        }
    }

    private void ReResolveAfterRuleEdit(NodeId root)
    {
        var effectiveRoot = !root.IsNone && _arena.IsAlive(root) ? root : InspectedRoot;
        if (!effectiveRoot.IsNone && _arena.IsAlive(effectiveRoot))
        {
            StyleResolver.ResolveTree(_arena, effectiveRoot);
            _arena.MarkDirty(effectiveRoot, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        _pipeline.RequestFrame();
    }

    private DevToolsCommandResultDto HandleSetRuleStyle(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveRuleAddress(command, "setRuleStyle", out var scopeId, out var sheetIndex, out var ruleIndex, out var ruleKey, out var err)) return err!;
        var rawProp = (command.Property ?? string.Empty).Trim();
        var rawVal = (command.Value ?? string.Empty).Trim();
        if (rawProp.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "setRuleStyle", "Property is required.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var canonical = DevToolsCssEngine.NormalizePropertyName(rawProp);
        var beforeDecl = StyleResolver.TryCloneStyleRuleDeclaration(_arena, scopeId, sheetIndex, ruleIndex);
        if (beforeDecl is null)
        {
            return new DevToolsCommandResultDto(false, "setRuleStyle", "Target stylesheet rule could not be resolved.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var testClone = beforeDecl.Clone();
        if (!DevToolsCssEngine.TryApplyToStyleDeclaration(testClone, canonical, rawVal, _arena, NodeId.None, out var parseErr))
        {
            return new DevToolsCommandResultDto(false, "setRuleStyle", parseErr, command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var st = EnsureOriginalRuleSnapshot(scopeId, sheetIndex, ruleIndex, ruleKey);
        st.DisabledProps?.Remove(canonical);

        if (!StyleResolver.TryEditStyleRule(_arena, scopeId, sheetIndex, ruleIndex, d => d.CopyFrom(testClone)))
        {
            return new DevToolsCommandResultDto(false, "setRuleStyle", "Failed to apply edit to stylesheet rule.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        ReResolveAfterRuleEdit(root);
        var afterDecl = testClone.Clone();
        RecordUndo($"rule {canonical}:{rawVal}",
            () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, beforeDecl, root),
            () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, afterDecl, root));

        return new DevToolsCommandResultDto(true, "setRuleStyle", $"Updated matched rule {canonical}: {rawVal}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleToggleRuleProperty(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveRuleAddress(command, "toggleRuleProperty", out var scopeId, out var sheetIndex, out var ruleIndex, out var ruleKey, out var err)) return err!;
        var rawProp = (command.Property ?? string.Empty).Trim();
        if (rawProp.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "toggleRuleProperty", "Property is required.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var canonical = DevToolsCssEngine.NormalizePropertyName(rawProp);
        var beforeDecl = StyleResolver.TryCloneStyleRuleDeclaration(_arena, scopeId, sheetIndex, ruleIndex);
        if (beforeDecl is null)
        {
            return new DevToolsCommandResultDto(false, "toggleRuleProperty", "Target stylesheet rule not found.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var st = EnsureOriginalRuleSnapshot(scopeId, sheetIndex, ruleIndex, ruleKey);
        string? savedVal = null;
        var hasDisabled = st.DisabledProps is not null && st.DisabledProps.TryGetValue(canonical, out savedVal);
        var wantEnabled = command.Enabled ?? hasDisabled;

        if (wantEnabled)
        {
            if (!hasDisabled || savedVal is null)
            {
                return new DevToolsCommandResultDto(true, "toggleRuleProperty", $"Rule property '{canonical}' is already enabled.", command.RequestId, Overlay.SelectedNode.RawValue);
            }

            st.DisabledProps!.Remove(canonical);
            var nextDecl = beforeDecl.Clone();
            if (!DevToolsCssEngine.TryApplyToStyleDeclaration(nextDecl, canonical, savedVal, _arena, NodeId.None, out var errMsg))
            {
                return new DevToolsCommandResultDto(false, "toggleRuleProperty", errMsg, command.RequestId, Overlay.SelectedNode.RawValue);
            }
            ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, nextDecl, root);
            RecordUndo($"enable rule {canonical}",
                () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, beforeDecl, root),
                () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, nextDecl, root));
            return new DevToolsCommandResultDto(true, "toggleRuleProperty", $"Re-enabled rule property {canonical}: {savedVal}.", command.RequestId, Overlay.SelectedNode.RawValue);
        }
        else
        {
            var currentVal = DevToolsCssEngine.ReadFromStyleDeclaration(beforeDecl, canonical);
            if (currentVal is null)
            {
                return new DevToolsCommandResultDto(false, "toggleRuleProperty", $"Rule property '{canonical}' is not active on this rule.", command.RequestId, Overlay.SelectedNode.RawValue);
            }

            var nextDecl = beforeDecl.Clone();
            if (!DevToolsCssEngine.TryRemoveFromStyleDeclaration(nextDecl, canonical))
            {
                return new DevToolsCommandResultDto(false, "toggleRuleProperty", $"Cannot disable property '{canonical}'.", command.RequestId, Overlay.SelectedNode.RawValue);
            }

            (st.DisabledProps ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[canonical] = currentVal;
            ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, nextDecl, root);
            RecordUndo($"disable rule {canonical}",
                () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, beforeDecl, root),
                () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, nextDecl, root));
            return new DevToolsCommandResultDto(true, "toggleRuleProperty", $"Disabled rule property {canonical}.", command.RequestId, Overlay.SelectedNode.RawValue);
        }
    }

    private DevToolsCommandResultDto HandleRemoveRuleProperty(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveRuleAddress(command, "removeRuleProperty", out var scopeId, out var sheetIndex, out var ruleIndex, out var ruleKey, out var err)) return err!;
        var canonical = DevToolsCssEngine.NormalizePropertyName((command.Property ?? string.Empty).Trim());
        var beforeDecl = StyleResolver.TryCloneStyleRuleDeclaration(_arena, scopeId, sheetIndex, ruleIndex);
        if (beforeDecl is null)
        {
            return new DevToolsCommandResultDto(false, "removeRuleProperty", "Target stylesheet rule not found.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var st = EnsureOriginalRuleSnapshot(scopeId, sheetIndex, ruleIndex, ruleKey);
        st.DisabledProps?.Remove(canonical);

        var nextDecl = beforeDecl.Clone();
        _ = DevToolsCssEngine.TryRemoveFromStyleDeclaration(nextDecl, canonical);
        ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, nextDecl, root);
        RecordUndo($"remove rule {canonical}",
            () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, beforeDecl, root),
            () => ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, nextDecl, root));
        return new DevToolsCommandResultDto(true, "removeRuleProperty", $"Removed rule property {canonical}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleResetRuleStyle(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveRuleAddress(command, "resetRuleStyle", out var scopeId, out var sheetIndex, out var ruleIndex, out var ruleKey, out var err)) return err!;
        if (!_ruleEdits.TryGetValue(ruleKey, out var st) || st.OriginalSnapshot is null)
        {
            return new DevToolsCommandResultDto(true, "resetRuleStyle", "Rule has no DevTools modifications.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var orig = st.OriginalSnapshot;
        var beforeDecl = StyleResolver.TryCloneStyleRuleDeclaration(_arena, scopeId, sheetIndex, ruleIndex);
        _ruleEdits.Remove(ruleKey);
        ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, orig, root);

        if (beforeDecl is not null)
        {
            RecordUndo("reset rule",
                () =>
                {
                    _ruleEdits[ruleKey] = new RuleEditState { OriginalSnapshot = orig };
                    ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, beforeDecl, root);
                },
                () =>
                {
                    _ruleEdits.Remove(ruleKey);
                    ApplyRuleSnapshotAndResolve(scopeId, sheetIndex, ruleIndex, orig, root);
                });
        }

        return new DevToolsCommandResultDto(true, "resetRuleStyle", "Restored matched rule to original declarations.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    // ─── Dynamic DOM Content, Attributes & Tree Editing ────────────────────────────────

    private DevToolsCommandResultDto HandleSetName(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "setName", out var target, out var err)) return err!;
        var prevName = _arena.GetDebugName(target);
        var nextName = command.Name ?? command.Value ?? string.Empty;
        _arena.SetDebugName(target, nextName);
        _pipeline.RequestFrame();
        RecordUndo($"rename #{nextName}",
            () => { if (_arena.IsAlive(target)) { _arena.SetDebugName(target, prevName); _pipeline.RequestFrame(); } },
            () => { if (_arena.IsAlive(target)) { _arena.SetDebugName(target, nextName); _pipeline.RequestFrame(); } });
        return new DevToolsCommandResultDto(true, "setName", $"Renamed {target} to '{_arena.GetDebugName(target)}'.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleSetAttribute(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "setAttribute", out var target, out var err)) return err!;
        var rawName = (command.AttributeName ?? command.Property ?? string.Empty).Trim();
        if (rawName.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "setAttribute", "AttributeName is required.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var attrName = rawName.StartsWith("data-", StringComparison.OrdinalIgnoreCase) ? rawName.ToLowerInvariant() : "data-" + rawName.ToLowerInvariant();
        var nextVal = command.AttributeValue ?? command.Value ?? string.Empty;
        var prevVal = StyleResolver.GetDataAttribute(_arena, target, attrName);

        ApplyDataAttribute(target, attrName, nextVal);
        RecordUndo($"attr {attrName}={nextVal}",
            () => ApplyDataAttribute(target, attrName, prevVal),
            () => ApplyDataAttribute(target, attrName, nextVal));

        return new DevToolsCommandResultDto(true, "setAttribute", $"Set [{attrName}=\"{nextVal}\"] on {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleRemoveAttribute(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "removeAttribute", out var target, out var err)) return err!;
        var rawName = (command.AttributeName ?? command.Property ?? string.Empty).Trim();
        if (rawName.Length == 0)
        {
            return new DevToolsCommandResultDto(false, "removeAttribute", "AttributeName is required.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var attrName = rawName.StartsWith("data-", StringComparison.OrdinalIgnoreCase) ? rawName.ToLowerInvariant() : "data-" + rawName.ToLowerInvariant();
        var prevVal = StyleResolver.GetDataAttribute(_arena, target, attrName);
        ApplyDataAttribute(target, attrName, null);

        if (prevVal is not null)
        {
            RecordUndo($"remove [{attrName}]",
                () => ApplyDataAttribute(target, attrName, prevVal),
                () => ApplyDataAttribute(target, attrName, null));
        }

        return new DevToolsCommandResultDto(true, "removeAttribute", $"Removed [{attrName}] from {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private void ApplyDataAttribute(NodeId target, string attrName, string? value)
    {
        if (!_arena.IsAlive(target)) return;
        if (value is null) StyleResolver.RemoveDataAttribute(_arena, target, attrName);
        else StyleResolver.SetDataAttribute(_arena, target, attrName, value);
        StyleResolver.ResolveNode(_arena, target);
        _arena.MarkDirty(target, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline.RequestFrame();
    }

    private DevToolsCommandResultDto HandleToggleHidden(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "toggleHidden", out var target, out var err)) return err!;
        var isCurrentlyHidden = LayoutStyleTable.GetStyle(_arena, target).Display == LayoutDisplayMode.None;
        var nextHidden = command.Enabled ?? !isCurrentlyHidden;
        if (nextHidden == isCurrentlyHidden)
        {
            return new DevToolsCommandResultDto(true, "toggleHidden", nextHidden ? "Element already hidden." : "Element already visible.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        if (nextHidden)
        {
            var res = ApplySingleInlineProperty(target, "display", "none", command, recordUndo: true);
            return res with { Command = "toggleHidden", Message = $"Hidden {target} (display: none)." };
        }

        var hadEdit = _nodeEdits.TryGetValue(target.RawValue, out var st);
        var restoredDisplay = hadEdit && st!.HasBaseline && st.Baseline.Display != LayoutDisplayMode.None
            ? DevToolsCssEngine.FormatDisplay(st.Baseline.Display)
            : "flex";

        if (hadEdit && st!.ActiveExtProps is not null && st.ActiveExtProps.ContainsKey("display"))
        {
            var beforeDecl = StyleResolver.GetInlineStyle(_arena, target);
            var beforeVisual = _arena.GetVisualStyle(target);
            var beforeExt = LayoutStyleTable.GetStyle(_arena, target);
            RemoveInlinePropertyCore(target, "display");
            RecordNodeStyleUndo("show element", target, beforeDecl, beforeVisual, beforeExt,
                StyleResolver.GetInlineStyle(_arena, target), _arena.GetVisualStyle(target), LayoutStyleTable.GetStyle(_arena, target));
            return new DevToolsCommandResultDto(true, "toggleHidden", $"Shown {target} (display: {restoredDisplay}).", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var showRes = ApplySingleInlineProperty(target, "display", restoredDisplay, command, recordUndo: true);
        return showRes with { Command = "toggleHidden", Message = $"Shown {target} (display: {restoredDisplay})." };
    }

    private DevToolsCommandResultDto HandleInsertElement(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveTargetNode(command, "insertElement", out var target, out var err)) return err!;
        var tag = ParseElementTag(command.Tag);
        var posMode = (command.PositionMode ?? "append").Trim().ToLowerInvariant();

        NodeId parent;
        NodeId beforeSibling = NodeId.None;
        if (posMode is "before" or "after")
        {
            parent = _arena.GetTopology(target).Parent;
            if (parent.IsNone || !_arena.IsAlive(parent))
            {
                return new DevToolsCommandResultDto(false, "insertElement", "Cannot insert sibling around root node; use 'append'.", command.RequestId, Overlay.SelectedNode.RawValue);
            }
            beforeSibling = posMode == "before" ? target : _arena.GetTopology(target).NextSibling;
        }
        else
        {
            parent = target;
        }

        var debugName = !string.IsNullOrWhiteSpace(command.Name) ? command.Name.Trim() : $"DevTools{tag}";
        var created = _arena.CreateNode(tag, debugName);
        var parentScope = StyleResolver.GetNodeScope(_arena, parent);
        if (parentScope != 0) StyleResolver.SetNodeScope(_arena, created, parentScope);

        var initialText = command.Text;
        if (initialText is null && tag is ElementTag.Text or ElementTag.Button or ElementTag.Span)
        {
            initialText = tag == ElementTag.Button ? "New Button" : "New Text";
        }
        if (!string.IsNullOrEmpty(initialText)) _arena.SetText(created, initialText);

        if (!string.IsNullOrWhiteSpace(command.ClassName))
        {
            var clsParts = command.ClassName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < clsParts.Length; i++)
            {
                var c = clsParts[i].TrimStart('.');
                if (c.Length > 0) _arena.ToggleClass(created, CssAtomRegistry.Intern(c), true);
            }
        }

        if (beforeSibling.IsNone) _arena.AppendChild(parent, created);
        else _arena.InsertBefore(parent, created, beforeSibling);

        if (string.IsNullOrWhiteSpace(command.CssText) && string.IsNullOrWhiteSpace(command.ClassName))
        {
            if (tag == ElementTag.Button)
            {
                StyleResolver.SetInlineStyle(_arena, created, new StyleDeclaration
                {
                    Padding = new EdgeInsets(6f, 12f, 6f, 12f),
                    Background = ColorRgba.FromHex("#1677FF"),
                    Color = ColorRgba.FromHex("#FFFFFF"),
                    BorderRadius = 6f,
                    FontSize = 13f
                });
            }
            else if (tag == ElementTag.Div)
            {
                StyleResolver.SetInlineStyle(_arena, created, new StyleDeclaration
                {
                    Padding = EdgeInsets.All(8f),
                    Border = EdgeInsets.All(1f),
                    BorderColor = ColorRgba.FromHex("#4096FF"),
                    Background = new ColorRgba(64, 150, 255, 28),
                    BorderRadius = 4f
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(command.CssText))
        {
            var decls = DevToolsCssEngine.ParseCssDeclarationBlock(command.CssText);
            for (var i = 0; i < decls.Count; i++)
            {
                _ = ApplySingleInlineProperty(created, decls[i].Property, decls[i].Value, command, recordUndo: false);
            }
        }

        StyleResolver.ResolveNode(_arena, created);
        MarkNodeAndParentLayoutDirty(created);
        Overlay.SelectedNode = created;
        _pipeline.RequestFrame();

        return new DevToolsCommandResultDto(
            Success: true,
            Command: "insertElement",
            Message: $"Inserted <{tag.ToString().ToLowerInvariant()}> ({created}).",
            RequestId: command.RequestId,
            SelectedNodeId: created.RawValue,
            CreatedNodeId: created.RawValue);
    }

    private DevToolsCommandResultDto HandleDuplicateNode(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveTargetNode(command, "duplicateNode", out var target, out var err)) return err!;
        var parent = _arena.GetTopology(target).Parent;
        if (target == root || parent.IsNone || !_arena.IsAlive(parent))
        {
            return new DevToolsCommandResultDto(false, "duplicateNode", "Cannot duplicate root node.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var clone = CloneSubtree(target);
        var nextSib = _arena.GetTopology(target).NextSibling;
        if (nextSib.IsNone) _arena.AppendChild(parent, clone);
        else _arena.InsertBefore(parent, clone, nextSib);

        StyleResolver.ResolveTree(_arena, clone);
        MarkNodeAndParentLayoutDirty(clone);
        Overlay.SelectedNode = clone;
        _pipeline.RequestFrame();

        return new DevToolsCommandResultDto(
            Success: true,
            Command: "duplicateNode",
            Message: $"Duplicated {target} -> {clone}.",
            RequestId: command.RequestId,
            SelectedNodeId: clone.RawValue,
            CreatedNodeId: clone.RawValue);
    }

    private NodeId CloneSubtree(NodeId source)
    {
        var tag = _arena.GetTag(source);
        var name = _arena.GetDebugName(source);
        var clone = _arena.CreateNode(tag, string.IsNullOrEmpty(name) ? null : name + "_Copy");
        var scope = StyleResolver.GetNodeScope(_arena, source);
        if (scope != 0) StyleResolver.SetNodeScope(_arena, clone, scope);

        var text = _arena.GetText(source);
        if (text is not null) _arena.SetText(clone, text);

        foreach (var atom in _arena.GetClassAtoms(source))
        {
            _arena.ToggleClass(clone, atom, true);
        }

        var attrs = new List<KeyValuePair<string, string>>(4);
        StyleResolver.CollectDataAttributes(_arena, source, attrs);
        for (var i = 0; i < attrs.Count; i++)
        {
            StyleResolver.SetDataAttribute(_arena, clone, attrs[i].Key, attrs[i].Value);
        }

        var inline = StyleResolver.GetInlineStyle(_arena, source);
        if (inline is not null) StyleResolver.SetInlineStyle(_arena, clone, inline.Clone());

        if (LayoutStyleTable.TryGetTable(_arena, out var extTable) && extTable is not null && extTable.HasStyle(_arena, source))
        {
            var ext = extTable.Get(_arena, source);
            LayoutStyleTable.SetStyle(_arena, clone, in ext);
        }

        var srcVisual = _arena.GetVisualStyle(source);
        if (MathF.Abs(srcVisual.Opacity - 1f) > 0.001f || MathF.Abs(srcVisual.TranslateX) > 0.01f || MathF.Abs(srcVisual.TranslateY) > 0.01f)
        {
            StyleResolver.SetInlineTransform(_arena, clone, srcVisual.TranslateX, srcVisual.TranslateY, srcVisual.Opacity);
        }

        var child = _arena.GetTopology(source).FirstChild;
        while (!child.IsNone)
        {
            if (_arena.IsAlive(child) && !IsNodeExcluded(child))
            {
                _arena.AppendChild(clone, CloneSubtree(child));
            }
            child = _arena.GetTopology(child).NextSibling;
        }

        return clone;
    }

    private DevToolsCommandResultDto HandleDeleteNode(DevToolsCommandDto command, NodeId root)
    {
        if (!TryResolveTargetNode(command, "deleteNode", out var target, out var err)) return err!;
        var top = _arena.GetTopology(target);
        if (target == root || top.Parent.IsNone || !_arena.IsAlive(top.Parent))
        {
            return new DevToolsCommandResultDto(false, "deleteNode", "Cannot delete root element.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var fallbackSelection = !top.NextSibling.IsNone && _arena.IsAlive(top.NextSibling) && !IsNodeExcluded(top.NextSibling)
            ? top.NextSibling
            : (!top.PrevSibling.IsNone && _arena.IsAlive(top.PrevSibling) && !IsNodeExcluded(top.PrevSibling)
                ? top.PrevSibling
                : top.Parent);

        var parent = top.Parent;
        _nodeEdits.Remove(target.RawValue);
        _arena.DestroySubtree(target);
        _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);

        if (Overlay.HoveredNode == target) Overlay.HoveredNode = NodeId.None;
        if (Overlay.SelectedNode == target) Overlay.SelectedNode = fallbackSelection;
        _pipeline.RequestFrame();

        return new DevToolsCommandResultDto(true, "deleteNode", $"Deleted {target}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleMoveNode(DevToolsCommandDto command)
    {
        if (!TryResolveTargetNode(command, "moveNode", out var target, out var err)) return err!;
        var top = _arena.GetTopology(target);
        var parent = top.Parent;
        if (parent.IsNone || !_arena.IsAlive(parent))
        {
            return new DevToolsCommandResultDto(false, "moveNode", "Cannot reorder root element.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var dir = (command.PositionMode ?? command.Value ?? "up").Trim().ToLowerInvariant();
        if (dir == "up")
        {
            var prev = top.PrevSibling;
            if (prev.IsNone || !_arena.IsAlive(prev))
            {
                return new DevToolsCommandResultDto(false, "moveNode", "Element is already the first sibling.", command.RequestId, Overlay.SelectedNode.RawValue);
            }
            _arena.MoveBefore(parent, target, prev);
            _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
            _pipeline.RequestFrame();

            RecordUndo("move node up",
                () =>
                {
                    if (_arena.IsAlive(parent) && _arena.IsAlive(target) && _arena.IsAlive(prev))
                    {
                        _arena.MoveBefore(parent, target, _arena.GetTopology(prev).NextSibling);
                        _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
                        _pipeline.RequestFrame();
                    }
                },
                () =>
                {
                    if (_arena.IsAlive(parent) && _arena.IsAlive(target) && _arena.IsAlive(prev))
                    {
                        _arena.MoveBefore(parent, target, prev);
                        _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
                        _pipeline.RequestFrame();
                    }
                });
            return new DevToolsCommandResultDto(true, "moveNode", $"Moved {target} up.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        if (dir == "down")
        {
            var next = top.NextSibling;
            if (next.IsNone || !_arena.IsAlive(next) || IsNodeExcluded(next))
            {
                return new DevToolsCommandResultDto(false, "moveNode", "Element is already the last sibling.", command.RequestId, Overlay.SelectedNode.RawValue);
            }
            _arena.MoveBefore(parent, target, _arena.GetTopology(next).NextSibling);
            _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
            _pipeline.RequestFrame();

            RecordUndo("move node down",
                () =>
                {
                    if (_arena.IsAlive(parent) && _arena.IsAlive(target) && _arena.IsAlive(next))
                    {
                        _arena.MoveBefore(parent, target, next);
                        _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
                        _pipeline.RequestFrame();
                    }
                },
                () =>
                {
                    if (_arena.IsAlive(parent) && _arena.IsAlive(target) && _arena.IsAlive(next))
                    {
                        _arena.MoveBefore(parent, target, _arena.GetTopology(next).NextSibling);
                        _arena.MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
                        _pipeline.RequestFrame();
                    }
                });
            return new DevToolsCommandResultDto(true, "moveNode", $"Moved {target} down.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        return new DevToolsCommandResultDto(false, "moveNode", $"Unknown move direction '{dir}'. Use 'up' or 'down'.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleExportCss(DevToolsCommandDto command)
    {
        var target = command.NodeId.HasValue && command.NodeId.Value != 0u
            ? new NodeId(command.NodeId.Value)
            : Overlay.SelectedNode;
        if (target.IsNone || !_arena.IsAlive(target) || IsNodeExcluded(target))
        {
            return new DevToolsCommandResultDto(false, "exportCss", "Select a live element to export CSS.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var css = BuildExportCssForNode(target);
        return new DevToolsCommandResultDto(
            Success: true,
            Command: "exportCss",
            Message: css.Length > 0 ? "Exported CSS snippet." : "No inline or rule modifications on selected element.",
            RequestId: command.RequestId,
            SelectedNodeId: Overlay.SelectedNode.RawValue,
            ExportedCss: css);
    }

    /// <summary>Generates a clean copy-pasteable CSS snippet for <paramref name="target"/>'s live inline overrides and modified rules.</summary>
    public string BuildExportCssForNode(NodeId target)
    {
        if (target.IsNone || !_arena.IsAlive(target)) return string.Empty;
        var sb = new StringBuilder(128);
        var overrides = CollectInlineOverrides(target);
        if (overrides is { Length: > 0 })
        {
            var hasEnabled = false;
            for (var i = 0; i < overrides.Length; i++)
            {
                if (overrides[i].Enabled) { hasEnabled = true; break; }
            }
            if (hasEnabled)
            {
                var atoms = _arena.GetClassAtoms(target);
                if (atoms.Count > 0)
                {
                    foreach (var atom in atoms)
                    {
                        sb.Append('.').Append(CssAtomRegistry.GetName(atom) ?? FormattableString.Invariant($"c{atom}"));
                    }
                }
                else
                {
                    sb.Append(FormatElementTag(_arena.GetTag(target)));
                }
                sb.AppendLine(" {");
                for (var i = 0; i < overrides.Length; i++)
                {
                    if (!overrides[i].Enabled) continue;
                    var k = DevToolsCssEngine.NormalizePropertyName(overrides[i].Property);
                    sb.Append("  ").Append(k).Append(": ").Append(overrides[i].Value).AppendLine(";");
                }
                sb.AppendLine("}");
            }
        }

        var matches = new List<StyleRuleMatch>(4);
        StyleResolver.CollectMatchedRules(_arena, target, matches);
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            var key = PackRuleKey(m.ScopeId, m.SheetIndex, m.RuleIndex);
            if (!_ruleEdits.ContainsKey(key)) continue;
            if (sb.Length > 0) sb.AppendLine();
            sb.Append(FormatSelector(m.Rule.Selector)).AppendLine(" {");
            var decls = FormatDeclarations(m.Rule.Declarations);
            for (var d = 0; d < decls.Length; d++)
            {
                sb.Append("  ").Append(decls[d]).AppendLine(";");
            }
            sb.AppendLine("}");
        }

        return sb.ToString().TrimEnd();
    }

    private DevToolsCommandResultDto HandleUndo(DevToolsCommandDto command)
    {
        if (_undoStack.Count == 0)
        {
            return new DevToolsCommandResultDto(false, "undo", "Nothing to undo.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var entry = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _isReplayingHistory = true;
        try { entry.UndoAction(); }
        finally { _isReplayingHistory = false; }
        _redoStack.Add(entry);
        return new DevToolsCommandResultDto(true, "undo", $"Undid {entry.Label}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private DevToolsCommandResultDto HandleRedo(DevToolsCommandDto command)
    {
        if (_redoStack.Count == 0)
        {
            return new DevToolsCommandResultDto(false, "redo", "Nothing to redo.", command.RequestId, Overlay.SelectedNode.RawValue);
        }

        var entry = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _isReplayingHistory = true;
        try { entry.RedoAction(); }
        finally { _isReplayingHistory = false; }
        _undoStack.Add(entry);
        return new DevToolsCommandResultDto(true, "redo", $"Redid {entry.Label}.", command.RequestId, Overlay.SelectedNode.RawValue);
    }

    private static ElementTag ParseElementTag(string? rawTag) => (rawTag ?? "div").Trim().ToLowerInvariant() switch
    {
        "text" or "p" or "label" => ElementTag.Text,
        "span" => ElementTag.Span,
        "button" or "btn" => ElementTag.Button,
        "input" => ElementTag.Input,
        "scroll-view" or "scrollview" => ElementTag.ScrollView,
        _ => ElementTag.Div
    };

    private AttributeDto[]? CollectNodeAttributes(NodeId node)
    {
        var list = new List<KeyValuePair<string, string>>(4);
        StyleResolver.CollectDataAttributes(_arena, node, list);
        if (list.Count == 0) return null;
        var dtos = new AttributeDto[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            dtos[i] = new AttributeDto(list[i].Key, list[i].Value);
        }
        return dtos;
    }

    private bool IsRuleModified(ushort scopeId, int sheetIndex, int ruleIndex)
        => _ruleEdits.ContainsKey(PackRuleKey(scopeId, sheetIndex, ruleIndex));

    private StyleOverrideDto[]? GetDisabledRuleDeclarations(ushort scopeId, int sheetIndex, int ruleIndex)
    {
        if (!_ruleEdits.TryGetValue(PackRuleKey(scopeId, sheetIndex, ruleIndex), out var st)
            || st.DisabledProps is null
            || st.DisabledProps.Count == 0)
        {
            return null;
        }
        var arr = new StyleOverrideDto[st.DisabledProps.Count];
        var idx = 0;
        foreach (var kv in st.DisabledProps)
        {
            arr[idx++] = new StyleOverrideDto(kv.Key, kv.Value, Enabled: false);
        }
        return arr;
    }

    private void AppendExtendedAndDisabledInlineOverrides(NodeId node, List<StyleOverrideDto> list)
    {
        if (!_nodeEdits.TryGetValue(node.RawValue, out var st)) return;
        if (st.ActiveExtProps is { Count: > 0 })
        {
            foreach (var kv in st.ActiveExtProps)
            {
                list.Add(new StyleOverrideDto(kv.Key, kv.Value, Enabled: true));
            }
        }
        if (st.DisabledInline is { Count: > 0 })
        {
            foreach (var kv in st.DisabledInline)
            {
                list.Add(kv.Value);
            }
        }
    }
}
