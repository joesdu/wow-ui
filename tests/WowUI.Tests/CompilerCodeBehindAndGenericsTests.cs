using WowUI.Compiler.Core;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerCodeBehindAndGenericsTests
{
    [Fact]
    public void ParserAndEmitter_InheritsDirective_GeneratesCustomBaseAndCodeBehindHooks()
    {
        const string source = """
            @namespace WowUI.AntDesign
            @inherits AntComponentBase
            @param string Title = "Hello"
            <template>
              <div class="box" state:disabled={IsDisabled} tabindex="0" boundary="repaint" onScroll={OnScrollBox}>
                <text>{Title}</text>
              </div>
            </template>
            <style scoped lang="less" token="AlertToken">
            .box {
              padding: 8px;
              background: {token.Alias.ColorBgContainer};
            }
            </style>
            """;

        var doc = WowUiParser.Parse("SampleAlert.wowui", source);
        Assert.Empty(doc.Diagnostics);
        Assert.Equal("AntComponentBase", doc.BaseType);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("public partial class SampleAlert : AntComponentBase", code, StringComparison.Ordinal);
        Assert.Contains("private ResolvedStyleSheet? RegisterGeneratedStyleSheet(NodeArena arena, in ResolvedTheme theme, in AlertToken token, StyleSheetCache cache, uint componentTokenHash = 0u)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }", code, StringComparison.Ordinal);
        Assert.Contains("partial void OnBuilding(ref ComponentMountContext ctx, ref global::WowUI.Core.DisposableBag disposables);", code, StringComparison.Ordinal);
        Assert.Contains("partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref global::WowUI.Core.DisposableBag disposables);", code, StringComparison.Ordinal);
        Assert.Contains("OnBuilding(ref ctx, ref disposables);", code, StringComparison.Ordinal);
        Assert.Contains("OnBuilt(ref ctx, __n0, ref disposables);", code, StringComparison.Ordinal);
        Assert.Contains("ElementStateFlags.Disabled", code, StringComparison.Ordinal);
        Assert.Contains(".SetTabIndex(__n0, 0);", code, StringComparison.Ordinal);
        Assert.Contains(".SetBoundaries(__n0, NodeBoundaryFlags.RepaintBoundary);", code, StringComparison.Ordinal);
        Assert.Contains("EventKind.Scroll", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ParserAndEmitter_TypeParamDirective_GeneratesGenericClassAndNonGenericStylesCompanion()
    {
        const string source = """
            @namespace WowUI.AntDesign
            @inherits AntComponentBase
            @typeparam TItem
            @typeparam TKey where TKey : notnull
            @param TItem? Selected
            <template>
              <div class="picker" style:rotate={Angle} style:borderColor={BorderHex} style:gap={GapPx}>
                <text>Item</text>
              </div>
            </template>
            <style scoped token="AliasToken">
            .picker {
              display: flex;
              flex-wrap: wrap;
              background: {token.ColorBgContainer};
            }
            </style>
            """;

        var doc = WowUiParser.Parse("SamplePicker.wowui", source);
        Assert.Empty(doc.Diagnostics);
        Assert.Equal(2, doc.TypeParams.Count);
        Assert.Equal("TItem", doc.TypeParams[0].Name);
        Assert.Null(doc.TypeParams[0].ConstraintClause);
        Assert.Equal("TKey", doc.TypeParams[1].Name);
        Assert.Equal("where TKey : notnull", doc.TypeParams[1].ConstraintClause);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("public static partial class SamplePickerStyles", code, StringComparison.Ordinal);
        Assert.Contains("public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register(\"WowUI.AntDesign.SamplePicker\");", code, StringComparison.Ordinal);
        Assert.Contains("public partial class SamplePicker<TItem, TKey> : AntComponentBase", code, StringComparison.Ordinal);
        Assert.Contains("where TKey : notnull", code, StringComparison.Ordinal);
        Assert.Contains("SamplePickerStyles.StyleKey.ScopeId", code, StringComparison.Ordinal);
        Assert.Contains("SamplePickerStyles.GenerateStyles", code, StringComparison.Ordinal);
        Assert.Contains("__SetStyleRotate", code, StringComparison.Ordinal);
        Assert.Contains("__SetStyleBorderColor", code, StringComparison.Ordinal);
        Assert.Contains("__SetStyleGap", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Parser_InvalidInheritsOrTypeParam_ReportsWOW003()
    {
        const string source = """
            @namespace Test.Ns
            @inherits 123BadType!
            @typeparam T badconstraint
            <template>
              <div />
            </template>
            """;

        var doc = WowUiParser.Parse("Broken.wowui", source);
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW003" && d.Message.Contains("@inherits", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW003" && d.Message.Contains("@typeparam", StringComparison.Ordinal));
    }

    [Fact]
    public void Parser_GenericImportAlias_IsAccepted()
    {
        const string source = """
            @namespace Test.Ns
            @import StringPicker = WowUI.AntDesign.AntSelect<string>
            <template>
              <StringPicker />
            </template>
            """;

        var doc = WowUiParser.Parse("Host.wowui", source);
        Assert.Empty(doc.Diagnostics);
        Assert.Single(doc.Imports);
        Assert.Equal("StringPicker", doc.Imports[0].Alias);
        Assert.Equal("WowUI.AntDesign.AntSelect<string>", doc.Imports[0].Target);
    }
}
