using System.Globalization;
using System.Text;
using System.Text.Json;
using WowUI.Compiler.Core;
using WowUI.LanguageServer;
using Xunit;

namespace WowUI.Tests;

public sealed class LanguageServerInteropTests
{
    private static string VirtualUri(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(
            Path.GetTempPath(),
            "wowui-lsp-interop-virtual",
            relativePath.Replace('/', Path.DirectorySeparatorChar)));
        return new Uri(full).AbsoluteUri;
    }

    private static bool SameUri(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return false;
        }
        return string.Equals(
            Uri.UnescapeDataString(a),
            Uri.UnescapeDataString(b),
            StringComparison.OrdinalIgnoreCase);
    }

    private static LspPosition FindPosition(string text, string needle, int charOffset = 0)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var idx = normalized.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"Needle '{needle}' not found in test fixture.");
        var target = idx + charOffset;
        var line = 0;
        var lineStart = 0;
        for (var i = 0; i < target; i++)
        {
            if (normalized[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        return new LspPosition(line, target - lineStart);
    }

    private static int ComparePosition(LspPosition a, LspPosition b)
        => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Character.CompareTo(b.Character);

    private static void AssertSymbolRangeInvariant(IReadOnlyList<LspDocumentSymbol> symbols)
    {
        foreach (var sym in symbols)
        {
            Assert.True(
                ComparePosition(sym.Range.Start, sym.SelectionRange.Start) <= 0,
                $"Symbol '{sym.Name}' SelectionRange.Start ({sym.SelectionRange.Start}) precedes Range.Start ({sym.Range.Start}).");
            Assert.True(
                ComparePosition(sym.SelectionRange.End, sym.Range.End) <= 0,
                $"Symbol '{sym.Name}' SelectionRange.End ({sym.SelectionRange.End}) exceeds Range.End ({sym.Range.End}).");
            if (sym.Children is not null)
            {
                AssertSymbolRangeInvariant(sym.Children);
            }
        }
    }

    private static List<(int Line, int Character, string Text, string Type)> DecodeSemanticTokens(
        string source,
        LspSemanticTokensResult result)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var data = result.Data;
        Assert.Equal(0, data.Length % 5);

        var decoded = new List<(int, int, string, string)>(data.Length / 5);
        var line = 0;
        var col = 0;
        var lastLine = -1;
        var lastEnd = -1;

        for (var i = 0; i < data.Length; i += 5)
        {
            var deltaLine = data[i];
            var deltaStart = data[i + 1];
            var length = data[i + 2];
            var typeIdx = data[i + 3];

            Assert.True(deltaLine >= 0, $"Negative deltaLine at token {i / 5}.");
            Assert.True(deltaStart >= 0, $"Negative deltaStart at token {i / 5}.");
            Assert.True(length > 0, $"Non-positive token length at token {i / 5}.");
            Assert.InRange(typeIdx, 0, WowUiSemanticTokensProvider.TokenTypes.Count - 1);

            line += deltaLine;
            col = deltaLine == 0 ? col + deltaStart : deltaStart;

            Assert.True(line < lines.Length, $"Semantic token line {line} out of bounds ({lines.Length}).");
            Assert.True(
                col + length <= lines[line].Length,
                $"Semantic token ({line}:{col}+{length}) exceeds line length {lines[line].Length}.");
            if (line == lastLine)
            {
                Assert.True(col >= lastEnd, $"Overlapping semantic tokens on line {line}: {col} < {lastEnd}.");
            }

            lastLine = line;
            lastEnd = col + length;
            decoded.Add((line, col, lines[line].Substring(col, length), WowUiSemanticTokensProvider.TokenTypes[typeIdx]));
        }

        return decoded;
    }

    // =========================================================================
    // 1. C+D @component IntelliSense (Completions, Hover, Definition, Outline, Semantic Tokens)
    // =========================================================================

    [Fact]
    public void CdComponent_CompletionsHoverDefinitionOutlineAndSemanticTokens_WorkAcrossCodeBehindAndImports()
    {
        var lsp = new WowUiLanguageService();

        var fieldsCssUri = VirtualUri("cd/styles/fields.css");
        var indexLessUri = VirtualUri("cd/pages/owner/index.less");
        var pageShellUri = VirtualUri("cd/pages/owner/components/PageShell.wowui");
        var codeBehindUri = VirtualUri("cd/pages/owner/index.wowui.cs");
        var ownerPageUri = VirtualUri("cd/pages/owner/index.wowui");

        const string fieldsCss = """
            .note {
                height: 40px;
                border-radius: 6px;
            }
            """;

        const string indexLess = """
            @pad: {token.PaddingSM};
            .note {
                padding: @pad;
                color: {token.ColorText};
                background: {token.ColorBgContainer};
            }
            """;

        const string pageShellSrc = """
            @namespace Market.Pages.Owner.Components;

            @component PageShell(string Title) {
                return (
                    <div class="page">
                        <div class="toolbar">
                            <text>{Title}</text>
                            <slot name="extra" />
                        </div>
                        <slot />
                    </div>
                );
            }
            """;

        const string codeBehindSrc = """
            using System.Threading.Tasks;
            using WowUI.Reactive;

            namespace Market.Pages.Owner;

            public partial class OwnerPage
            {
                private readonly Signal<string> Txt = new("");
                private readonly Signal<bool> Saving = new(false);

                private Task SaveTxtAsync()
                {
                    return Task.CompletedTask;
                }
            }
            """;

        const string ownerPageSrc = """
            @namespace Market.Pages.Owner;
            @import "./components/PageShell.wowui";
            @import "../../styles/fields.css";
            @import "./index.less";

            @component OwnerPage(string Heading) {
                private int _draftVersion = 1;

                private void TouchDraft()
                {
                    var ct = UnmountToken;
                    _draftVersion++;
                }

                return (
                    <PageShell Title={Heading}>
                        <button slot="extra" onClick={SaveTxtAsync} state:disabled={Saving.Value}>
                            {Heading}
                        </button>
                        <input class="note" bind:value={Txt.Value} />
                    </PageShell>
                );
            }

            <style scoped lang="css" token="AliasToken">
            .note { border-radius: {token.BorderRadiusLG}; }
            </style>
            """;

        lsp.OpenDocument(fieldsCssUri, fieldsCss, version: 1);
        lsp.OpenDocument(indexLessUri, indexLess, version: 1);
        Assert.Empty(lsp.OpenDocument(pageShellUri, pageShellSrc, version: 1));
        Assert.Empty(lsp.OpenDocument(codeBehindUri, codeBehindSrc, version: 1));

        var ownerDiags = lsp.OpenDocument(ownerPageUri, ownerPageSrc, version: 1);
        Assert.DoesNotContain(ownerDiags, d => d.Severity == 1);

        // 1a. Top-level '@' directive completion offers @component
        var directiveProbeUri = VirtualUri("cd/pages/owner/DirectiveProbe.wowui");
        lsp.OpenDocument(directiveProbeUri, "@namespace Market.Pages.Owner;\n@\n", version: 1);
        var topDirectives = lsp.GetCompletions(directiveProbeUri, new LspPosition(1, 1));
        Assert.Contains(topDirectives, c => c.Label == "@component");
        Assert.Contains(topDirectives, c => c.Label == "@import");
        Assert.Contains(topDirectives, c => c.Label == "@using");
        Assert.DoesNotContain(topDirectives, c => c.Label == "@if");

        // 1b. Relative path completion inside quoted `@import "./..."`
        var importPathPos = FindPosition(ownerPageSrc, "@import \"./components/PageShell.wowui\";", "@import \"./".Length);
        var importPathItems = lsp.GetCompletions(ownerPageUri, importPathPos);
        Assert.Contains(importPathItems, c => c.Label == "./components/PageShell.wowui");
        Assert.Contains(importPathItems, c => c.Label == "./index.less");
        Assert.Contains(importPathItems, c => c.Label == "../../styles/fields.css");

        // 1c. `state:*` attribute completions inside native element tag
        var btnAttrPos = FindPosition(ownerPageSrc, "<button slot=\"extra\"", "<button ".Length);
        var btnAttrItems = lsp.GetCompletions(ownerPageUri, btnAttrPos);
        Assert.Contains(btnAttrItems, c => c.Label == "state:disabled");
        Assert.Contains(btnAttrItems, c => c.Label == "state:checked");
        Assert.Contains(btnAttrItems, c => c.Label == "state:loading");

        // 1d. `slot="..."` completion offers parent PageShell's named slot "extra"
        var slotValPos = FindPosition(ownerPageSrc, "slot=\"extra\"", "slot=\"".Length);
        var slotValItems = lsp.GetCompletions(ownerPageUri, slotValPos);
        Assert.Contains(slotValItems, c => c.Label == "extra");

        // 1e. Hover & Go-to-Definition for quoted @import targets, <PageShell>, Title, and .wowui.cs members
        var importShellPos = FindPosition(ownerPageSrc, "./components/PageShell.wowui", 5);
        var hoverImportShell = lsp.GetHover(ownerPageUri, importShellPos);
        Assert.NotNull(hoverImportShell);
        Assert.Contains("PageShell", hoverImportShell!.Contents, StringComparison.Ordinal);
        Assert.Contains("Title", hoverImportShell.Contents, StringComparison.Ordinal);
        var defImportShell = lsp.GetDefinition(ownerPageUri, importShellPos);
        Assert.NotNull(defImportShell);
        Assert.True(SameUri(defImportShell!.Uri, pageShellUri));

        var importLessPos = FindPosition(ownerPageSrc, "./index.less", 3);
        var hoverImportLess = lsp.GetHover(ownerPageUri, importLessPos);
        Assert.NotNull(hoverImportLess);
        Assert.Contains("index.less", hoverImportLess!.Contents, StringComparison.Ordinal);
        Assert.Contains("less", hoverImportLess.Contents, StringComparison.OrdinalIgnoreCase);
        var defImportLess = lsp.GetDefinition(ownerPageUri, importLessPos);
        Assert.NotNull(defImportLess);
        Assert.True(SameUri(defImportLess!.Uri, indexLessUri));

        var shellTagPos = FindPosition(ownerPageSrc, "<PageShell", 3);
        var hoverShell = lsp.GetHover(ownerPageUri, shellTagPos);
        Assert.NotNull(hoverShell);
        Assert.Contains("Market.Pages.Owner.Components.PageShell", hoverShell!.Contents, StringComparison.Ordinal);
        Assert.Contains("extra", hoverShell.Contents, StringComparison.Ordinal);
        var defShell = lsp.GetDefinition(ownerPageUri, shellTagPos);
        Assert.NotNull(defShell);
        Assert.True(SameUri(defShell!.Uri, pageShellUri));

        var titleAttrPos = FindPosition(ownerPageSrc, "Title={Heading}", 2);
        var hoverTitle = lsp.GetHover(ownerPageUri, titleAttrPos);
        Assert.NotNull(hoverTitle);
        Assert.Contains("Title", hoverTitle!.Contents, StringComparison.Ordinal);
        Assert.Contains("string", hoverTitle.Contents, StringComparison.Ordinal);
        var defTitle = lsp.GetDefinition(ownerPageUri, titleAttrPos);
        Assert.NotNull(defTitle);
        Assert.True(SameUri(defTitle!.Uri, pageShellUri));
        Assert.Equal(FindPosition(pageShellSrc, "string Title").Line, defTitle.Range.Start.Line);

        var txtPos = FindPosition(ownerPageSrc, "bind:value={Txt.Value}", "bind:value={".Length + 1);
        var hoverTxt = lsp.GetHover(ownerPageUri, txtPos);
        Assert.NotNull(hoverTxt);
        Assert.Contains("Txt", hoverTxt!.Contents, StringComparison.Ordinal);
        var defTxt = lsp.GetDefinition(ownerPageUri, txtPos);
        Assert.NotNull(defTxt);
        Assert.True(SameUri(defTxt!.Uri, codeBehindUri));
        Assert.Equal(FindPosition(codeBehindSrc, "Signal<string> Txt").Line, defTxt.Range.Start.Line);

        var savingPos = FindPosition(ownerPageSrc, "state:disabled={Saving.Value}", "state:disabled={".Length + 2);
        var hoverSaving = lsp.GetHover(ownerPageUri, savingPos);
        Assert.NotNull(hoverSaving);
        Assert.Contains("Saving", hoverSaving!.Contents, StringComparison.Ordinal);
        var defSaving = lsp.GetDefinition(ownerPageUri, savingPos);
        Assert.NotNull(defSaving);
        Assert.True(SameUri(defSaving!.Uri, codeBehindUri));
        Assert.Equal(FindPosition(codeBehindSrc, "Signal<bool> Saving").Line, defSaving.Range.Start.Line);

        var saveMethodPos = FindPosition(ownerPageSrc, "onClick={SaveTxtAsync}", "onClick={".Length + 2);
        var hoverSave = lsp.GetHover(ownerPageUri, saveMethodPos);
        Assert.NotNull(hoverSave);
        Assert.Contains("SaveTxtAsync", hoverSave!.Contents, StringComparison.Ordinal);
        var defSave = lsp.GetDefinition(ownerPageUri, saveMethodPos);
        Assert.NotNull(defSave);
        Assert.True(SameUri(defSave!.Uri, codeBehindUri));
        Assert.Equal(FindPosition(codeBehindSrc, "SaveTxtAsync()").Line, defSave.Range.Start.Line);

        // 1f. Hierarchical DocumentSymbol outline + SelectionRange <= Range invariant
        var symbols = lsp.GetDocumentSymbols(ownerPageUri);
        Assert.Contains(symbols, s => s.Name == "Market.Pages.Owner" && s.Detail == "@namespace");
        var compSym = Assert.Single(symbols, s => s.Name == "OwnerPage" && s.Detail == "@component");
        Assert.NotNull(compSym.Children);
        Assert.Contains(compSym.Children!, c => c.Name == "Heading");
        Assert.Contains(compSym.Children!, c => c.Name == "_draftVersion");
        Assert.Contains(compSym.Children!, c => c.Name == "TouchDraft");
        Assert.Contains(compSym.Children!, c => c.Name == "return");
        Assert.Contains(symbols, s => s.Name == "<style>");
        AssertSymbolRangeInvariant(symbols);

        // 1g. Semantic tokens on C+D @component syntax & valid delta encoding
        var semTokens = DecodeSemanticTokens(ownerPageSrc, lsp.GetSemanticTokens(ownerPageUri));
        Assert.NotEmpty(semTokens);
        Assert.Contains(semTokens, t => t.Text == "@component" && t.Type == "keyword");
        Assert.Contains(semTokens, t => t.Text == "OwnerPage" && t.Type == "class");
        Assert.Contains(semTokens, t => t.Text == "Heading" && t.Type == "parameter");
        Assert.Contains(semTokens, t => t.Text == "return" && t.Type == "keyword");
        Assert.Contains(semTokens, t => t.Text == "\"./components/PageShell.wowui\"" && t.Type == "string");
        Assert.Contains(semTokens, t => t.Text == "\"./index.less\"" && t.Type == "string");
        Assert.Contains(semTokens, t => t.Text == "state" && t.Type == "keyword");
        Assert.Contains(semTokens, t => t.Text == "disabled" && t.Type == "property");

        // 1h. C# members inside @component body before `return` (plain + `this.` + UnmountToken + IReadOnlySignal + merged .wowui.cs)
        var bodyProbeSrc = ownerPageSrc.Replace(
            "        _draftVersion++;",
            "        _draftVersion++;\n        this.\n        ",
            StringComparison.Ordinal);
        lsp.UpdateDocument(ownerPageUri, bodyProbeSrc);

        var thisDotPos = FindPosition(bodyProbeSrc, "        this.", "        this.".Length);
        var thisDotItems = lsp.GetCompletions(ownerPageUri, thisDotPos);
        Assert.Contains(thisDotItems, c => c.Label == "Heading");
        Assert.Contains(thisDotItems, c => c.Label == "_draftVersion");
        Assert.Contains(thisDotItems, c => c.Label == "UnmountToken");
        Assert.Contains(thisDotItems, c => c.Label == "Txt");
        Assert.Contains(thisDotItems, c => c.Label == "Saving");
        Assert.Contains(thisDotItems, c => c.Label == "SaveTxtAsync");

        var plainBodyPos = new LspPosition(thisDotPos.Line + 1, 8);
        var plainBodyItems = lsp.GetCompletions(ownerPageUri, plainBodyPos);
        Assert.Contains(plainBodyItems, c => c.Label == "UnmountToken");
        Assert.Contains(plainBodyItems, c => c.Label == "IReadOnlySignal");
        Assert.Contains(plainBodyItems, c => c.Label == "Txt");
        Assert.Contains(plainBodyItems, c => c.Label == "Saving");
        Assert.Contains(plainBodyItems, c => c.Label == "SaveTxtAsync");
    }

    // =========================================================================
    // 2. Bidirectional Pure C# <-> .wowui Interop & Unsaved Live Sync
    // =========================================================================

    [Fact]
    public void BidirectionalCSharpWowUiInterop_UnsavedLiveSync_UpdatesCompletionsHoverDefinitionAndWow029()
    {
        var lsp = new WowUiLanguageService();

        var ownerTextUri = VirtualUri("interop/Localization/OwnerText.cs");
        var saveButtonUri = VirtualUri("interop/Controls/SaveButton.cs");
        var editorCardUri = VirtualUri("interop/Pages/Owner/EditorCard.wowui");
        var ownerPageUri = VirtualUri("interop/Pages/Owner/OwnerPage.cs");

        const string ownerTextCs = """
            namespace Market.Localization;

            public sealed record OwnerText(string MyPlugins, string Description, string Save, string Saving);
            """;

        const string saveButtonV1 = """
            using System;
            using System.Threading.Tasks;
            using WowUI.Controls;
            using WowUI.Core;
            using WowUI.Reactive;
            using WowUI.Style;

            namespace Market.Controls;

            public sealed class SaveButton : DeclarativeComponent
            {
                private static readonly ComponentStyleKey Key = ComponentStyleKey.Register("Market.Controls.SaveButton");
                private readonly Signal<bool> _busy = new(false);

                public override ComponentStyleKey StyleKey => Key;

                public bool Busy
                {
                    get => _busy.Value;
                    set => _busy.Value = value;
                }

                public Func<Task>? OnSave { get; set; }

                public string ReadOnlyLabel => "Save";

                protected override UiNode Render() => Ui.Button(Ui.Slot());
            }
            """;

        const string editorCardV1 = """
            @namespace Market.Pages.Owner;
            @using System;
            @using System.Threading.Tasks;
            @using Market.Controls;
            @using Market.Localization;
            @using WowUI.Reactive;

            @component EditorCard(
                IReadOnlySignal<OwnerText> Copy,
                IReadOnlySignal<bool> Saving,
                Func<Task> OnSave
            ) {
                return (
                    <div class="page">
                        <div class="toolbar">
                            <slot name="title" />
                            <SaveButton Busy={Saving.Value} OnSave={OnSave}>
                                <text>{Saving.Value ? Copy.Value.Saving : Copy.Value.Save}</text>
                            </SaveButton>
                        </div>
                        <div class="card"><slot /></div>
                    </div>
                );
            }
            """;

        const string ownerPageCs = """
            using System;
            using System.Threading.Tasks;
            using Market.Localization;
            using WowUI.Controls;
            using WowUI.Core;
            using WowUI.Reactive;

            namespace Market.Pages.Owner;

            public sealed class OwnerPage : DeclarativeComponent
            {
                private readonly Signal<OwnerText> _copy = new(new OwnerText("Plugins", "Desc", "Save", "Saving..."));
                private readonly Signal<bool> Saving = new(false);

                protected override UiNode Render() =>
                    Ui.Component(() => new EditorCard
                    {
                        Copy = _copy,
                        Saving = Saving,
                        OnSave = SaveTxtAsync
                    })
                    .Slot("title", Ui.Text(() => _copy.Value.MyPlugins));

                private Task SaveTxtAsync() => Task.CompletedTask;
            }
            """;

        lsp.OpenDocument(ownerTextUri, ownerTextCs, version: 1);
        lsp.OpenDocument(saveButtonUri, saveButtonV1, version: 1);
        var initialCardDiags = lsp.OpenDocument(editorCardUri, editorCardV1, version: 1);
        Assert.DoesNotContain(initialCardDiags, d => d.Code == "WOW029");
        lsp.OpenDocument(ownerPageUri, ownerPageCs, version: 1);

        // 2a. Tag completion inside EditorCard.wowui offers pure C# SaveButton
        var tagProbe = editorCardV1.Replace("<SaveButton", "<Sav\n                <SaveButton", StringComparison.Ordinal);
        lsp.UpdateDocument(editorCardUri, tagProbe);
        var tagComps = lsp.GetCompletions(editorCardUri, FindPosition(tagProbe, "<Sav", "<Sav".Length));
        Assert.Contains(tagComps, c => c.Label == "SaveButton" && c.InsertText == "SaveButton");
        lsp.UpdateDocument(editorCardUri, editorCardV1);

        // 2b. Attribute completion on <SaveButton ...> offers Busy: bool & OnSave: Func<Task>? and excludes framework-internal & read-only props
        var attrComps = lsp.GetCompletions(editorCardUri, FindPosition(editorCardV1, "<SaveButton ", "<SaveButton ".Length));
        Assert.Contains(attrComps, c => c.Label == "Busy" && c.Detail.Contains("bool", StringComparison.Ordinal));
        Assert.Contains(attrComps, c => c.Label == "OnSave" && c.Detail.Contains("Func<Task>?", StringComparison.Ordinal));
        Assert.DoesNotContain(attrComps, c => c.Label == "StyleKey");
        Assert.DoesNotContain(attrComps, c => c.Label == "RootNode");
        Assert.DoesNotContain(attrComps, c => c.Label == "DefaultSlot");
        Assert.DoesNotContain(attrComps, c => c.Label == "ReadOnlyLabel");

        // 2c. F12 on <SaveButton> & Busy jumps straight to SaveButton.cs
        var defSaveBtn = lsp.GetDefinition(editorCardUri, FindPosition(editorCardV1, "<SaveButton", 4));
        Assert.NotNull(defSaveBtn);
        Assert.True(SameUri(defSaveBtn!.Uri, saveButtonUri));
        Assert.Equal(FindPosition(saveButtonV1, "class SaveButton").Line, defSaveBtn.Range.Start.Line);

        var defBusy = lsp.GetDefinition(editorCardUri, FindPosition(editorCardV1, "Busy={Saving.Value}", 2));
        Assert.NotNull(defBusy);
        Assert.True(SameUri(defBusy!.Uri, saveButtonUri));
        Assert.Equal(FindPosition(saveButtonV1, "public bool Busy").Line, defBusy.Range.Start.Line);

        // 2d. Unsaved rename Busy -> IsBusy in SaveButton.cs immediately re-diagnoses EditorCard.wowui with WOW029 + IsBusy hint
        var saveButtonV2 = saveButtonV1.Replace("public bool Busy", "public bool IsBusy", StringComparison.Ordinal);
        lsp.UpdateDocument(saveButtonUri, saveButtonV2);
        var affectedUpdates = lsp.RefreshAffectedOpenDocuments(saveButtonUri);
        var cardUpdate = Assert.Single(affectedUpdates, u => SameUri(u.Uri, editorCardUri));
        Assert.NotNull(cardUpdate.Diagnostics);
        var wow029 = Assert.Single(cardUpdate.Diagnostics!, d => d.Code == "WOW029");
        Assert.Contains("Busy", wow029.Message, StringComparison.Ordinal);
        Assert.Contains("IsBusy", wow029.Message, StringComparison.Ordinal);

        // Completions immediately reflect unsaved IsBusy
        var updatedAttrComps = lsp.GetCompletions(editorCardUri, FindPosition(editorCardV1, "<SaveButton ", "<SaveButton ".Length));
        Assert.Contains(updatedAttrComps, c => c.Label == "IsBusy");
        Assert.DoesNotContain(updatedAttrComps, c => c.Label == "Busy");

        // Update EditorCard.wowui to IsBusy -> WOW029 clears & F12 jumps to IsBusy in SaveButton.cs
        var editorCardV2 = editorCardV1.Replace("Busy={Saving.Value}", "IsBusy={Saving.Value}", StringComparison.Ordinal);
        var clearedDiags = lsp.UpdateDocument(editorCardUri, editorCardV2);
        Assert.DoesNotContain(clearedDiags, d => d.Code == "WOW029");

        var defIsBusy = lsp.GetDefinition(editorCardUri, FindPosition(editorCardV2, "IsBusy={Saving.Value}", 2));
        Assert.NotNull(defIsBusy);
        Assert.True(SameUri(defIsBusy!.Uri, saveButtonUri));
        Assert.Equal(FindPosition(saveButtonV2, "public bool IsBusy").Line, defIsBusy.Range.Start.Line);

        // 2e. Reverse .cs -> .wowui: completions, hover, and F12 inside OwnerPage.cs jump to EditorCard.wowui
        var csInitComps = lsp.GetCompletions(ownerPageUri, FindPosition(ownerPageCs, "Copy = _copy,", 0));
        Assert.Contains(csInitComps, c => c.Label == "Copy");
        Assert.Contains(csInitComps, c => c.Label == "Saving");
        Assert.Contains(csInitComps, c => c.Label == "OnSave");

        var csSlotComps = lsp.GetCompletions(ownerPageUri, FindPosition(ownerPageCs, ".Slot(\"title\"", ".Slot(\"".Length));
        Assert.Contains(csSlotComps, c => c.Label == "title");

        var csHoverType = lsp.GetHover(ownerPageUri, FindPosition(ownerPageCs, "new EditorCard", 6));
        Assert.NotNull(csHoverType);
        Assert.Contains("Market.Pages.Owner.EditorCard", csHoverType!.Contents, StringComparison.Ordinal);
        Assert.Contains("OnSave", csHoverType.Contents, StringComparison.Ordinal);

        var csHoverProp = lsp.GetHover(ownerPageUri, FindPosition(ownerPageCs, "OnSave = SaveTxtAsync", 2));
        Assert.NotNull(csHoverProp);
        Assert.Contains("Func<Task>", csHoverProp!.Contents, StringComparison.Ordinal);

        var csDefType = lsp.GetDefinition(ownerPageUri, FindPosition(ownerPageCs, "new EditorCard", 6));
        Assert.NotNull(csDefType);
        Assert.True(SameUri(csDefType!.Uri, editorCardUri));

        var csDefCopy = lsp.GetDefinition(ownerPageUri, FindPosition(ownerPageCs, "Copy = _copy,", 2));
        Assert.NotNull(csDefCopy);
        Assert.True(SameUri(csDefCopy!.Uri, editorCardUri));
        Assert.Equal(FindPosition(editorCardV2, "Copy,").Line, csDefCopy.Range.Start.Line);

        var csDefSaving = lsp.GetDefinition(ownerPageUri, FindPosition(ownerPageCs, "Saving = Saving,", 2));
        Assert.NotNull(csDefSaving);
        Assert.True(SameUri(csDefSaving!.Uri, editorCardUri));
        Assert.Equal(FindPosition(editorCardV2, "Saving,").Line, csDefSaving.Range.Start.Line);

        var csDefOnSave = lsp.GetDefinition(ownerPageUri, FindPosition(ownerPageCs, "OnSave = SaveTxtAsync", 2));
        Assert.NotNull(csDefOnSave);
        Assert.True(SameUri(csDefOnSave!.Uri, editorCardUri));
        Assert.Equal(FindPosition(editorCardV2, "Func<Task> OnSave").Line, csDefOnSave.Range.Start.Line);

        var csDefSlot = lsp.GetDefinition(ownerPageUri, FindPosition(ownerPageCs, ".Slot(\"title\"", ".Slot(\"".Length + 2));
        Assert.NotNull(csDefSlot);
        Assert.True(SameUri(csDefSlot!.Uri, editorCardUri));
        Assert.Equal(FindPosition(editorCardV2, "<slot name=\"title\" />").Line, csDefSlot.Range.Start.Line);
    }

    // =========================================================================
    // 3. Interop Contract Diagnostics (Read-Only, Async-on-Sync, Strict Path WOW021, Slot WOW030)
    // =========================================================================

    [Fact]
    public void InteropValidation_ReadOnlyAsyncDelegateStrictPathAndSlotMismatch_EmitExactDiagnostics()
    {
        var lsp = new WowUiLanguageService();

        var antButtonUri = VirtualUri("strict/Controls/AntButton.cs");
        var saveButtonUri = VirtualUri("strict/Controls/SaveButton.cs");
        var globalMissingUri = VirtualUri("strict/Shared/Missing.wowui");
        var shellUri = VirtualUri("strict/Pages/PageShell.wowui");
        var hostUri = VirtualUri("strict/Pages/ContractHost.wowui");

        const string antButtonCs = """
            using System;
            using WowUI.Controls;

            namespace Market.Controls;

            public sealed class AntButton : DeclarativeComponent
            {
                public string Label { get; set; } = "";
                public Action? OnClick { get; set; }
                protected override UiNode Render() => Ui.Button(Label);
            }
            """;

        const string saveButtonCs = """
            using WowUI.Controls;
            using WowUI.Style;

            namespace Market.Controls;

            public sealed class SaveButton : DeclarativeComponent
            {
                public string ReadOnlyLabel => "Save";
                public override ComponentStyleKey StyleKey => ComponentStyleKey.Register("Strict.SaveButton");
                protected override UiNode Render() => Ui.Button(ReadOnlyLabel);
            }
            """;

        const string globalMissingWow = """
            @namespace Market.Shared;

            @component Missing() {
                return (<div />);
            }
            """;

        const string pageShellWow = """
            @namespace Market.Pages;

            @component PageShell() {
                return (
                    <div>
                        <slot name="extra" />
                        <slot />
                    </div>
                );
            }
            """;

        const string hostWow = """
            @namespace Market.Pages;
            @using System;
            @using System.Threading.Tasks;
            @using Market.Controls;
            @using Market.Shared;
            @import "./Missing.wowui";
            @import "./PageShell.wowui";

            @component ContractHost(Func<Task> OnSave) {
                private async Task SaveTxtAsync()
                {
                    await Task.CompletedTask;
                }

                return (
                    <div>
                        <SaveButton ReadOnlyLabel="Forbidden" StyleKey={default} />
                        <AntButton Label="AsyncParam" OnClick={OnSave} />
                        <AntButton Label="AsyncMethod" OnClick={SaveTxtAsync} />
                        <AntButton Label="SyncWrapper" OnClick={() => UiAsyncRuntime.RunFireAndForget(SaveTxtAsync)} />
                        <Missing />
                        <PageShell>
                            <text slot="ghost">Bad Slot</text>
                        </PageShell>
                    </div>
                );
            }
            """;

        lsp.OpenDocument(antButtonUri, antButtonCs, version: 1);
        lsp.OpenDocument(saveButtonUri, saveButtonCs, version: 1);
        lsp.OpenDocument(globalMissingUri, globalMissingWow, version: 1);
        lsp.OpenDocument(shellUri, pageShellWow, version: 1);

        var diags = lsp.OpenDocument(hostUri, hostWow, version: 1);

        // Read-only C# property assignment -> WOW029
        Assert.Contains(diags, d =>
            d.Code == "WOW029" &&
            d.Message.Contains("ReadOnlyLabel", StringComparison.Ordinal) &&
            d.Message.Contains("read-only", StringComparison.OrdinalIgnoreCase));

        // Framework-internal property assignment -> WOW029
        Assert.Contains(diags, d =>
            d.Code == "WOW029" &&
            d.Message.Contains("StyleKey", StringComparison.Ordinal));

        // Assigning Func<Task> param and async SaveTxtAsync method to sync Action? AntButton.OnClick -> WOW029
        Assert.Contains(diags, d =>
            d.Code == "WOW029" &&
            d.Message.Contains("OnSave", StringComparison.Ordinal) &&
            d.Message.Contains("AntButton.OnClick", StringComparison.Ordinal));
        Assert.Contains(diags, d =>
            d.Code == "WOW029" &&
            d.Message.Contains("SaveTxtAsync", StringComparison.Ordinal) &&
            d.Message.Contains("AntButton.OnClick", StringComparison.Ordinal));

        // Sync wrapper lambda does NOT produce WOW029
        var syncWrapperLine = FindPosition(hostWow, "SyncWrapper").Line;
        Assert.DoesNotContain(diags, d => d.Code == "WOW029" && d.Range.Start.Line == syncWrapperLine);

        // Strict path resolution: broken @import "./Missing.wowui" emits WOW021 and NEVER falls back to Market.Shared.Missing
        Assert.Contains(diags, d => d.Code == "WOW021" && d.Message.Contains("Missing.wowui", StringComparison.Ordinal));
        var missingTagPos = FindPosition(hostWow, "<Missing />", 3);
        Assert.Null(lsp.GetDefinition(hostUri, missingTagPos));
        Assert.Null(lsp.GetHover(hostUri, missingTagPos));

        // Unknown named slot on PageShell -> WOW030
        Assert.Contains(diags, d => d.Code == "WOW030" && d.Message.Contains("ghost", StringComparison.Ordinal));
    }

    [Fact]
    public void ExternalNuGetAssembly_ArcWindowDeclaredSlotsMetadata_EliminatesFalseWOW030AndValidatesTypos()
    {
        // Verify compiler emits [WowDeclaredSlots] onto ArcWindow.wowui and omits it for slot-less components.
        var emitterDoc = WowUiParser.Parse("SlotEmitterSample.wowui", """
            @namespace Demo.Slots;
            @component SlotEmitterSample() {
                return (
                    <div>
                        <slot name="leading" />
                        <slot />
                        <slot name="actions" />
                    </div>
                );
            }
            """);
        var emitted = WowUiCodeEmitter.EmitComponentCode(emitterDoc);
        Assert.Contains("[global::WowUI.Core.WowDeclaredSlots(true, false, \"leading\", \"actions\")]", emitted, StringComparison.Ordinal);

        var noSlotDoc = WowUiParser.Parse("LeafSample.wowui", """
            @namespace Demo.Slots;
            @component LeafSample() {
                return (<div />);
            }
            """);
        Assert.DoesNotContain("WowDeclaredSlots", WowUiCodeEmitter.EmitComponentCode(noSlotDoc), StringComparison.Ordinal);

        // Scan the real compiled WowUI.ArcDesign.dll PE metadata (simulating an external NuGet consumer with no source files).
        var arcDesignDll = typeof(WowUI.ArcDesign.ArcWindow).Assembly.Location;
        Assert.True(File.Exists(arcDesignDll), $"Expected compiled ArcDesign assembly at {arcDesignDll}.");

        var lsp = new WowUiLanguageService();
        Assert.True(lsp.IndexMetadataAssembly(arcDesignDll));

        const string shellSource = """
            @namespace VelaShell.PluginHost;
            @using WowUI.ArcDesign;

            @component PluginHostShellWindow() {
                return (
                    <ArcWindow Title="Plugin Host">
                        <div slot="leading"><text>Nav</text></div>
                        <div slot="center"><text>Search</text></div>
                        <div slot="actions"><text>Run</text></div>
                        <div slot="toolbar"><text>Tools</text></div>
                        <div slot="statusbar"><text>Ready</text></div>
                        <div slot="nonexistent_typo"><text>Bad</text></div>
                        <div slot=""><text>Complete</text></div>
                        <text>Body</text>
                    </ArcWindow>
                );
            }
            """;

        var shellUri = VirtualUri("external/PluginHostShellWindow.wowui");
        var diags = lsp.OpenDocument(shellUri, shellSource, version: 1);

        // Valid named slots from ArcWindow PE metadata must produce ZERO WOW030 diagnostics.
        Assert.DoesNotContain(diags, d => d.Code == "WOW030" && d.Message.Contains("leading", StringComparison.Ordinal) && d.Message.StartsWith("Unknown slot 'leading'", StringComparison.Ordinal));
        Assert.DoesNotContain(diags, d => d.Code == "WOW030" && d.Message.StartsWith("Unknown slot 'center'", StringComparison.Ordinal));
        Assert.DoesNotContain(diags, d => d.Code == "WOW030" && d.Message.StartsWith("Unknown slot 'actions'", StringComparison.Ordinal));
        Assert.DoesNotContain(diags, d => d.Code == "WOW030" && d.Message.StartsWith("Unknown slot 'toolbar'", StringComparison.Ordinal));
        Assert.DoesNotContain(diags, d => d.Code == "WOW030" && d.Message.StartsWith("Unknown slot 'statusbar'", StringComparison.Ordinal));

        // Genuine typo slot must still be caught with exact declared slots listed from PE metadata.
        var typoDiag = Assert.Single(diags, d => d.Code == "WOW030");
        Assert.Contains("nonexistent_typo", typoDiag.Message, StringComparison.Ordinal);
        Assert.Contains("leading", typoDiag.Message, StringComparison.Ordinal);
        Assert.Contains("actions", typoDiag.Message, StringComparison.Ordinal);
        Assert.Contains("statusbar", typoDiag.Message, StringComparison.Ordinal);

        // Named slot completion inside <ArcWindow> suggests all 5 PE-declared slots.
        var slotPos = FindPosition(shellSource, "slot=\"\"", "slot=\"".Length);
        var completions = lsp.GetCompletions(shellUri, slotPos);
        Assert.Contains(completions, c => c.Label == "leading");
        Assert.Contains(completions, c => c.Label == "center");
        Assert.Contains(completions, c => c.Label == "actions");
        Assert.Contains(completions, c => c.Label == "toolbar");
        Assert.Contains(completions, c => c.Label == "statusbar");

        // Hover over <ArcWindow> lists its named slots from PE metadata.
        var hover = lsp.GetHover(shellUri, FindPosition(shellSource, "<ArcWindow", 3));
        Assert.NotNull(hover);
        Assert.Contains("leading", hover!.Contents, StringComparison.Ordinal);
        Assert.Contains("actions", hover.Contents, StringComparison.Ordinal);
    }

    [Fact]
    public void ExternalLegacyPeAssembly_WithoutWowDeclaredSlotsAttribute_InfersSlotPropertiesAndAvoidsFalseWOW030()
    {
        // Compile a temporary external DLL containing a component with LeadingSlot/ActionsSlot but NO [WowDeclaredSlots]
        // attribute (simulating older NuGet packages such as 0.2.0-beta.2 or portal-backed pure-C# components).
        const string legacyCs = """
            using WowUI.Core;
            namespace LegacyExt;
            public class LegacyShell : WowComponent
            {
                public WowSlot? LeadingSlot { get; set; }
                public WowSlot? ActionsSlot { get; set; }
                protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables) => NodeId.None;
            }
            """;

        var tmpDir = Path.Combine(Path.GetTempPath(), "wowui-legacy-pe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var dllPath = Path.Combine(tmpDir, "LegacyExt.dll");
            var parseOpts = Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default.WithLanguageVersion(Microsoft.CodeAnalysis.CSharp.LanguageVersion.Preview);
            var runtimeRefDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
            var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
                "LegacyExt",
                [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(legacyCs, parseOpts)],
                [
                    Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(Path.Combine(runtimeRefDir, "System.Runtime.dll")),
                    Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(WowUI.Core.WowComponent).Assembly.Location)
                ],
                new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));

            using (var fs = File.Create(dllPath))
            {
                var emitRes = compilation.Emit(fs);
                Assert.True(emitRes.Success, string.Join('\n', emitRes.Diagnostics));
            }

            var lsp = new WowUiLanguageService();
            Assert.True(lsp.IndexMetadataAssembly(dllPath));

            const string consumerWow = """
                @namespace Demo.LegacyConsumer;
                @using LegacyExt;

                @component ConsumerView() {
                    return (
                        <LegacyShell>
                            <div slot="leading"><text>L</text></div>
                            <div slot="actions"><text>A</text></div>
                            <div slot="custom_dynamic"><text>D</text></div>
                            <div slot=""><text>C</text></div>
                        </LegacyShell>
                    );
                }
                """;

            var consumerUri = VirtualUri("legacy/ConsumerView.wowui");
            var diags = lsp.OpenDocument(consumerUri, consumerWow, version: 1);

            // Unannotated external DLL must NOT trigger false-positive WOW030 errors.
            Assert.DoesNotContain(diags, d => d.Code == "WOW030");

            // Conventional *Slot properties are still inferred for editor autocomplete.
            var slotPos = FindPosition(consumerWow, "slot=\"\"", "slot=\"".Length);
            var completions = lsp.GetCompletions(consumerUri, slotPos);
            Assert.Contains(completions, c => c.Label == "leading");
            Assert.Contains(completions, c => c.Label == "actions");
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, recursive: true);
            }
        }
    }

    // =========================================================================
    // 4. External Multi-Source .css/.less Token Diagnostics & Scoped Completions
    // =========================================================================

    [Fact]
    public void ExternalStylesheets_ScopedCardTokenCompletionsHoverAndUnsavedEditRefresh_WorkLive()
    {
        var lsp = new WowUiLanguageService();

        var cardHostUri = VirtualUri("stylescope/CardHost.wowui");
        var indexLessUri = VirtualUri("stylescope/index.less");

        const string indexLessV1 = """
            @pad: {token.BodyPadding};
            .card-box {
                padding: @pad;
                background: {token.HeaderBg};
                border-radius: {token.BorderRadiusLG};
                color: {token.};
            }
            """;

        const string cardHostSrc = """
            @namespace Market.Cards;
            @import "./index.less";

            @component CardHost(string Title) {
                return (
                    <div class="card-box">
                        <text>{Title}</text>
                    </div>
                );
            }

            <style scoped token="CardToken"></style>
            """;

        lsp.OpenDocument(indexLessUri, indexLessV1, version: 1);
        lsp.OpenDocument(cardHostUri, cardHostSrc, version: 1);

        // Scoped CardToken completions inside external index.less
        var tokenDotPos = FindPosition(indexLessV1, "color: {token.};", "color: {token.".Length);
        var tokenItems = lsp.GetCompletions(indexLessUri, tokenDotPos);
        Assert.Contains(tokenItems, c => c.Label == "token.HeaderBg");
        Assert.Contains(tokenItems, c => c.Label == "token.BodyPadding");
        Assert.Contains(tokenItems, c => c.Label == "token.ActionsBg");
        Assert.Contains(tokenItems, c => c.Label == "token.ExtraColor");
        Assert.Contains(tokenItems, c => c.Label == "token.Alias");
        Assert.DoesNotContain(tokenItems, c => c.Label == "token.RowZebraBg");

        // Scoped CardToken hover inside external index.less
        var hoverBg = lsp.GetHover(indexLessUri, FindPosition(indexLessV1, "token.HeaderBg", 8));
        Assert.NotNull(hoverBg);
        Assert.Contains("CardToken", hoverBg!.Contents, StringComparison.Ordinal);
        Assert.Contains("ColorRgba", hoverBg.Contents, StringComparison.Ordinal);

        var hoverPad = lsp.GetHover(indexLessUri, FindPosition(indexLessV1, "token.BodyPadding", 8));
        Assert.NotNull(hoverPad);
        Assert.Contains("CardToken", hoverPad!.Contents, StringComparison.Ordinal);
        Assert.Contains("float", hoverPad.Contents, StringComparison.Ordinal);

        // Unsaved edit in index.less produces WOW010 + WOW011 and refreshes open importing CardHost.wowui
        const string brokenLess = """
            .card-box {
                background: {token.NotACardTokenMember};
                float: left;
            }
            """;
        var lessDiags = lsp.UpdateDocument(indexLessUri, brokenLess);
        Assert.Contains(lessDiags, d => d.Code == "WOW010" && d.Message.Contains("CardToken", StringComparison.Ordinal));
        Assert.Contains(lessDiags, d => d.Code == "WOW011" && d.Message.Contains("float", StringComparison.OrdinalIgnoreCase));

        var affected = lsp.RefreshAffectedOpenDocuments(indexLessUri);
        var refreshedHost = Assert.Single(affected, u => SameUri(u.Uri, cardHostUri));
        Assert.NotNull(refreshedHost.ProjectedDocument);

        // Fixing index.less clears diagnostics and updates the importing component's projection cleanly
        const string cleanLess = """
            .card-box {
                background: {token.HeaderBg};
                padding: {token.BodyPadding};
            }
            """;
        var fixedLessDiags = lsp.UpdateDocument(indexLessUri, cleanLess);
        Assert.Empty(fixedLessDiags);

        var affectedAfterFix = lsp.RefreshAffectedOpenDocuments(indexLessUri);
        var refreshedHostClean = Assert.Single(affectedAfterFix, u => SameUri(u.Uri, cardHostUri));
        Assert.NotNull(refreshedHostClean.Diagnostics);
        Assert.Empty(refreshedHostClean.Diagnostics!);
        Assert.NotNull(refreshedHostClean.ProjectedDocument);
        Assert.Contains("token.HeaderBg", refreshedHostClean.ProjectedDocument!.Code!, StringComparison.Ordinal);
    }

    // =========================================================================
    // 5. Fault-Tolerant Projection, MapPosition Round-Trip, and Cross-Language References
    // =========================================================================

    [Fact]
    public void Projection_MapPositionRoundTrip_CrossLanguageReferences_AndFallbackSkeleton_AllWork()
    {
        var lsp = new WowUiLanguageService();

        var saveButtonUri = VirtualUri("projref/Controls/SaveButton.cs");
        var cardLessUri = VirtualUri("projref/Pages/Owner/card.less");
        var editorCardUri = VirtualUri("projref/Pages/Owner/EditorCard.wowui");
        var ownerPageUri = VirtualUri("projref/Pages/Owner/OwnerPage.cs");

        const string saveButtonCs = """
            using System;
            using System.Threading.Tasks;
            using WowUI.Controls;

            namespace Market.Controls;

            public sealed class SaveButton : DeclarativeComponent
            {
                public bool Busy { get; set; }
                public Func<Task>? OnSave { get; set; }
                protected override UiNode Render() => Ui.Button(Ui.Slot());
            }
            """;

        const string cardLess = """
            .card {
                background: {token.ColorBgContainer};
                padding: {token.PaddingMD};
            }
            """;

        const string editorCardSrc = """
            @namespace Market.Pages.Owner;
            @using System;
            @using System.Threading.Tasks;
            @using Market.Controls;
            @using WowUI.Reactive;
            @import "./card.less";

            @component EditorCard(
                IReadOnlySignal<string> Copy,
                IReadOnlySignal<bool> Saving,
                Func<Task> OnSave
            ) {
                return (
                    <div class="card">
                        <SaveButton Busy={Saving.Value} OnSave={OnSave}>
                            <text>{Saving.Value ? "Saving..." : Copy.Value}</text>
                        </SaveButton>
                    </div>
                );
            }
            """;

        const string ownerPageCs = """
            using System.Threading.Tasks;
            using WowUI.Controls;
            using WowUI.Reactive;

            namespace Market.Pages.Owner;

            public sealed class OwnerPage : DeclarativeComponent
            {
                private readonly Signal<string> _copy = new("Save");
                private readonly Signal<bool> _saving = new(false);

                protected override UiNode Render() =>
                    Ui.Component(() => new EditorCard
                    {
                        Copy = _copy,
                        Saving = _saving,
                        OnSave = SaveTxtAsync
                    });

                private Task SaveTxtAsync() => Task.CompletedTask;
            }
            """;

        lsp.OpenDocument(saveButtonUri, saveButtonCs, version: 1);
        lsp.OpenDocument(cardLessUri, cardLess, version: 1);
        lsp.OpenDocument(editorCardUri, editorCardSrc, version: 1);
        lsp.OpenDocument(ownerPageUri, ownerPageCs, version: 1);

        // 5a. MapPosition round-trip: component declaration
        var compDeclPos = FindPosition(editorCardSrc, "@component EditorCard(", "@component ".Length + 2);
        var compToProj = lsp.MapPosition(editorCardUri, compDeclPos, "toProjected");
        Assert.NotNull(compToProj);
        Assert.Equal("component-declaration", compToProj!.Kind);
        Assert.EndsWith(".g.cs", compToProj.Uri, StringComparison.OrdinalIgnoreCase);
        var compToSrc = lsp.MapPosition(compToProj.Uri, compToProj.Position, "toSource");
        Assert.NotNull(compToSrc);
        Assert.True(SameUri(compToSrc!.Uri, editorCardUri));
        Assert.Equal(compDeclPos.Line, compToSrc.Position.Line);

        // 5b. MapPosition round-trip: parameter declaration
        var paramDeclPos = FindPosition(editorCardSrc, "Func<Task> OnSave", "Func<Task> ".Length + 1);
        var paramToProj = lsp.MapPosition(editorCardUri, paramDeclPos, "toProjected");
        Assert.NotNull(paramToProj);
        Assert.Equal("param-declaration", paramToProj!.Kind);
        var paramToSrc = lsp.MapPosition(paramToProj.Uri, paramToProj.Position, "toSource");
        Assert.NotNull(paramToSrc);
        Assert.True(SameUri(paramToSrc!.Uri, editorCardUri));
        Assert.Equal(paramDeclPos.Line, paramToSrc.Position.Line);

        // 5c. MapPosition round-trip: template expression
        var exprPos = FindPosition(editorCardSrc, "Saving.Value ? \"Saving...\"", 2);
        var exprToProj = lsp.MapPosition(editorCardUri, exprPos, "toProjected");
        Assert.NotNull(exprToProj);
        Assert.Equal("template-expression", exprToProj!.Kind);
        var exprToSrc = lsp.MapPosition(exprToProj.Uri, exprToProj.Position, "toSource");
        Assert.NotNull(exprToSrc);
        Assert.True(SameUri(exprToSrc!.Uri, editorCardUri));
        Assert.Equal(exprPos.Line, exprToSrc.Position.Line);

        // 5d. MapPosition round-trip: external .less token expression maps to .g.cs and back to card.less!
        var lessTokenPos = FindPosition(cardLess, "token.ColorBgContainer", 6);
        var lessToProj = lsp.MapPosition(cardLessUri, lessTokenPos, "toProjected");
        Assert.NotNull(lessToProj);
        Assert.Equal("style-token", lessToProj!.Kind);
        Assert.True(SameUri(lessToProj.Uri, editorCardUri + ".g.cs"));
        var lessToSrc = lsp.MapPosition(lessToProj.Uri, lessToProj.Position, "toSource");
        Assert.NotNull(lessToSrc);
        Assert.True(SameUri(lessToSrc!.Uri, cardLessUri));
        Assert.Equal(lessTokenPos.Line, lessToSrc.Position.Line);

        // 5e. Cross-language GetReferences for EditorCard, SaveButton, OnSave, and Busy across BOTH .wowui and .cs
        var editorRefs = lsp.GetReferences(editorCardUri, compDeclPos, includeDeclaration: true);
        Assert.Contains(editorRefs, r => SameUri(r.Uri, editorCardUri));
        Assert.Contains(editorRefs, r => SameUri(r.Uri, ownerPageUri));

        var saveBtnRefs = lsp.GetReferences(saveButtonUri, FindPosition(saveButtonCs, "class SaveButton", "class ".Length + 2), includeDeclaration: true);
        Assert.Contains(saveBtnRefs, r => SameUri(r.Uri, saveButtonUri));
        Assert.Contains(saveBtnRefs, r => SameUri(r.Uri, editorCardUri));

        var onSaveRefs = lsp.GetReferences(editorCardUri, paramDeclPos, includeDeclaration: true);
        Assert.Contains(onSaveRefs, r => SameUri(r.Uri, editorCardUri));
        Assert.Contains(onSaveRefs, r => SameUri(r.Uri, ownerPageUri));

        var busyRefs = lsp.GetReferences(saveButtonUri, FindPosition(saveButtonCs, "public bool Busy", "public bool ".Length + 1), includeDeclaration: true);
        Assert.Contains(busyRefs, r => SameUri(r.Uri, saveButtonUri));
        Assert.Contains(busyRefs, r => SameUri(r.Uri, editorCardUri));

        // 5f. Mid-edit broken `OnSave={` produces fault-tolerant fallback skeleton preserving EditorCard, Copy, Saving, OnSave
        var brokenSrc = editorCardSrc.Replace("OnSave={OnSave}", "OnSave={", StringComparison.Ordinal);
        var brokenDiags = lsp.UpdateDocument(editorCardUri, brokenSrc);
        Assert.NotEmpty(brokenDiags);

        var fallback = lsp.GetProjectedDocument(editorCardUri);
        Assert.NotNull(fallback);
        Assert.True(fallback!.IsFallback);
        Assert.False(fallback.HeaderIncomplete);
        Assert.Equal("Market.Pages.Owner.EditorCard", fallback.ComponentFullName);
        Assert.Contains("public partial class EditorCard", fallback.Code, StringComparison.Ordinal);
        Assert.Contains("Copy", fallback.Code, StringComparison.Ordinal);
        Assert.Contains("Saving", fallback.Code, StringComparison.Ordinal);
        Assert.Contains("OnSave", fallback.Code, StringComparison.Ordinal);
    }

    // =========================================================================
    // 6. Full Framed Stdio JSON-RPC Round-Trip via Program.RunAsync
    // =========================================================================

    [Fact]
    public async Task StdioJsonRpc_InteropSession_RoundTripsCapabilitiesProjectedChangedMapPositionReferencesAndWatchedFiles()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"wowui-lsp-stdio-interop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        try
        {
            var editorCardPath = Path.Combine(tmpDir, "EditorCard.wowui");
            var ownerPagePath = Path.Combine(tmpDir, "OwnerPage.cs");
            var dynamicTagPath = Path.Combine(tmpDir, "DynamicTag.wowui");

            const string editorCardSrc = """
                @namespace Market.Stdio;

                @component EditorCard(string Title) {
                    return (
                        <div class="box">
                            <text>{Title}</text>
                            <DynamicTag Label={Title} />
                        </div>
                    );
                }
                """;

            const string ownerPageSrc = """
                using WowUI.Controls;

                namespace Market.Stdio;

                public sealed class OwnerPage : DeclarativeComponent
                {
                    protected override UiNode Render() =>
                        Ui.Component(() => new EditorCard { Title = "Hello" });
                }
                """;

            const string dynamicTagSrc = """
                @namespace Market.Stdio;

                @component DynamicTag(string Label) {
                    return (<text>{Label}</text>);
                }
                """;

            File.WriteAllText(editorCardPath, editorCardSrc);
            File.WriteAllText(ownerPagePath, ownerPageSrc);
            File.WriteAllText(dynamicTagPath, dynamicTagSrc);

            var editorCardUri = new Uri(editorCardPath).AbsoluteUri;
            var ownerPageUri = new Uri(ownerPagePath).AbsoluteUri;
            var dynamicTagUri = new Uri(dynamicTagPath).AbsoluteUri;

            // Precompute exact projected coordinate for the deterministic toSource request
            var exprPos = FindPosition(editorCardSrc, "{Title}", 1);
            var probeService = new WowUiLanguageService();
            probeService.OpenDocument(editorCardUri, editorCardSrc, version: 1);
            var expectedProjPos = probeService.MapPosition(editorCardUri, exprPos, "toProjected");
            Assert.NotNull(expectedProjPos);

            var dynamicTagPos = FindPosition(editorCardSrc, "<DynamicTag", 3);
            var compDeclPos = FindPosition(editorCardSrc, "@component EditorCard(", "@component ".Length + 2);

            var reqStream = new MemoryStream();
            void Enqueue(string json)
            {
                var body = Encoding.UTF8.GetBytes(json);
                var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
                reqStream.Write(header);
                reqStream.Write(body);
            }

            var cardUriJson = JsonSerializer.Serialize(editorCardUri);
            var cardSrcJson = JsonSerializer.Serialize(editorCardSrc);
            var ownerUriJson = JsonSerializer.Serialize(ownerPageUri);
            var ownerSrcJson = JsonSerializer.Serialize(ownerPageSrc);
            var dynUriJson = JsonSerializer.Serialize(dynamicTagUri);
            var projUriJson = JsonSerializer.Serialize(expectedProjPos!.Uri);

            // Omit rootUri on initialize so DynamicTag.wowui is ONLY discovered after workspace/didChangeWatchedFiles!
            Enqueue("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
            Enqueue("""{"jsonrpc":"2.0","method":"initialized","params":{}}""");
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":{cardUriJson},\"languageId\":\"wowui\",\"version\":1,\"text\":{cardSrcJson}}}}}}}");
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":{ownerUriJson},\"languageId\":\"csharp\",\"version\":1,\"text\":{ownerSrcJson}}}}}}}");
            // Definition BEFORE workspace/didChangeWatchedFiles -> null
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/definition\",\"params\":{{\"textDocument\":{{\"uri\":{cardUriJson}}},\"position\":{{\"line\":{dynamicTagPos.Line},\"character\":{dynamicTagPos.Character}}}}}}}");
            // Notify server that DynamicTag.wowui was created on disk
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"workspace/didChangeWatchedFiles\",\"params\":{{\"changes\":[{{\"uri\":{dynUriJson},\"type\":1}}]}}}}");
            // Definition AFTER workspace/didChangeWatchedFiles -> resolves to DynamicTag.wowui!
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"textDocument/definition\",\"params\":{{\"textDocument\":{{\"uri\":{cardUriJson}}},\"position\":{{\"line\":{dynamicTagPos.Line},\"character\":{dynamicTagPos.Character}}}}}}}");
            // Cross-language textDocument/references
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"textDocument/references\",\"params\":{{\"textDocument\":{{\"uri\":{cardUriJson}}},\"position\":{{\"line\":{compDeclPos.Line},\"character\":{compDeclPos.Character}}},\"context\":{{\"includeDeclaration\":true}}}}}}");
            // wowui/mapPosition toProjected & toSource
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"wowui/mapPosition\",\"params\":{{\"uri\":{cardUriJson},\"position\":{{\"line\":{exprPos.Line},\"character\":{exprPos.Character}}},\"direction\":\"toProjected\"}}}}");
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"wowui/mapPosition\",\"params\":{{\"uri\":{projUriJson},\"position\":{{\"line\":{expectedProjPos.Position.Line},\"character\":{expectedProjPos.Position.Character}}},\"direction\":\"toSource\"}}}}");
            // didClose emits projectedDocumentChanged with null code
            Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didClose\",\"params\":{{\"textDocument\":{{\"uri\":{cardUriJson}}}}}}}");
            Enqueue("""{"jsonrpc":"2.0","id":7,"method":"shutdown","params":null}""");
            Enqueue("""{"jsonrpc":"2.0","method":"exit","params":null}""");

            reqStream.Position = 0;
            var resStream = new MemoryStream();
            var exitCode = await Program.RunAsync(reqStream, resStream, new WowUiLanguageService());
            Assert.Equal(0, exitCode);

            var messages = ParseFramedMessages(resStream.ToArray());

            // 1. initialize advertises referencesProvider: true
            var initRes = FindResponse(messages, 1);
            var caps = initRes.GetProperty("result").GetProperty("capabilities");
            Assert.True(caps.GetProperty("referencesProvider").GetBoolean());
            Assert.Equal(2, caps.GetProperty("textDocumentSync").GetInt32());

            // 2. wowui/projectedDocumentChanged notifications pushed on didOpen, watchedFiles refresh, and didClose (code: null)
            var projNotifications = messages
                .Where(m => m.TryGetProperty("method", out var meth) && meth.GetString() == "wowui/projectedDocumentChanged")
                .ToList();
            Assert.True(projNotifications.Count >= 3, $"Expected >= 3 projectedDocumentChanged notifications, got {projNotifications.Count}.");
            Assert.Contains(projNotifications, n =>
                SameUri(n.GetProperty("params").GetProperty("sourceUri").GetString(), editorCardUri) &&
                n.GetProperty("params").GetProperty("code").ValueKind == JsonValueKind.String &&
                n.GetProperty("params").GetProperty("code").GetString()!.Contains("public partial class EditorCard", StringComparison.Ordinal));
            Assert.Contains(projNotifications, n =>
                SameUri(n.GetProperty("params").GetProperty("sourceUri").GetString(), editorCardUri) &&
                n.GetProperty("params").GetProperty("code").ValueKind == JsonValueKind.Null);

            // 3. workspace/didChangeWatchedFiles dynamically indexed DynamicTag.wowui
            var defBeforeWatch = FindResponse(messages, 2);
            Assert.Equal(JsonValueKind.Null, defBeforeWatch.GetProperty("result").ValueKind);

            var defAfterWatch = FindResponse(messages, 3);
            Assert.True(SameUri(defAfterWatch.GetProperty("result").GetProperty("uri").GetString(), dynamicTagUri));

            // 4. textDocument/references finds both EditorCard.wowui and OwnerPage.cs
            var refsRes = FindResponse(messages, 4).GetProperty("result");
            Assert.Equal(JsonValueKind.Array, refsRes.ValueKind);
            var refUris = refsRes.EnumerateArray().Select(el => el.GetProperty("uri").GetString()).ToList();
            Assert.Contains(refUris, u => SameUri(u, editorCardUri));
            Assert.Contains(refUris, u => SameUri(u, ownerPageUri));

            // 5. wowui/mapPosition round-trips toProjected <-> toSource
            var toProjRes = FindResponse(messages, 5).GetProperty("result");
            Assert.True(SameUri(toProjRes.GetProperty("uri").GetString(), expectedProjPos.Uri));
            Assert.Equal(expectedProjPos.Position.Line, toProjRes.GetProperty("position").GetProperty("line").GetInt32());
            Assert.Equal("template-expression", toProjRes.GetProperty("kind").GetString());

            var toSrcRes = FindResponse(messages, 6).GetProperty("result");
            Assert.True(SameUri(toSrcRes.GetProperty("uri").GetString(), editorCardUri));
            Assert.Equal(exprPos.Line, toSrcRes.GetProperty("position").GetProperty("line").GetInt32());

            // 6. Clean shutdown
            Assert.Equal(JsonValueKind.Null, FindResponse(messages, 7).GetProperty("result").ValueKind);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, recursive: true);
            }
        }
    }

    [Fact]
    public void FrameworkBaseClassProperties_ArcComponentBaseInheritedAcrossPeAndSubclasses_NoFalseWOW029AndPreservesSlotAndInternalChecks()
    {
        var arcDesignDll = typeof(WowUI.ArcDesign.ArcTextarea).Assembly.Location;
        var wowCoreDll = typeof(WowUI.Core.WowComponent).Assembly.Location;
        Assert.True(File.Exists(arcDesignDll), $"Expected compiled ArcDesign assembly at {arcDesignDll}.");
        Assert.True(File.Exists(wowCoreDll), $"Expected compiled WowUI.Core assembly at {wowCoreDll}.");

        var lsp = new WowUiLanguageService();
        Assert.True(lsp.IndexMetadataAssembly(wowCoreDll));
        Assert.True(lsp.IndexMetadataAssembly(arcDesignDll));

        // Pure C# subclass of generic ArcSelect<int> (multi-hop: SettingsIndexSelect -> ArcSelect<T> -> ArcComponentBase -> WowComponent)
        const string selectSubCs = """
            using WowUI.ArcDesign;
            namespace Demo.Settings;
            public sealed class SettingsIndexSelect : ArcSelect<int> { }
            """;
        var selectSubUri = VirtualUri("inherited/SettingsIndexSelect.cs");
        lsp.OpenDocument(selectSubUri, selectSubCs, version: 1);

        // .wowui component inheriting ArcComponentBase with a named slot to confirm WOW030 still works
        const string customCardWow = """
            @namespace Demo.Settings;
            @inherits ArcComponentBase
            @using WowUI.ArcDesign;

            @component CustomArcCard(string Heading = "") {
                return (
                    <div>
                        <slot name="header" />
                        <text>{Heading}</text>
                    </div>
                );
            }
            """;
        var customCardUri = VirtualUri("inherited/CustomArcCard.wowui");
        lsp.OpenDocument(customCardUri, customCardWow, version: 1);

        const string pageWow = """
            @namespace Demo.Settings;
            @using WowUI.ArcDesign;

            @component HostPage() {
                return (
                    <div>
                        <ArcTextarea Value="hello" AriaLabel="Composer" AriaHelpText="Enter prompt" AriaHidden={false} />
                        <ArcNumberField Value={1m} AriaLabel="Port" AriaHelpText="TCP port" />
                        <SettingsIndexSelect Value={0} AriaLabel="Position" AriaHelpText="Tab bar" />
                        <CustomArcCard Heading="Info" AriaLabel="Card">
                            <text slot="header">H</text>
                            <text slot="unknown_slot">Bad</text>
                        </CustomArcCard>
                        <ArcTextarea ActiveStyleSheet={null} AriaLabell="Typo" />
                        <ArcTextarea  />
                    </div>
                );
            }
            """;
        var pageUri = VirtualUri("inherited/HostPage.wowui");
        var diags = lsp.OpenDocument(pageUri, pageWow, version: 1);

        // Valid inherited ArcComponentBase properties produce ZERO WOW029 diagnostics.
        Assert.DoesNotContain(diags, d => d.Code == "WOW029" && d.Message.Contains("'AriaLabel'", StringComparison.Ordinal));
        Assert.DoesNotContain(diags, d => d.Code == "WOW029" && d.Message.Contains("'AriaHelpText'", StringComparison.Ordinal));
        Assert.DoesNotContain(diags, d => d.Code == "WOW029" && d.Message.Contains("'AriaHidden'", StringComparison.Ordinal));

        // Framework-internal inherited property ActiveStyleSheet is still rejected as WOW029.
        Assert.Contains(diags, d =>
            d.Code == "WOW029" &&
            d.Message.Contains("ActiveStyleSheet", StringComparison.Ordinal) &&
            d.Message.Contains("Framework-internal", StringComparison.OrdinalIgnoreCase));

        // Genuine typo still produces WOW029 with a suggestion pointing to inherited AriaLabel.
        Assert.Contains(diags, d =>
            d.Code == "WOW029" &&
            d.Message.Contains("Unknown parameter 'AriaLabell' on component 'ArcTextarea'", StringComparison.Ordinal) &&
            d.Message.Contains("AriaLabel", StringComparison.Ordinal));

        // Traversing ArcComponentBase/WowComponent must NOT break WOW030 named slot validation.
        Assert.Contains(diags, d =>
            d.Code == "WOW030" &&
            d.Message.Contains("unknown_slot", StringComparison.Ordinal));

        // Attribute completion on <ArcTextarea  /> includes inherited ArcComponentBase parameters.
        var compPos = FindPosition(pageWow, "<ArcTextarea  />", "<ArcTextarea ".Length);
        var completions = lsp.GetCompletions(pageUri, compPos);
        Assert.Contains(completions, c => c.Label == "AriaLabel");
        Assert.Contains(completions, c => c.Label == "AriaHelpText");
        Assert.Contains(completions, c => c.Label == "Config");
        Assert.DoesNotContain(completions, c => c.Label == "ActiveStyleSheet");
    }

    [Fact]
    public void FrameworkBaseClassProperties_AntAdmXWeb3AndChartsBases_InheritedParametersAcceptedAndTyposRejected()
    {
        var assemblies = new[]
        {
            typeof(WowUI.Core.WowComponent).Assembly.Location,
            typeof(WowUI.Controls.DeclarativeComponent).Assembly.Location,
            typeof(WowUI.AntDesign.AntComponentBase).Assembly.Location,
            typeof(WowUI.AntDesign.Mobile.AdmAvatar).Assembly.Location,
            typeof(WowUI.AntDesign.X.XAttachments).Assembly.Location,
            typeof(WowUI.AntDesign.Web3.Web3Connector).Assembly.Location,
            typeof(WowUI.AntDesign.Charts.DendrogramGraph).Assembly.Location
        };

        var lsp = new WowUiLanguageService();
        foreach (var dll in assemblies)
        {
            Assert.True(lsp.IndexMetadataAssembly(dll), $"Failed to index {dll}.");
        }

        const string pageWow = """
            @namespace Demo.Bases;
            @using WowUI.AntDesign.Mobile;
            @using WowUI.AntDesign.X;
            @using WowUI.AntDesign.Web3;
            @using WowUI.AntDesign.Charts;

            @component HostPage() {
                return (
                    <div>
                        <AdmAvatar AriaLabel="Avatar" ClassName="a" AriaHidden={false} />
                        <XAttachments Config={null} />
                        <Web3Connector Config={null} />
                        <DendrogramGraph ShowGrid={true} OnElementClick={null} />
                        <DendrogramGraph HiddenSeries={null} />
                        <AdmAvatar AriaLabell="Typo" />
                    </div>
                );
            }
            """;
        var pageUri = VirtualUri("inherited-bases/HostPage.wowui");
        var diags = lsp.OpenDocument(pageUri, pageWow, version: 1);
        var wow029 = string.Join(" | ", diags.Where(d => d.Code == "WOW029").Select(d => d.Message));

        // AdmComponentBase / XDeclarativeComponentBase / Web3DeclarativeComponentBase / ChartCanvasBase writable props are valid parameters.
        foreach (var name in new[] { "'AriaLabel'", "'ClassName'", "'AriaHidden'", "'Config'", "'ShowGrid'", "'OnElementClick'" })
        {
            Assert.False(wow029.Contains(name, StringComparison.Ordinal), $"Unexpected WOW029 for {name}: {wow029}");
        }

        // ChartCanvasBase.HiddenSeries is get-only and must stay rejected; typos on Adm components still fail.
        Assert.Contains(diags, d => d.Code == "WOW029" && d.Message.Contains("'HiddenSeries'", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Code == "WOW029" && d.Message.Contains("'AriaLabell'", StringComparison.Ordinal));
    }

    [Fact]
    public void InheritedContractMembers_SameBaseReachedViaSimpleAndQualifiedNames_CollectedOnce()
    {
        var arcDesignDll = typeof(WowUI.ArcDesign.ArcTextarea).Assembly.Location;
        var wowCoreDll = typeof(WowUI.Core.WowComponent).Assembly.Location;

        var lsp = new WowUiLanguageService();
        Assert.True(lsp.IndexMetadataAssembly(wowCoreDll));
        Assert.True(lsp.IndexMetadataAssembly(arcDesignDll));

        // The .wowui @inherits names ArcComponentBase by its simple name while the code-behind partial
        // spells the same base fully qualified, so the walker reaches it twice.
        const string cardCs = """
            namespace Demo.Dedup;
            public partial class DedupCard : global::WowUI.ArcDesign.ArcComponentBase { }
            """;
        lsp.OpenDocument(VirtualUri("dedup/DedupCard.wowui.cs"), cardCs, version: 1);

        const string cardWow = """
            @namespace Demo.Dedup;
            @inherits ArcComponentBase
            @using WowUI.ArcDesign;

            @component DedupCard() {
                return (<div />);
            }
            """;
        var cardUri = VirtualUri("dedup/DedupCard.wowui");
        lsp.OpenDocument(cardUri, cardWow, version: 1);

        var service = typeof(WowUiLanguageService)
            .GetField("_workspace", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(lsp) as WorkspaceSymbolIndex;
        Assert.NotNull(service);
        Assert.True(service!.TryGet(cardUri, out var indexed));
        var contract = service.GetContractForWowDocument(indexed!);
        Assert.NotNull(contract);

        var ariaLabelCount = 0;
        for (var i = 0; i < contract!.CodeBehindMembers.Count; i++)
        {
            if (contract.CodeBehindMembers[i].Name == "AriaLabel") ariaLabelCount++;
        }
        Assert.Equal(1, ariaLabelCount);
        Assert.Contains(contract.Parameters, p => p.Name == "AriaLabel");
    }

    [Fact]
    public void InheritedContractMembers_QualifiedWowuiBase_ResolvesOnlyThatNamespace()
    {
        var lsp = new WowUiLanguageService();

        const string baseA = """
            @namespace Demo.A;
            @component SharedBase(string OnlyInA = "") {
                return (<div />);
            }
            """;
        const string baseB = """
            @namespace Demo.B;
            @component SharedBase(string OnlyInB = "") {
                return (<div />);
            }
            """;
        lsp.OpenDocument(VirtualUri("qualified/A/SharedBase.wowui"), baseA, version: 1);
        lsp.OpenDocument(VirtualUri("qualified/B/SharedBase.wowui"), baseB, version: 1);

        // Derived lives in Demo.A (and imports Demo.A) but explicitly inherits Demo.B.SharedBase.
        const string derived = """
            @namespace Demo.A;
            @inherits Demo.B.SharedBase
            @using Demo.A;

            @component Derived() {
                return (<div />);
            }
            """;
        lsp.OpenDocument(VirtualUri("qualified/A/Derived.wowui"), derived, version: 1);

        const string page = """
            @namespace Demo.A;

            @component Page() {
                return (
                    <div>
                        <Derived OnlyInB="ok" />
                        <Derived OnlyInA="wrong" />
                    </div>
                );
            }
            """;
        var diags = lsp.OpenDocument(VirtualUri("qualified/A/Page.wowui"), page, version: 1);

        Assert.DoesNotContain(diags, d => d.Code == "WOW029" && d.Message.Contains("'OnlyInB'", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Code == "WOW029" && d.Message.Contains("'OnlyInA'", StringComparison.Ordinal));
    }

    [Fact]
    public void DiscoverReferencedAssemblies_ManyThirdPartyDlls_KeepsWowUiAssembliesAndSkipsSatellites()
    {
        var projectDir = Path.Combine(Path.GetTempPath(), "wowui-lsp-discover-" + Guid.NewGuid().ToString("N"));
        var binDir = Path.Combine(projectDir, "bin", "Debug", "net11.0");
        Directory.CreateDirectory(Path.Combine(binDir, "zh-Hans"));
        try
        {
            File.WriteAllText(Path.Combine(projectDir, "Host.csproj"), "<Project />");
            // Third-party names sort before "WowUI." so a first-come cap would drop the framework assemblies.
            for (var i = 0; i < 80; i++)
            {
                File.WriteAllBytes(Path.Combine(binDir, $"Acme.Lib{i:D2}.dll"), []);
            }
            File.WriteAllBytes(Path.Combine(binDir, "WowUI.Core.dll"), []);
            File.WriteAllBytes(Path.Combine(binDir, "WowUI.ArcDesign.dll"), []);
            File.WriteAllBytes(Path.Combine(binDir, "zh-Hans", "Acme.Strings.resources.dll"), []);

            var found = AssemblyMetadataScanner.DiscoverReferencedAssemblies(projectDir);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in found) names.Add(Path.GetFileNameWithoutExtension(path));

            Assert.Contains("WowUI.Core", names);
            Assert.Contains("WowUI.ArcDesign", names);
            Assert.DoesNotContain("Acme.Strings.resources", names);
            Assert.True(found.Count < 82, $"Expected the per-project cap to apply, got {found.Count}.");
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void ReadAssemblyMetadata_BaseTypes_AreNamespaceQualified()
    {
        var arcDesignDll = typeof(WowUI.ArcDesign.ArcTextarea).Assembly.Location;
        var file = AssemblyMetadataScanner.ReadAssemblyMetadata(arcDesignDll);
        Assert.NotNull(file);

        IndexedCSharpType? arcBase = null;
        foreach (var t in file!.Types)
        {
            if (t.Name == "ArcComponentBase") { arcBase = t; break; }
        }
        Assert.NotNull(arcBase);
        Assert.Contains("WowUI.Core.WowComponent", arcBase!.BaseTypes);
    }

    private static List<JsonElement> ParseFramedMessages(byte[] bytes)
    {
        var list = new List<JsonElement>();
        var pos = 0;
        while (pos < bytes.Length)
        {
            var headerEnd = FindHeaderEnd(bytes, pos);
            Assert.True(headerEnd >= 0, "Malformed LSP framing in response stream.");
            var header = Encoding.ASCII.GetString(bytes, pos, headerEnd - pos);
            var contentLen = 0;
            foreach (var line in header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    contentLen = int.Parse(
                        line.Substring("Content-Length:".Length).Trim(),
                        CultureInfo.InvariantCulture);
                }
            }
            var bodyStart = headerEnd + 4;
            var bodyJson = Encoding.UTF8.GetString(bytes, bodyStart, contentLen);
            using var doc = JsonDocument.Parse(bodyJson);
            list.Add(doc.RootElement.Clone());
            pos = bodyStart + contentLen;
        }
        return list;
    }

    private static int FindHeaderEnd(byte[] bytes, int start)
    {
        for (var i = start; i + 3 < bytes.Length; i++)
        {
            if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }

    private static JsonElement FindResponse(List<JsonElement> messages, int id)
    {
        foreach (var msg in messages)
        {
            if (msg.TryGetProperty("id", out var idEl) &&
                idEl.ValueKind == JsonValueKind.Number &&
                idEl.GetInt32() == id)
            {
                return msg;
            }
        }
        throw new InvalidOperationException($"LSP response with id={id} was not received.");
    }
}
