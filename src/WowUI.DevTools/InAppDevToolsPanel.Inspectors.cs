using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.DevTools;

public sealed partial class InAppDevToolsPanel
{
    private void BuildStylesSubTab(NodeArena arena, NodeId parent, ElementNodeDto? selectedDto)
    {
        if (selectedDto is null)
        {
            var emptyCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsNoSel", ClassCard);
            arena.AppendChild(parent, emptyCard);
            AddTextLine(arena, emptyCard, ClassCardTitle, "Styles Inspector");
            AddTextLine(arena, emptyCard, ClassMutedText, "Select an element from the tree or press Pick (Ctrl+Shift+C) to edit styles live.");
            return;
        }

        // 1. Selected Element Banner + :hov Force Pseudo-State + Copy CSS / Reset
        var headCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleHead", ClassCard);
        arena.AppendChild(parent, headCard);

        var titleRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleTitleRow", ClassRow);
        arena.AppendChild(headCard, titleRow);

        var selTitle = CreateScopedNode(arena, ElementTag.Text, "DevToolsSelectedHeader", ClassCardTitle);
        StyleResolver.SetInlineStyle(arena, selTitle, new StyleDeclaration { FlexGrow = 1f });
        var classSuffix = selectedDto.Classes.Length > 0 ? $" .{string.Join('.', selectedDto.Classes)}" : string.Empty;
        var nameSuffix = string.IsNullOrEmpty(selectedDto.Name) ? string.Empty : $" #{selectedDto.Name}";
        arena.SetText(selTitle, Truncate($"<{selectedDto.Tag}>{classSuffix}{nameSuffix}", 40));
        arena.AppendChild(titleRow, selTitle);

        _copyCssButton = AddMiniActionButton(arena, titleRow, "DevToolsCopyCss", "Copy CSS", () =>
        {
            var res = _agent.ExecuteCommand(new DevToolsCommandDto("exportCss", NodeId: selectedDto.NodeId));
            if (res.Success && !string.IsNullOrWhiteSpace(res.ExportedCss))
            {
                _clipboard.SetText(res.ExportedCss);
                SetStatus("Copied live CSS diff to clipboard!");
            }
            else
            {
                SetStatus(res.Message ?? "No CSS changes to copy.");
            }
            _agent.Pipeline.RequestFrame();
        });

        var hovRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsHovRow", ClassRow);
        arena.AppendChild(headCard, hovRow);
        AddPseudoStateButton(arena, hovRow, selectedDto, ":hover", "hover", ElementStateFlags.Hover);
        AddPseudoStateButton(arena, hovRow, selectedDto, ":active", "active", ElementStateFlags.Active);
        AddPseudoStateButton(arena, hovRow, selectedDto, ":focus", "focus", ElementStateFlags.Focus);
        AddPseudoStateButton(arena, hovRow, selectedDto, ":disabled", "disabled", ElementStateFlags.Disabled);

        // 2. Live CSS Rule / element.style Freeform Editor Card
        var editorCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleEditor", ClassCard);
        arena.AppendChild(parent, editorCard);

        var targetHdr = CreateScopedNode(arena, ElementTag.Div, "DevToolsEditTargetRow", ClassRow);
        arena.AppendChild(editorCard, targetHdr);

        var targetLbl = CreateScopedNode(arena, ElementTag.Text, "DevToolsEditTargetLbl", ClassCardTitle);
        StyleResolver.SetInlineStyle(arena, targetLbl, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(targetLbl, _activeRuleEditTarget is { } rt
            ? Truncate($"Rule: {rt.Selector} {{ ... }}", 36)
            : "element.style { ... }");
        arena.AppendChild(targetHdr, targetLbl);

        if (_activeRuleEditTarget is not null)
        {
            AddMiniActionButton(arena, targetHdr, "DevToolsExitRuleEdit", "element.style", () =>
            {
                _activeRuleEditTarget = null;
                Refresh();
            });
        }

        _resetStyleButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsResetStyle", ClassMiniBtn);
        arena.ToggleClass(_resetStyleButton, ClassActionBtnWarn, true);
        arena.SetText(_resetStyleButton, _activeRuleEditTarget is not null ? "Reset Rule" : "Reset");
        arena.BindEvent(_resetStyleButton, EventKind.Click, () =>
        {
            if (_activeRuleEditTarget is { } rt)
            {
                ExecuteAndReport(new DevToolsCommandDto("resetRuleStyle", ScopeId: rt.ScopeId, SheetIndex: rt.SheetIndex, RuleIndex: rt.RuleIndex));
            }
            else
            {
                ExecuteAndReport(new DevToolsCommandDto("clearInlineStyle", NodeId: selectedDto.NodeId));
            }
        });
        arena.AppendChild(targetHdr, _resetStyleButton);

        // Freeform Property : Value native inputs (supports Enter commit, Up/Down numeric nudge, and batch CSS paste!)
        var kvRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsCssInputRow", ClassRow);
        arena.AppendChild(editorCard, kvRow);

        void ApplyDraftCss(bool refreshAfter)
        {
            var rawProp = (_cssPropInput?.Text ?? _cssPropDraft).Trim();
            var rawVal = (_cssValInput?.Text ?? _cssValDraft).Trim();
            _cssPropDraft = rawProp;
            _cssValDraft = rawVal;

            // Allow pasting full "padding: 12px; background: #1677ff" straight into the property input
            if (rawProp.Contains(':', StringComparison.Ordinal) && _activeRuleEditTarget is null)
            {
                ExecuteAndReport(new DevToolsCommandDto("applyCssText", NodeId: selectedDto.NodeId, CssText: rawProp), refreshAfter);
                return;
            }

            if (rawProp.Length == 0)
            {
                SetStatus("[ERR] Enter a CSS property (e.g. background, padding, width, display).");
                return;
            }

            if (_activeRuleEditTarget is { } rt)
            {
                ExecuteAndReport(new DevToolsCommandDto(
                    "setRuleStyle",
                    ScopeId: rt.ScopeId,
                    SheetIndex: rt.SheetIndex,
                    RuleIndex: rt.RuleIndex,
                    Property: rawProp,
                    Value: rawVal), refreshAfter);
            }
            else
            {
                ExecuteAndReport(new DevToolsCommandDto(
                    "setInlineStyle",
                    NodeId: selectedDto.NodeId,
                    Property: rawProp,
                    Value: rawVal), refreshAfter);
            }
        }

        _cssPropInput = CreateInlineInput(
            arena, kvRow, "DevToolsCssPropInput",
            _cssPropDraft, "property (or paste CSS)",
            flexGrow: 0.9f,
            enableNumericNudge: false,
            onTextChanged: t => _cssPropDraft = t,
            onCommit: _ => ApplyDraftCss(refreshAfter: true));

        _cssValInput = CreateInlineInput(
            arena, kvRow, "DevToolsCssValInput",
            _cssValDraft, "value (↑/↓ nudge)",
            flexGrow: 1.1f,
            enableNumericNudge: true,
            onTextChanged: t => _cssValDraft = t,
            onCommit: _ => ApplyDraftCss(refreshAfter: true),
            onNudge: _ => ApplyDraftCss(refreshAfter: false));

        _cssApplyButton = AddMiniActionButton(arena, kvRow, "DevToolsCssApplyBtn", "Apply", () => ApplyDraftCss(refreshAfter: true));
        arena.ToggleClass(_cssApplyButton, ClassToolBtnActive, true);

        // Active & Disabled inline declarations list with [✓]/[ ] checkbox toggles & click-to-edit
        if (selectedDto.InlineOverrides is { Length: > 0 } overrides)
        {
            var inlineBlock = CreateScopedNode(arena, ElementTag.Div, "DevToolsInlineDecls", ClassRuleBlock);
            arena.AppendChild(editorCard, inlineBlock);

            for (var i = 0; i < overrides.Length; i++)
            {
                var ov = overrides[i];
                var dRow = CreateScopedNode(arena, ElementTag.Div, $"DevToolsOv_{i}", ClassDeclRow);
                arena.AppendChild(inlineBlock, dRow);

                var chk = CreateScopedNode(arena, ElementTag.Button, $"DevToolsOvChk_{i}", ClassCheckBtn);
                if (!ov.Enabled) arena.ToggleClass(chk, ClassCheckBtnOff, true);
                arena.SetText(chk, ov.Enabled ? "✓" : " ");
                var propName = ov.Property;
                var nextEnabled = !ov.Enabled;
                arena.BindEvent(chk, EventKind.Click, () =>
                {
                    ExecuteAndReport(new DevToolsCommandDto("toggleInlineProperty", NodeId: selectedDto.NodeId, Property: propName, Enabled: nextEnabled));
                });
                arena.AppendChild(dRow, chk);

                if (ColorRgba.TryParse(ov.Value, out var swatchCol))
                {
                    AddTinyColorDot(arena, dRow, swatchCol);
                }

                var editBtn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsOvEdit_{i}", ClassMiniBtn);
                StyleResolver.SetInlineStyle(arena, editBtn, new InlineStyleBuilder(new StyleDeclaration())
                    .FlexGrow(1f)
                    .Background(new ColorRgba(0, 0, 0, 0))
                    .Border(0f, new ColorRgba(0, 0, 0, 0))
                    .Color(ov.Enabled ? TextPrimary : TextDim)
                    .Declaration);
                var propVal = ov.Value;
                arena.SetText(editBtn, Truncate($"{propName}: {propVal};", 38));
                arena.BindEvent(editBtn, EventKind.Click, () =>
                {
                    _activeRuleEditTarget = null;
                    _cssPropDraft = DevToolsCssEngine.NormalizePropertyName(propName);
                    _cssValDraft = propVal;
                    _cssPropInput?.SetTextSilently(_cssPropDraft);
                    _cssValInput?.SetTextSilently(_cssValDraft);
                    SetStatus($"Editing element.style -> {_cssPropDraft}: {_cssValDraft}");
                });
                arena.AppendChild(dRow, editBtn);

                var rmBtn = AddMiniActionButton(arena, dRow, $"DevToolsOvRm_{i}", "×", () =>
                {
                    ExecuteAndReport(new DevToolsCommandDto("removeInlineProperty", NodeId: selectedDto.NodeId, Property: propName));
                });
                arena.ToggleClass(rmBtn, ClassActionBtnWarn, true);
            }
        }
        else
        {
            AddTextLine(arena, editorCard, ClassMutedText, "/* No inline overrides — type property + value above */");
        }

        // Quick Visual Steppers (preserves OpacityDownButtonNode / OpacityUpButtonNode contracts!)
        var quickRow1 = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleRow1", ClassRow);
        arena.AppendChild(editorCard, quickRow1);

        _opacityDownButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsOpacityDown", ClassActionBtn);
        arena.SetText(_opacityDownButton, "-Op");
        arena.BindEvent(_opacityDownButton, EventKind.Click, () => AdjustSelectedOpacity(-0.2f));
        arena.AppendChild(quickRow1, _opacityDownButton);

        _opacityUpButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsOpacityUp", ClassActionBtn);
        arena.SetText(_opacityUpButton, "+Op");
        arena.BindEvent(_opacityUpButton, EventKind.Click, () => AdjustSelectedOpacity(+0.2f));
        arena.AppendChild(quickRow1, _opacityUpButton);

        AddStyleStepButton(arena, quickRow1, "-Rad", () => AdjustSelectedNumericStyle("borderRadius", -4f, 0f, 32f, v => v.BorderRadius));
        AddStyleStepButton(arena, quickRow1, "+Rad", () => AdjustSelectedNumericStyle("borderRadius", +4f, 0f, 32f, v => v.BorderRadius));
        AddStyleStepButton(arena, quickRow1, "-Pad", () => AdjustSelectedPadding(-4f));
        AddStyleStepButton(arena, quickRow1, "+Pad", () => AdjustSelectedPadding(+4f));

        var quickRow2 = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleRow2", ClassRow);
        arena.AppendChild(editorCard, quickRow2);

        AddStyleStepButton(arena, quickRow2, "-Font", () => AdjustSelectedNumericStyle("fontSize", -2f, 8f, 48f, v => v.FontSize));
        AddStyleStepButton(arena, quickRow2, "+Font", () => AdjustSelectedNumericStyle("fontSize", +2f, 8f, 48f, v => v.FontSize));
        AddStyleStepButton(arena, quickRow2, "Row/Col", ToggleSelectedFlexDirection);
        AddStyleStepButton(arena, quickRow2, "Flex/Grid", ToggleSelectedDisplayMode);
        AddStyleStepButton(arena, quickRow2, "Wrap", ToggleSelectedFlexWrap);

        // Quick Background & Text Color Swatches
        var bgRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsBgPaletteRow", ClassRow);
        arena.AppendChild(editorCard, bgRow);
        AddTextLine(arena, bgRow, ClassMutedText, "Bg:");
        for (var i = 0; i < StyleColorPalette.Length; i++)
        {
            var hex = StyleColorPalette[i];
            AddColorSwatchButton(arena, bgRow, $"DevToolsBg_{i}", hex, () =>
            {
                ExecuteAndReport(new DevToolsCommandDto("setInlineStyle", NodeId: selectedDto.NodeId, Property: "background", Value: hex));
            });
        }

        // 3. Matched Stylesheet Rules Cascade (Chrome F12 highest-specificity first, with checkboxes & live rule editing!)
        var rulesCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMatchedRulesCard", ClassCard);
        arena.AppendChild(parent, rulesCard);

        var rules = selectedDto.MatchedRules;
        AddTextLine(arena, rulesCard, ClassCardTitle,
            $"Matched Stylesheet Rules ({rules?.Length ?? 0}) — click rule/decl to edit globally");

        if (rules is null || rules.Length == 0)
        {
            AddTextLine(arena, rulesCard, ClassMutedText, "(No matched stylesheet rules)");
            return;
        }

        // Chrome DevTools displays highest-specificity rules at the top
        for (var rIdx = rules.Length - 1; rIdx >= 0; rIdx--)
        {
            var rule = rules[rIdx];
            var block = CreateScopedNode(arena, ElementTag.Div, $"DevToolsRule_{rIdx}", ClassRuleBlock);
            arena.AppendChild(rulesCard, block);

            var rHead = CreateScopedNode(arena, ElementTag.Div, $"DevToolsRuleHd_{rIdx}", ClassRow);
            arena.AppendChild(block, rHead);

            var selBtn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRuleSel_{rIdx}", ClassMiniBtn);
            StyleResolver.SetInlineStyle(arena, selBtn, new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Background(new ColorRgba(0, 0, 0, 0))
                .Border(0f, new ColorRgba(0, 0, 0, 0))
                .Color(rule.IsModified ? AccentAmber : new ColorRgba(229, 192, 123, 255))
                .Declaration);
            var scopeTag = rule.IsScoped ? " [scoped]" : "";
            var modTag = rule.IsModified ? " *" : "";
            arena.SetText(selBtn, Truncate($"{rule.Selector}{scopeTag}{modTag}", 34));
            var capRule = rule;
            arena.BindEvent(selBtn, EventKind.Click, () =>
            {
                _activeRuleEditTarget = new RuleEditTarget(capRule.ScopeId, capRule.SheetIndex, capRule.RuleIndex, capRule.Selector);
                SetStatus($"Editing matched rule '{capRule.Selector}' (affects all matching nodes).");
                Refresh();
            });
            arena.AppendChild(rHead, selBtn);

            if (!string.IsNullOrEmpty(rule.SourceFile))
            {
                var fileName = Path.GetFileName(rule.SourceFile);
                var loc = rule.SourceLine > 0 ? $"{fileName}:{rule.SourceLine}" : fileName;
                AddTextLine(arena, rHead, ClassMutedText, Truncate(loc, 18));
            }

            if (rule.IsModified)
            {
                var resetRuleBtn = AddMiniActionButton(arena, rHead, $"DevToolsRuleReset_{rIdx}", "↺", () =>
                {
                    ExecuteAndReport(new DevToolsCommandDto("resetRuleStyle", ScopeId: capRule.ScopeId, SheetIndex: capRule.SheetIndex, RuleIndex: capRule.RuleIndex));
                });
                arena.ToggleClass(resetRuleBtn, ClassActionBtnWarn, true);
            }

            var overriddenSet = rule.OverriddenProperties is { Length: > 0 }
                ? new HashSet<string>(rule.OverriddenProperties, StringComparer.OrdinalIgnoreCase)
                : null;

            for (var d = 0; d < rule.Declarations.Length; d++)
            {
                var rawDecl = rule.Declarations[d];
                var colon = rawDecl.IndexOf(':');
                var dk = colon > 0 ? rawDecl[..colon].Trim() : rawDecl;
                var dv = colon > 0 ? rawDecl[(colon + 1)..].Trim() : string.Empty;
                var isOverridden = overriddenSet is not null && overriddenSet.Contains(dk);

                var dRow = CreateScopedNode(arena, ElementTag.Div, $"DevToolsRuleDecl_{rIdx}_{d}", ClassDeclRow);
                arena.AppendChild(block, dRow);

                var chk = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRuleChk_{rIdx}_{d}", ClassCheckBtn);
                arena.SetText(chk, "✓");
                var capDk = dk;
                var capDv = dv;
                arena.BindEvent(chk, EventKind.Click, () =>
                {
                    ExecuteAndReport(new DevToolsCommandDto(
                        "toggleRuleProperty",
                        ScopeId: capRule.ScopeId,
                        SheetIndex: capRule.SheetIndex,
                        RuleIndex: capRule.RuleIndex,
                        Property: capDk,
                        Enabled: false));
                });
                arena.AppendChild(dRow, chk);

                if (ColorRgba.TryParse(dv, out var col))
                {
                    AddTinyColorDot(arena, dRow, col);
                }

                var dBtn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRuleEdit_{rIdx}_{d}", ClassMiniBtn);
                StyleResolver.SetInlineStyle(arena, dBtn, new InlineStyleBuilder(new StyleDeclaration())
                    .FlexGrow(1f)
                    .Background(new ColorRgba(0, 0, 0, 0))
                    .Border(0f, new ColorRgba(0, 0, 0, 0))
                    .Color(isOverridden ? TextDim : TextPrimary)
                    .Declaration);
                var suffix = isOverridden ? " (overridden)" : ";";
                arena.SetText(dBtn, Truncate($"{dk}: {dv}{suffix}", 40));
                arena.BindEvent(dBtn, EventKind.Click, () =>
                {
                    _activeRuleEditTarget = new RuleEditTarget(capRule.ScopeId, capRule.SheetIndex, capRule.RuleIndex, capRule.Selector);
                    _cssPropDraft = capDk;
                    _cssValDraft = capDv;
                    Refresh();
                });
                arena.AppendChild(dRow, dBtn);
            }

            if (rule.DisabledDeclarations is { Length: > 0 } disDecls)
            {
                for (var d = 0; d < disDecls.Length; d++)
                {
                    var dd = disDecls[d];
                    var dRow = CreateScopedNode(arena, ElementTag.Div, $"DevToolsRuleDis_{rIdx}_{d}", ClassDeclRow);
                    arena.AppendChild(block, dRow);

                    var chk = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRuleDisChk_{rIdx}_{d}", ClassCheckBtn);
                    arena.ToggleClass(chk, ClassCheckBtnOff, true);
                    arena.SetText(chk, " ");
                    var capDk = dd.Property;
                    arena.BindEvent(chk, EventKind.Click, () =>
                    {
                        ExecuteAndReport(new DevToolsCommandDto(
                            "toggleRuleProperty",
                            ScopeId: capRule.ScopeId,
                            SheetIndex: capRule.SheetIndex,
                            RuleIndex: capRule.RuleIndex,
                            Property: capDk,
                            Enabled: true));
                    });
                    arena.AppendChild(dRow, chk);

                    AddTextLine(arena, dRow, ClassOverriddenText, Truncate($"/* {dd.Property}: {dd.Value}; */", 40));
                }
            }
        }
    }

    private void BuildComputedSubTab(NodeArena arena, NodeId parent, ElementNodeDto? selectedDto)
    {
        if (selectedDto is null)
        {
            var emptyCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsComputedEmpty", ClassCard);
            arena.AppendChild(parent, emptyCard);
            AddTextLine(arena, emptyCard, ClassMutedText, "Select an element to inspect its Box Model and Computed Styles.");
            return;
        }

        var bm = selectedDto.BoxModel;
        var cs = selectedDto.ComputedStyle;

        // 1. Nested 4-Layer Interactive Chrome Box Model Diagram
        var boxCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsBoxCard", ClassCard);
        arena.AppendChild(parent, boxCard);
        AddTextLine(arena, boxCard, ClassCardTitle, "Interactive 4-Layer Box Model (click edge to edit)");

        var marginLayer = CreateBoxLayer(arena, boxCard, "BoxMargin", new ColorRgba(246, 178, 107, 36), new ColorRgba(246, 178, 107, 220));
        AddBoxLayerClickLabel(arena, marginLayer,
            FormattableString.Invariant($"margin  {bm.Margin.Top:0} {bm.Margin.Right:0} {bm.Margin.Bottom:0} {bm.Margin.Left:0}"),
            new ColorRgba(246, 178, 107, 255),
            () => LoadBoxEditor("margin", FormattableString.Invariant($"{bm.Margin.Top:0}px {bm.Margin.Right:0}px {bm.Margin.Bottom:0}px {bm.Margin.Left:0}px")));

        var borderLayer = CreateBoxLayer(arena, marginLayer, "BoxBorder", new ColorRgba(255, 229, 153, 30), new ColorRgba(255, 229, 153, 215));
        AddBoxLayerClickLabel(arena, borderLayer,
            FormattableString.Invariant($"border  {bm.Border.Top:0} {bm.Border.Right:0} {bm.Border.Bottom:0} {bm.Border.Left:0}"),
            new ColorRgba(255, 229, 153, 255),
            () => LoadBoxEditor("border-width", FormattableString.Invariant($"{bm.Border.Top:0}px")));

        var paddingLayer = CreateBoxLayer(arena, borderLayer, "BoxPadding", new ColorRgba(147, 196, 125, 34), new ColorRgba(147, 196, 125, 220));
        AddBoxLayerClickLabel(arena, paddingLayer,
            FormattableString.Invariant($"padding  {bm.Padding.Top:0} {bm.Padding.Right:0} {bm.Padding.Bottom:0} {bm.Padding.Left:0}"),
            new ColorRgba(147, 196, 125, 255),
            () => LoadBoxEditor("padding", FormattableString.Invariant($"{bm.Padding.Top:0}px {bm.Padding.Right:0}px {bm.Padding.Bottom:0}px {bm.Padding.Left:0}px")));

        var contentLayer = CreateBoxLayer(arena, paddingLayer, "BoxContent", new ColorRgba(111, 168, 220, 56), AccentBlue);
        AddBoxLayerClickLabel(arena, contentLayer,
            FormattableString.Invariant($"{bm.ContentBox.Width:0.#} × {bm.ContentBox.Height:0.#}  @ ({bm.BorderBox.X:0},{bm.BorderBox.Y:0})"),
            AccentLightBlue,
            () => LoadBoxEditor("width", FormattableString.Invariant($"{bm.BorderBox.Width:0}px")));

        // Inline Box Model quick-edit input row
        var boxEditRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsBoxEditRow", ClassRow);
        arena.AppendChild(boxCard, boxEditRow);
        AddTextLine(arena, boxEditRow, ClassPropKey, _boxPropDraft + ":");

        _boxValueInput = CreateInlineInput(
            arena, boxEditRow, "DevToolsBoxValInput",
            _boxValDraft, "e.g. 12px or 8px 16px",
            flexGrow: 1f,
            enableNumericNudge: true,
            onTextChanged: v => _boxValDraft = v,
            onCommit: v =>
            {
                _boxValDraft = v;
                ExecuteAndReport(new DevToolsCommandDto("setInlineStyle", NodeId: selectedDto.NodeId, Property: _boxPropDraft, Value: v));
            },
            onNudge: v =>
            {
                _boxValDraft = v;
                ExecuteAndReport(new DevToolsCommandDto("setInlineStyle", NodeId: selectedDto.NodeId, Property: _boxPropDraft, Value: v), refreshAfter: false);
            });

        AddMiniActionButton(arena, boxEditRow, "DevToolsBoxApplyBtn", "Set", () =>
        {
            var v = _boxValueInput?.Text ?? _boxValDraft;
            _boxValDraft = v;
            ExecuteAndReport(new DevToolsCommandDto("setInlineStyle", NodeId: selectedDto.NodeId, Property: _boxPropDraft, Value: v));
        });

        // 2. Full Computed Style Readout Table
        var compCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsComputedTable", ClassCard);
        arena.AppendChild(parent, compCard);
        AddTextLine(arena, compCard, ClassCardTitle, "Computed Styles");

        AddComputedKvRow(arena, compCard, "display / position", $"{cs.Display} / {cs.Position}" + (cs.ZIndex.HasValue ? $" (z:{cs.ZIndex.Value})" : ""));
        AddComputedKvRow(arena, compCard, "flex-direction / wrap", $"{cs.FlexDirection} / {cs.FlexWrap}");
        AddComputedKvRow(arena, compCard, "justify / align", $"{cs.JustifyContent} / {cs.AlignItems}");
        AddComputedKvRow(arena, compCard, "grow / shrink / gap", FormattableString.Invariant($"{cs.FlexGrow:0.##} / {cs.FlexShrink:0.##} / {cs.Gap:0.#}px"));
        AddComputedKvRow(arena, compCard, "overflow", $"{cs.OverflowX} / {cs.OverflowY}");
        AddComputedKvRow(arena, compCard, "background", cs.BackgroundHex, isColor: true);
        AddComputedKvRow(arena, compCard, "color", cs.TextColorHex, isColor: true);
        AddComputedKvRow(arena, compCard, "border", FormattableString.Invariant($"{cs.BorderWidth:0.#}px {cs.BorderColorHex} (r:{cs.BorderRadius:0.#}px)"));
        var fontSuffix = string.IsNullOrEmpty(cs.FontFamily) ? string.Empty : $" ({cs.FontFamily})";
        AddComputedKvRow(arena, compCard, "font", FormattableString.Invariant($"{cs.FontSize:0.#}px / {cs.FontWeight} / lh:{cs.LineHeight:0.##}{fontSuffix}"));
        AddComputedKvRow(arena, compCard, "opacity / transform", FormattableString.Invariant($"{cs.Opacity:0.##} | t({cs.TranslateX:0},{cs.TranslateY:0}) s({cs.ScaleX:0.##},{cs.ScaleY:0.##}) r({cs.RotationDeg:0}°)"));
        if (!string.IsNullOrEmpty(cs.BoxShadow))
        {
            AddComputedKvRow(arena, compCard, "box-shadow", Truncate(cs.BoxShadow, 32));
        }
    }

    private void LoadBoxEditor(string prop, string val)
    {
        _boxPropDraft = prop;
        _boxValDraft = val;
        Refresh();
    }

    private void BuildContentSubTab(NodeArena arena, NodeId parent, ElementNodeDto? selectedDto)
    {
        if (selectedDto is null)
        {
            var emptyCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsContentEmpty", ClassCard);
            arena.AppendChild(parent, emptyCard);
            AddTextLine(arena, emptyCard, ClassMutedText, "Select an element to edit its text, classes, data-* attributes, or DOM structure.");
            return;
        }

        // 1. Live Text Content & Element Name Editor
        var textCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsContentTextCard", ClassCard);
        arena.AppendChild(parent, textCard);
        AddTextLine(arena, textCard, ClassCardTitle, $"Element Content (<{selectedDto.Tag}> #{selectedDto.NodeId})");

        var textRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsTextEditRow", ClassRow);
        arena.AppendChild(textCard, textRow);
        AddTextLine(arena, textRow, ClassMutedText, "Text:");

        _textContentInput = CreateInlineInput(
            arena, textRow, "DevToolsTextInput",
            selectedDto.Text ?? string.Empty,
            "Type live element text...",
            flexGrow: 1f,
            enableNumericNudge: false,
            onCommit: val => ExecuteAndReport(new DevToolsCommandDto("setText", NodeId: selectedDto.NodeId, Text: val)));

        _textApplyButton = AddMiniActionButton(arena, textRow, "DevToolsSetTextBtn", "Set", () =>
        {
            var val = _textContentInput?.Text ?? string.Empty;
            ExecuteAndReport(new DevToolsCommandDto("setText", NodeId: selectedDto.NodeId, Text: val));
        });
        arena.ToggleClass(_textApplyButton, ClassToolBtnActive, true);

        var nameRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsNameEditRow", ClassRow);
        arena.AppendChild(textCard, nameRow);
        AddTextLine(arena, nameRow, ClassMutedText, "Name:");
        _nameInput = CreateInlineInput(
            arena, nameRow, "DevToolsNameInput",
            selectedDto.Name ?? string.Empty,
            "#debug-name",
            flexGrow: 1f,
            enableNumericNudge: false,
            onCommit: val => ExecuteAndReport(new DevToolsCommandDto("setName", NodeId: selectedDto.NodeId, Name: val)));
        AddMiniActionButton(arena, nameRow, "DevToolsSetNameBtn", "Set", () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("setName", NodeId: selectedDto.NodeId, Name: _nameInput?.Text ?? string.Empty));
        });

        // 2. CSS Classes (.cls) Live Editor
        var clsCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsClassesCard", ClassCard);
        arena.AppendChild(parent, clsCard);
        AddTextLine(arena, clsCard, ClassCardTitle, $"CSS Classes (.cls) ({selectedDto.Classes.Length}) — click chip to remove");

        if (selectedDto.Classes.Length > 0)
        {
            var chipRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsClassChips", ClassRow);
            LayoutStyleTable.Edit(arena, chipRow).FlexWrap = FlexWrap.Wrap;
            arena.AppendChild(clsCard, chipRow);

            for (var i = 0; i < selectedDto.Classes.Length; i++)
            {
                var clsName = selectedDto.Classes[i];
                var chip = CreateScopedNode(arena, ElementTag.Button, $"DevToolsClsChip_{i}", ClassChip);
                arena.SetText(chip, $".{clsName} ×");
                arena.BindEvent(chip, EventKind.Click, () =>
                {
                    ExecuteAndReport(new DevToolsCommandDto("toggleClass", NodeId: selectedDto.NodeId, ClassName: clsName, Enabled: false));
                });
                arena.AppendChild(chipRow, chip);
            }
        }

        var addClsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsAddClassRow", ClassRow);
        arena.AppendChild(clsCard, addClsRow);
        _addClassInput = CreateInlineInput(
            arena, addClsRow, "DevToolsAddClassInput",
            string.Empty, "Add class name (e.g. primary-btn)",
            flexGrow: 1f,
            enableNumericNudge: false,
            onCommit: cls =>
            {
                if (!string.IsNullOrWhiteSpace(cls))
                    ExecuteAndReport(new DevToolsCommandDto("toggleClass", NodeId: selectedDto.NodeId, ClassName: cls, Enabled: true));
            });
        AddMiniActionButton(arena, addClsRow, "DevToolsAddClassBtn", "+ Class", () =>
        {
            var cls = _addClassInput?.Text.Trim() ?? string.Empty;
            if (cls.Length > 0)
                ExecuteAndReport(new DevToolsCommandDto("toggleClass", NodeId: selectedDto.NodeId, ClassName: cls, Enabled: true));
        });

        // 3. data-* Attributes Editor
        var attrCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsAttrCard", ClassCard);
        arena.AppendChild(parent, attrCard);
        var attrs = selectedDto.Attributes;
        AddTextLine(arena, attrCard, ClassCardTitle, $"Attributes [data-*] ({attrs?.Length ?? 0})");

        if (attrs is { Length: > 0 })
        {
            var attrChips = CreateScopedNode(arena, ElementTag.Div, "DevToolsAttrChips", ClassRow);
            LayoutStyleTable.Edit(arena, attrChips).FlexWrap = FlexWrap.Wrap;
            arena.AppendChild(attrCard, attrChips);
            for (var i = 0; i < attrs.Length; i++)
            {
                var a = attrs[i];
                var chip = CreateScopedNode(arena, ElementTag.Button, $"DevToolsAttrChip_{i}", ClassChip);
                arena.SetText(chip, $"[{a.Name}=\"{Truncate(a.Value, 14)}\"] ×");
                arena.BindEvent(chip, EventKind.Click, () =>
                {
                    ExecuteAndReport(new DevToolsCommandDto("removeAttribute", NodeId: selectedDto.NodeId, AttributeName: a.Name));
                });
                arena.AppendChild(attrChips, chip);
            }
        }

        var addAttrRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsAddAttrRow", ClassRow);
        arena.AppendChild(attrCard, addAttrRow);
        _attrNameInput = CreateInlineInput(
            arena, addAttrRow, "DevToolsAttrNameInput",
            _attrNameDraft, "data-key",
            flexGrow: 0.9f,
            onTextChanged: v => _attrNameDraft = v);
        _attrValInput = CreateInlineInput(
            arena, addAttrRow, "DevToolsAttrValInput",
            _attrValDraft, "value",
            flexGrow: 1f,
            onTextChanged: v => _attrValDraft = v,
            onCommit: val =>
            {
                var k = (_attrNameInput?.Text ?? _attrNameDraft).Trim();
                if (k.Length > 0)
                    ExecuteAndReport(new DevToolsCommandDto("setAttribute", NodeId: selectedDto.NodeId, AttributeName: k, AttributeValue: val));
            });
        AddMiniActionButton(arena, addAttrRow, "DevToolsAddAttrBtn", "+ Attr", () =>
        {
            var k = (_attrNameInput?.Text ?? _attrNameDraft).Trim();
            var v = _attrValInput?.Text ?? _attrValDraft;
            if (k.Length > 0)
                ExecuteAndReport(new DevToolsCommandDto("setAttribute", NodeId: selectedDto.NodeId, AttributeName: k, AttributeValue: v));
        });

        // 4. DOM Structure Actions (Insert / Reorder / Duplicate / Hide / Delete)
        var domCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsDomActionsCard", ClassCard);
        arena.AppendChild(parent, domCard);
        AddTextLine(arena, domCard, ClassCardTitle, "Live DOM Tree Actions");

        var domRow1 = CreateScopedNode(arena, ElementTag.Div, "DevToolsDomRow1", ClassRow);
        arena.AppendChild(domCard, domRow1);
        AddStyleStepButton(arena, domRow1, "+ Child Div", () => InsertChildQuick("div", null));
        AddStyleStepButton(arena, domRow1, "+ Child Text", () => InsertChildQuick("text", "Sample Text"));
        AddStyleStepButton(arena, domRow1, "+ Child Btn", () => InsertChildQuick("button", "Action"));

        var domRow2 = CreateScopedNode(arena, ElementTag.Div, "DevToolsDomRow2", ClassRow);
        arena.AppendChild(domCard, domRow2);
        AddStyleStepButton(arena, domRow2, "Move ↑", () => ExecuteAndReport(new DevToolsCommandDto("moveNode", NodeId: selectedDto.NodeId, PositionMode: "up")));
        AddStyleStepButton(arena, domRow2, "Move ↓", () => ExecuteAndReport(new DevToolsCommandDto("moveNode", NodeId: selectedDto.NodeId, PositionMode: "down")));
        AddStyleStepButton(arena, domRow2, "Duplicate", () => ExecuteAndReport(new DevToolsCommandDto("duplicateNode", NodeId: selectedDto.NodeId)));
        AddStyleStepButton(arena, domRow2, selectedDto.IsHidden ? "Show (H)" : "Hide (H)", () => ExecuteAndReport(new DevToolsCommandDto("toggleHidden", NodeId: selectedDto.NodeId)));
        var deleteFull = CreateScopedNode(arena, ElementTag.Button, "DevToolsDeleteFullBtn", ClassActionBtn);
        arena.ToggleClass(deleteFull, ClassActionBtnWarn, true);
        arena.SetText(deleteFull, "Delete");
        arena.BindEvent(deleteFull, EventKind.Click, () => ExecuteAndReport(new DevToolsCommandDto("deleteNode", NodeId: selectedDto.NodeId)));
        arena.AppendChild(domRow2, deleteFull);
    }

    private static NodeId CreateBoxLayer(NodeArena arena, NodeId parent, string name, ColorRgba bg, ColorRgba border)
    {
        var layer = CreateScopedNode(arena, ElementTag.Div, name);
        StyleResolver.SetInlineStyle(arena, layer, new InlineStyleBuilder(new StyleDeclaration())
            .FlexColumn()
            .Padding(4f, 6f)
            .Gap(3f)
            .Background(bg)
            .Border(1f, border)
            .BorderRadius(4f)
            .Declaration);
        arena.AppendChild(parent, layer);
        return layer;
    }

    private static void AddBoxLayerClickLabel(NodeArena arena, NodeId layer, string text, ColorRgba fg, Action onClick)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, "BoxLayerLbl");
        StyleResolver.SetInlineStyle(arena, btn, new InlineStyleBuilder(new StyleDeclaration())
            .Height(16f)
            .Padding(0f, 2f)
            .Background(new ColorRgba(0, 0, 0, 0))
            .Border(0f, new ColorRgba(0, 0, 0, 0))
            .Color(fg)
            .FontSize(10f)
            .Declaration);
        arena.SetText(btn, text);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(layer, btn);
    }

    private static void AddComputedKvRow(NodeArena arena, NodeId card, string key, string value, bool isColor = false)
    {
        var row = CreateScopedNode(arena, ElementTag.Div, $"Comp_{key}", ClassRow);
        arena.AppendChild(card, row);
        var kNode = CreateScopedNode(arena, ElementTag.Text, "CompK", ClassMutedText);
        StyleResolver.SetInlineStyle(arena, kNode, new StyleDeclaration { Width = 128f });
        arena.SetText(kNode, key);
        arena.AppendChild(row, kNode);

        if (isColor && ColorRgba.TryParse(value, out var col))
        {
            AddTinyColorDot(arena, row, col);
        }

        var vNode = CreateScopedNode(arena, ElementTag.Text, "CompV", ClassMetaText);
        StyleResolver.SetInlineStyle(arena, vNode, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(vNode, value);
        arena.AppendChild(row, vNode);
    }

    private static void AddTinyColorDot(NodeArena arena, NodeId row, ColorRgba col)
    {
        var dot = CreateScopedNode(arena, ElementTag.Div, "ColorDot");
        StyleResolver.SetInlineStyle(arena, dot, new InlineStyleBuilder(new StyleDeclaration())
            .Width(12f)
            .Height(12f)
            .Background(col)
            .Border(1f, new ColorRgba(255, 255, 255, 90))
            .BorderRadius(2f)
            .Declaration);
        SetNoShrink(arena, dot);
        arena.AppendChild(row, dot);
    }

    private static void AddColorSwatchButton(NodeArena arena, NodeId row, string debugName, string hex, Action onClick)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, debugName);
        var swDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexGrow(1f)
            .Height(18f)
            .BorderRadius(4f)
            .Border(1f, new ColorRgba(255, 255, 255, 70))
            .Declaration;
        if (ColorRgba.TryParse(hex, out var col)) swDecl.Background = col;
        StyleResolver.SetInlineStyle(arena, btn, swDecl);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(row, btn);
    }

    private void AddPseudoStateButton(NodeArena arena, NodeId row, ElementNodeDto dto, string label, string stateName, ElementStateFlags flag)
    {
        var isOn = _arena is not null && _arena.IsAlive(new NodeId(dto.NodeId)) && (_arena.GetState(new NodeId(dto.NodeId)) & flag) != 0;
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsHov_{stateName}", ClassActionBtn);
        if (isOn) arena.ToggleClass(btn, ClassActionBtnActive, true);
        arena.SetText(btn, label);
        var targetId = dto.NodeId;
        arena.BindEvent(btn, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("toggleState", NodeId: targetId, StateName: stateName));
        });
        arena.AppendChild(row, btn);
    }

    private static void AddStyleStepButton(NodeArena arena, NodeId row, string label, Action onClick)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsStyle_{label}", ClassActionBtn);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(row, btn);
    }

    private void AdjustSelectedOpacity(float delta)
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var current = _arena.GetVisualStyle(sel).Opacity;
        var next = Math.Clamp(MathF.Round((current + delta) * 100f) / 100f, 0.2f, 1f);
        ExecuteAndReport(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: "opacity",
            Value: next.ToString("0.00", CultureInfo.InvariantCulture)));
    }

    private void AdjustSelectedNumericStyle(string property, float delta, float min, float max, Func<NodeVisualStyle, float> reader)
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var current = reader(_arena.GetVisualStyle(sel));
        var next = Math.Clamp(MathF.Round(current + delta), min, max);
        ExecuteAndReport(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: property,
            Value: FormattableString.Invariant($"{next:0}px")));
    }

    private void AdjustSelectedPadding(float delta)
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var current = _arena.GetBoxModel(sel).Padding.Top;
        var next = Math.Clamp(MathF.Round(current + delta), 0f, 48f);
        ExecuteAndReport(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: "padding",
            Value: FormattableString.Invariant($"{next:0}px")));
    }

    private void ToggleSelectedFlexDirection()
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var isRow = _arena.GetLayoutSpec(sel).IsFlexRow;
        ExecuteAndReport(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: "flexDirection",
            Value: isRow ? "column" : "row"));
    }

    private void ToggleSelectedDisplayMode()
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var cur = LayoutStyleTable.GetStyle(_arena, sel).Display;
        var next = cur == LayoutDisplayMode.Grid ? "flex" : "grid";
        ExecuteAndReport(new DevToolsCommandDto("setInlineStyle", NodeId: sel.RawValue, Property: "display", Value: next));
    }

    private void ToggleSelectedFlexWrap()
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var cur = LayoutStyleTable.GetStyle(_arena, sel).FlexWrap;
        var next = cur == FlexWrap.Wrap ? "nowrap" : "wrap";
        ExecuteAndReport(new DevToolsCommandDto("setInlineStyle", NodeId: sel.RawValue, Property: "flex-wrap", Value: next));
    }

    // ─── Tokens, Perf, Memory Tabs ──────────────────────────────────────────────────────

    private void BuildTokensTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var t = snapshot.Theme;

        var metaCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeMeta", ClassCard);
        arena.AppendChild(parent, metaCard);

        AddTextLine(arena, metaCard, ClassCardTitle, FormattableString.Invariant($"Theme Hash: 0x{t.ThemeHash:X8}"));
        AddTextLine(arena, metaCard, ClassMetaText,
            $"Algorithms: {(t.Algorithms.Length > 0 ? string.Join(" + ", t.Algorithms) : "Default")}");
        AddTextLine(arena, metaCard, ClassMutedText,
            FormattableString.Invariant($"Radius: {t.BorderRadius:F0}px | ControlH: {t.ControlHeight:F0}px | PadMD: {t.PaddingMD:F0}px"));

        var switchCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeSwitch", ClassCard);
        arena.AppendChild(parent, switchCard);
        AddTextLine(arena, switchCard, ClassCardTitle, "Live Theme Presets & Motion");

        var btnRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeBtnRow", ClassRow);
        arena.AppendChild(switchCard, btnRow);

        _themeLightButton = CreateThemePresetButton(arena, "Light", "light", !t.IsDark && !t.IsCompact);
        _themeDarkButton = CreateThemePresetButton(arena, "Dark", "dark", t.IsDark && !t.IsCompact);
        _themeCompactButton = CreateThemePresetButton(arena, "Compact", "compact", t.IsCompact);
        var motionBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsMotionToggle", ClassActionBtn);
        if (t.Motion) arena.ToggleClass(motionBtn, ClassActionBtnActive, true);
        arena.SetText(motionBtn, t.Motion ? "Motion:ON" : "Motion:OFF");
        arena.BindEvent(motionBtn, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("updateTheme", Motion: !t.Motion));
        });

        arena.AppendChild(btnRow, _themeLightButton);
        arena.AppendChild(btnRow, _themeDarkButton);
        arena.AppendChild(btnRow, _themeCompactButton);
        arena.AppendChild(btnRow, motionBtn);

        var brandRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsBrandRow", ClassRow);
        arena.AppendChild(switchCard, brandRow);
        AddTextLine(arena, brandRow, ClassMutedText, "Primary:");

        for (var i = 0; i < BrandColorPalette.Length; i++)
        {
            var hex = BrandColorPalette[i];
            var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsPrimary_{i}");
            var decl = new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Height(22f)
                .BorderRadius(4f)
                .Border(string.Equals(t.ColorPrimary, hex, StringComparison.OrdinalIgnoreCase) ? 2f : 1f, ColorRgba.FromHex("#FFFFFF"))
                .Declaration;
            if (ColorRgba.TryParse(hex, out var col)) decl.Background = col;
            StyleResolver.SetInlineStyle(arena, btn, decl);
            arena.BindEvent(btn, EventKind.Click, () =>
            {
                ExecuteAndReport(new DevToolsCommandDto("updateTheme", PrimaryHex: hex));
            });
            arena.AppendChild(brandRow, btn);
        }

        var swatchCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsSwatchCard", ClassCard);
        arena.AppendChild(parent, swatchCard);
        AddTextLine(arena, swatchCard, ClassCardTitle, "Resolved Design Token Swatches");

        AddTokenSwatch(arena, swatchCard, "ColorPrimary", t.ColorPrimary);
        AddTokenSwatch(arena, swatchCard, "ColorBgContainer", t.ColorBgContainer);
        AddTokenSwatch(arena, swatchCard, "ColorBgLayout", t.ColorBgLayout);
        AddTokenSwatch(arena, swatchCard, "ColorText", t.ColorText);
        AddTokenSwatch(arena, swatchCard, "ColorBorder", t.ColorBorder);
    }

    private NodeId CreateThemePresetButton(NodeArena arena, string label, string preset, bool isActive)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsTheme_{preset}", ClassActionBtn);
        if (isActive) arena.ToggleClass(btn, ClassActionBtnActive, true);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("updateTheme", Preset: preset));
        });
        return btn;
    }

    private static void AddTokenSwatch(NodeArena arena, NodeId card, string tokenName, string hex)
    {
        var row = CreateScopedNode(arena, ElementTag.Div, $"Swatch_{tokenName}", ClassSwatchRow);
        arena.AppendChild(card, row);

        var chip = CreateScopedNode(arena, ElementTag.Div, $"Chip_{tokenName}");
        var decl = new StyleDeclaration();
        var builder = new InlineStyleBuilder(decl)
            .Width(18f)
            .Height(18f)
            .BorderRadius(4f)
            .Border(1f, new ColorRgba(120, 134, 158, 255));
        if (ColorRgba.TryParse(hex, out var color)) builder.Background(color);
        StyleResolver.SetInlineStyle(arena, chip, decl);
        arena.AppendChild(row, chip);

        var nameText = CreateScopedNode(arena, ElementTag.Text, $"SwatchName_{tokenName}", ClassMetaText);
        StyleResolver.SetInlineStyle(arena, nameText, new StyleDeclaration { FlexGrow = 1f });
        arena.SetText(nameText, tokenName);
        arena.AppendChild(row, nameText);

        AddTextLine(arena, row, ClassMutedText, hex);
    }

    private static void BuildPerfTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var latest = snapshot.RecentFrames.Length > 0
            ? snapshot.RecentFrames[^1]
            : new FrameTelemetryDto(0, 0, 0, 0, 0, 0, 0, 0, snapshot.Memory.ArenaActiveNodes, 0, 0, 0);

        var topCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfSummary", ClassCard);
        arena.AppendChild(parent, topCard);

        var budgetTag = latest.TotalFrameMs <= 8.33 ? "120fps OK" : (latest.TotalFrameMs <= 16.67 ? "60fps OK" : "OVER 16.7ms");
        AddTextLine(arena, topCard, ClassCardTitle,
            FormattableString.Invariant($"FPS: {snapshot.AverageFps:F1} | #{latest.FrameNumber}: {latest.TotalFrameMs:F2} ms [{budgetTag}]"));
        AddTextLine(arena, topCard, ClassMetaText,
            FormattableString.Invariant($"Nodes: {latest.ActiveNodes} | LaidOut: {latest.NodesLaidOut} | DrawCmds: {latest.DrawCommands} | Alloc: {latest.ManagedAllocatedBytesDelta} B"));
        AddTextLine(arena, topCard, ClassMutedText,
            FormattableString.Invariant(
                $"RepaintBoundary: {snapshot.Memory.RepaintBoundaryHitRate * 100.0:F1}% ({snapshot.Memory.RepaintBoundaryCacheHits}H/{snapshot.Memory.RepaintBoundaryCacheMisses}M, {snapshot.Memory.RepaintBoundaryCount} layers)"));

        var timelineCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfTimeline", ClassCard);
        arena.AppendChild(parent, timelineCard);

        var recent = snapshot.RecentFrames;
        var count = Math.Min(recent.Length, 24);
        AddTextLine(arena, timelineCard, ClassCardTitle, FormattableString.Invariant($"Recent Frame Timeline ({count} frames | green <=8.3ms, amber <=16.7ms)"));

        var barsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfBars");
        var barsDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(42f)
            .Gap(2f)
            .Padding(4f)
            .Background(TreeBg)
            .BorderRadius(4f)
            .Declaration;
        barsDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, barsRow, barsDecl);
        arena.AppendChild(timelineCard, barsRow);

        if (count > 0)
        {
            var start = recent.Length - count;
            var maxMs = 16.7;
            for (var i = start; i < recent.Length; i++)
            {
                if (recent[i].TotalFrameMs > maxMs) maxMs = recent[i].TotalFrameMs;
            }
            var barW = MathF.Max(6f, (BarTrackWidth - 16f - (count - 1) * 2f) / Math.Max(count, 1));
            for (var i = start; i < recent.Length; i++)
            {
                var ms = recent[i].TotalFrameMs;
                var h = Math.Clamp((float)(ms / maxMs * 32.0), 4f, 32f);
                var col = ms <= 8.33 ? AccentGreen : (ms <= 16.67 ? AccentAmber : AccentRed);
                var bar = CreateScopedNode(arena, ElementTag.Div, "PerfFrameBar");
                StyleResolver.SetInlineStyle(arena, bar, new InlineStyleBuilder(new StyleDeclaration())
                    .Width(barW)
                    .Height(h)
                    .Background(col)
                    .BorderRadius(2f)
                    .Declaration);
                arena.AppendChild(barsRow, bar);
            }
        }

        var stagesCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfStages", ClassCard);
        arena.AppendChild(parent, stagesCard);
        AddTextLine(arena, stagesCard, ClassCardTitle, "6-Stage Frame Pipeline Breakdown");

        var stageSum = Math.Max(0.0001,
            latest.InputMs + latest.ReactiveFlushMs + latest.StyleMs + latest.LayoutMs + latest.PaintRecordMs + latest.GpuSubmitMs);

        var stackedTrack = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfStackedTrack");
        StyleResolver.SetInlineStyle(arena, stackedTrack, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(14f)
            .Background(TreeBg)
            .BorderRadius(4f)
            .Declaration);
        arena.AppendChild(stagesCard, stackedTrack);

        AddStackedSegment(arena, stackedTrack, latest.InputMs / stageSum, StageInputColor);
        AddStackedSegment(arena, stackedTrack, latest.ReactiveFlushMs / stageSum, StageReactiveColor);
        AddStackedSegment(arena, stackedTrack, latest.StyleMs / stageSum, StageStyleColor);
        AddStackedSegment(arena, stackedTrack, latest.LayoutMs / stageSum, StageLayoutColor);
        AddStackedSegment(arena, stackedTrack, latest.PaintRecordMs / stageSum, StagePaintColor);
        AddStackedSegment(arena, stackedTrack, latest.GpuSubmitMs / stageSum, StageGpuColor);

        AddStageRow(arena, stagesCard, "Input", latest.InputMs, stageSum, StageInputColor);
        AddStageRow(arena, stagesCard, "Reactive", latest.ReactiveFlushMs, stageSum, StageReactiveColor);
        AddStageRow(arena, stagesCard, "Style", latest.StyleMs, stageSum, StageStyleColor);
        AddStageRow(arena, stagesCard, "Layout", latest.LayoutMs, stageSum, StageLayoutColor);
        AddStageRow(arena, stagesCard, "Paint", latest.PaintRecordMs, stageSum, StagePaintColor);
        AddStageRow(arena, stagesCard, "GPU", latest.GpuSubmitMs, stageSum, StageGpuColor);
    }

    private static void AddStackedSegment(NodeArena arena, NodeId track, double ratio, ColorRgba color)
    {
        var w = (float)Math.Clamp(ratio * BarTrackWidth, 3.0, BarTrackWidth);
        var seg = CreateScopedNode(arena, ElementTag.Div, "PerfStackedSeg");
        StyleResolver.SetInlineStyle(arena, seg, new InlineStyleBuilder(new StyleDeclaration())
            .Width(w)
            .Height(14f)
            .Background(color)
            .Declaration);
        arena.AppendChild(track, seg);
    }

    private static void AddStageRow(NodeArena arena, NodeId card, string name, double ms, double totalMs, ColorRgba color)
    {
        var ratio = Math.Clamp(ms / totalMs, 0.0, 1.0);
        var row = CreateScopedNode(arena, ElementTag.Div, $"PerfStage_{name}");
        StyleResolver.SetInlineStyle(arena, row, new InlineStyleBuilder(new StyleDeclaration()).FlexColumn().Gap(2f).Declaration);
        arena.AppendChild(card, row);

        AddTextLine(arena, row, ClassMutedText, FormattableString.Invariant($"{name,-9} {ms,6:F3} ms  ({ratio * 100.0,4:F0}%)"));

        var track = CreateScopedNode(arena, ElementTag.Div, $"PerfStageTrack_{name}");
        StyleResolver.SetInlineStyle(arena, track, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow().Height(6f).Background(new ColorRgba(29, 36, 50, 255)).BorderRadius(3f).Declaration);
        arena.AppendChild(row, track);

        var fill = CreateScopedNode(arena, ElementTag.Div, $"PerfStageFill_{name}");
        var fillWidth = (float)Math.Clamp(ratio * BarTrackWidth, 4.0, BarTrackWidth);
        StyleResolver.SetInlineStyle(arena, fill, new InlineStyleBuilder(new StyleDeclaration())
            .Width(fillWidth).Height(6f).Background(color).BorderRadius(3f).Declaration);
        arena.AppendChild(track, fill);
    }

    private void BuildMemoryTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var m = snapshot.Memory;

        var actionCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemActions", ClassCard);
        arena.AppendChild(parent, actionCard);

        var btnRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemBtnRow", ClassRow);
        arena.AppendChild(actionCard, btnRow);

        _forceGcButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsForceGcBtn", ClassActionBtn);
        arena.SetText(_forceGcButton, "Force GC");
        arena.BindEvent(_forceGcButton, EventKind.Click, () => ExecuteAndReport(new DevToolsCommandDto("forceGc")));
        arena.AppendChild(btnRow, _forceGcButton);

        _takeMemorySnapshotButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsSnapMemBtn", ClassActionBtn);
        if (_baselineMemorySnapshot is not null) arena.ToggleClass(_takeMemorySnapshotButton, ClassActionBtnActive, true);
        arena.SetText(_takeMemorySnapshotButton, "Take Snapshot");
        arena.BindEvent(_takeMemorySnapshotButton, EventKind.Click, () =>
        {
            _baselineMemorySnapshot = m;
            Refresh();
        });
        arena.AppendChild(btnRow, _takeMemorySnapshotButton);

        var clearSnapBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsClearSnapBtn", ClassActionBtn);
        arena.SetText(clearSnapBtn, "Clear Diff");
        arena.BindEvent(clearSnapBtn, EventKind.Click, () =>
        {
            _baselineMemorySnapshot = null;
            Refresh();
        });
        arena.AppendChild(btnRow, clearSnapBtn);

        if (_baselineMemorySnapshot is { } b)
        {
            var dHeapKb = (m.ManagedHeapBytes - b.ManagedHeapBytes) / 1024.0;
            var dNodes = m.ArenaActiveNodes - b.ArenaActiveNodes;
            var dEffects = m.ActiveReactiveEffects - b.ActiveReactiveEffects;
            var dTexKb = (m.GpuTextureMemoryBytes - b.GpuTextureMemoryBytes) / 1024.0;
            AddTextLine(arena, actionCard, ClassMetaText,
                FormattableString.Invariant($"Δ Diff: Heap {dHeapKb:+0.0;-0.0;0.0} KB | Nodes {dNodes:+0;-0;0} | Effects {dEffects:+0;-0;0} | Tex {dTexKb:+0.0;-0.0;0.0} KB"));
        }

        var gcCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemGc", ClassCard);
        arena.AppendChild(parent, gcCard);
        AddTextLine(arena, gcCard, ClassCardTitle, "Process Working Set & Managed GC");
        AddTextLine(arena, gcCard, ClassMetaText,
            FormattableString.Invariant($"Heap: {m.ManagedHeapBytes / 1024.0:F1} KB | WorkingSet: {m.ProcessWorkingSetBytes / (1024.0 * 1024.0):F1} MB | Load: {m.GcMemoryLoadPercent}%"));
        AddTextLine(arena, gcCard, ClassMutedText,
            FormattableString.Invariant($"GC Gen0:{m.Gen0Collections}  Gen1:{m.Gen1Collections}  Gen2:{m.Gen2Collections} | TotalAlloc: {m.TotalAllocatedBytes / 1024.0:F0} KB"));

        var arenaCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemArena", ClassCard);
        arena.AppendChild(parent, arenaCard);
        AddTextLine(arena, arenaCard, ClassCardTitle, "Arena, StyleCache & GPU Resources");
        var arenaRatio = m.ArenaCapacity > 0 ? (double)m.ArenaActiveNodes / m.ArenaCapacity : 0.0;
        AddProgressBarRow(arena, arenaCard,
            FormattableString.Invariant($"Arena: {m.ArenaActiveNodes}/{m.ArenaCapacity} ({arenaRatio * 100.0:F0}%)"),
            arenaRatio, AccentGreen);

        var texRatio = m.GpuTextureCacheMaxBytes > 0 ? (double)m.GpuTextureMemoryBytes / m.GpuTextureCacheMaxBytes : 0.0;
        AddTextLine(arena, arenaCard, ClassMetaText,
            FormattableString.Invariant($"GPU: {m.GpuBackendName} | Tex: {m.GpuCachedTextures} ({m.GpuTextureMemoryBytes / 1024.0:F1} KB, {texRatio * 100.0:F1}%)"));
        AddTextLine(arena, arenaCard, ClassMutedText,
            FormattableString.Invariant($"StyleCache: {m.CachedStyleSheets} ({m.StyleCacheHits}H/{m.StyleCacheMisses}M) | Effects: {m.ActiveReactiveEffects} | DLs: {m.GpuCachedDisplayLists}"));

        var trendCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemTrend", ClassCard);
        arena.AppendChild(parent, trendCard);
        var trend = snapshot.MemoryTrend ?? [];
        AddTextLine(arena, trendCard, ClassMutedText, FormattableString.Invariant($"Managed Heap Trend ({trend.Length} samples)"));

        var barsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemTrendBars");
        var barsDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow().Height(40f).Gap(2f).Padding(4f).Background(TreeBg).BorderRadius(4f).Declaration;
        barsDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, barsRow, barsDecl);
        arena.AppendChild(trendCard, barsRow);

        var count = Math.Min(trend.Length, 28);
        if (count > 0)
        {
            var start = trend.Length - count;
            long maxHeap = 1;
            for (var i = start; i < trend.Length; i++)
            {
                if (trend[i].ManagedHeapBytes > maxHeap) maxHeap = trend[i].ManagedHeapBytes;
            }
            var barWidth = MathF.Max(6f, (BarTrackWidth - 16f - (count - 1) * 2f) / Math.Max(count, 1));
            for (var i = start; i < trend.Length; i++)
            {
                var h = Math.Clamp((float)((double)trend[i].ManagedHeapBytes / maxHeap * 30.0), 4f, 30f);
                var bar = CreateScopedNode(arena, ElementTag.Div, "MemTrendBar");
                StyleResolver.SetInlineStyle(arena, bar, new InlineStyleBuilder(new StyleDeclaration())
                    .Width(barWidth).Height(h).Background(AccentBlue).BorderRadius(2f).Declaration);
                arena.AppendChild(barsRow, bar);
            }
        }
    }

    private static void AddProgressBarRow(NodeArena arena, NodeId card, string labelText, double ratio, ColorRgba color)
    {
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        var row = CreateScopedNode(arena, ElementTag.Div, "DevToolsProgressRow");
        StyleResolver.SetInlineStyle(arena, row, new InlineStyleBuilder(new StyleDeclaration()).FlexColumn().Gap(2f).Declaration);
        arena.AppendChild(card, row);

        AddTextLine(arena, row, ClassMutedText, labelText);

        var track = CreateScopedNode(arena, ElementTag.Div, "DevToolsProgressTrack");
        StyleResolver.SetInlineStyle(arena, track, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow().Height(6f).Background(new ColorRgba(29, 36, 50, 255)).BorderRadius(3f).Declaration);
        arena.AppendChild(row, track);

        var fill = CreateScopedNode(arena, ElementTag.Div, "DevToolsProgressFill");
        var fillWidth = (float)Math.Clamp(clamped * BarTrackWidth, 4.0, BarTrackWidth);
        StyleResolver.SetInlineStyle(arena, fill, new InlineStyleBuilder(new StyleDeclaration())
            .Width(fillWidth).Height(6f).Background(color).BorderRadius(3f).Declaration);
        arena.AppendChild(track, fill);
    }
}
