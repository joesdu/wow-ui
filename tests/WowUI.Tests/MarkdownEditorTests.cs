using System.Text;
using WowUI.LiveMarkdown;
using Xunit;

namespace WowUI.Tests;

public sealed class MarkdownEditorTests
{
    [Fact]
    public void Parser_RecognizesCommonBlocksAndMermaid()
    {
        var parser = new MarkdownStreamingParser();
        parser.AppendChunk("# Title\n\nA **bold** and *em* [link](https://example.com).\n\n- [x] done\n- todo\n\n```mermaid\nflowchart LR\n A --> B\n```\n");
        parser.Complete();

        Assert.Collection(parser.Document.Blocks,
            b => Assert.IsType<MarkdownHeading>(b),
            b => Assert.IsType<MarkdownParagraph>(b),
            b => Assert.IsType<MarkdownList>(b),
            b => Assert.Equal("flowchart LR\n A --> B", Assert.IsType<MarkdownMermaidBlock>(b).Code));
        var list = Assert.IsType<MarkdownList>(parser.Document.Blocks[2]);
        Assert.True(list.Items[0].IsTask);
        Assert.True(list.Items[0].IsChecked);
    }

    [Fact]
    public void AppendChunk_PreservesPartialLineUntilCompletion()
    {
        var parser = new MarkdownStreamingParser();
        parser.AppendChunk("## Hel");
        Assert.Equal("## Hel", parser.Document.Source);
        Assert.IsType<MarkdownHeading>(Assert.Single(parser.Document.Blocks));
        parser.AppendChunk("lo\n");
        Assert.IsType<MarkdownHeading>(Assert.Single(parser.Document.Blocks));
    }

    [Fact]
    public async Task StreamingLoadsUtf8StreamAndAsyncChunks()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("[x](url)\n\n| A | B |\n| --- | ---: |\n| 1 | 2 |"));
        var parser = new MarkdownStreamingParser();
        await parser.LoadAsync(stream);
        Assert.Equal(2, parser.Document.Blocks.Count);
        Assert.IsType<MarkdownTable>(parser.Document.Blocks[1]);

        static async IAsyncEnumerable<string> Chunks()
        {
            yield return "hello ";
            await Task.Yield();
            yield return "world";
        }
        await parser.LoadAsync(Chunks());
        Assert.Contains("hello world", parser.Document.Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Xhsd_LoadRegisterAndHighlight_UsesAliasesAndExtensions()
    {
        const string json = "{\"name\":\"xlang\",\"aliases\":[\"xl\"],\"extensions\":[\".xlang\"],\"keywords\":[\"fun\",\"return\"],\"lineComments\":[\"//\"],\"blockComments\":[{\"start\":\"/*\",\"end\":\"*/\"}],\"strings\":[{\"start\":\"\\\"\",\"end\":\"\\\"\"}]}";
        var registry = new SyntaxDefinitionRegistry();
        var definition = registry.LoadXhsd(json);
        Assert.Equal("xlang", definition.Name);
        Assert.True(registry.TryGet("xl", out _));
        Assert.True(registry.TryGet(".xlang", out _));

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var loaded = await registry.LoadXhsdAsync(stream);
        Assert.Equal(definition.Name, loaded.Name);
        Assert.Equal(definition.Aliases.Count, loaded.Aliases.Count);
        Assert.Equal(definition.Aliases[0], loaded.Aliases[0]);
        var spans = new SyntaxHighlighter(registry).Highlight("xl", "fun value = 42; // note\n/* block */\n\"text\"");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Keyword && x.Text == "fun");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Number && x.Text == "42");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Comment && x.Text.StartsWith("//", StringComparison.Ordinal));
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Comment && x.Text.StartsWith("/*", StringComparison.Ordinal));
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.StringLiteral && x.Text == "\"text\"");
    }

    [Fact]
    public async Task StreamLoading_PreservesUtf8CodePointAcrossByteReads()
    {
        await using var stream = new OneByteReadStream(Encoding.UTF8.GetBytes("café 😀"));
        var parser = new MarkdownStreamingParser();
        await parser.LoadAsync(stream);
        Assert.Equal("café 😀", parser.Document.Source);
    }

    [Fact]
    public void UnknownLanguage_UsesGenericFallbackTokenization()
    {
        var spans = new SyntaxHighlighter(new SyntaxDefinitionRegistry()).Highlight("never-seen", "name = 123; // comment\n# hash comment\n\"value\"");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Identifier && x.Text == "name");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Number && x.Text == "123");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.Comment && x.Text == "// comment");
        Assert.Contains(spans, x => x.Kind == SyntaxTokenKind.StringLiteral && x.Text == "\"value\"");
    }

    [Fact]
    public void Editor_UsesTextEditModelAndReparsesEdits()
    {
        using var editor = new MarkdownEditor("before");
        editor.Text.SetText("# after");
        Assert.IsType<MarkdownHeading>(Assert.Single(editor.Document.Blocks));
        Assert.Equal("# after", editor.Text.Text);
    }

    private sealed class OneByteReadStream(byte[] data) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= data.Length) return 0;
            buffer[offset] = data[_position++];
            return 1;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= data.Length) return ValueTask.FromResult(0);
            buffer.Span[0] = data[_position++];
            return ValueTask.FromResult(1);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
