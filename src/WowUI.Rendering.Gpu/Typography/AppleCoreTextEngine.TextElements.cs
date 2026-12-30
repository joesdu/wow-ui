using System.Runtime.InteropServices;

namespace WowUI.Rendering.Gpu;

internal sealed unsafe partial class AppleCoreTextEngine
{
    private const int MaxShapedElements = 512;
    private readonly record struct ShapedElement(nint Line, uint Id, float Width);
    private readonly Dictionary<uint, Dictionary<string, ShapedElement>> _elements = [];
    private int _elementCount;

    private bool TryShapeElementLocked(ReadOnlySpan<char> text, CtFontInstance font, out ShapedElement element)
    {
        element = default;
        if (font.FontRef == 0) return false;
        if (!_elements.TryGetValue(font.FontId, out var entries))
        {
            entries = new(StringComparer.Ordinal);
            _elements.Add(font.FontId, entries);
        }
        if (entries.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(text, out element)) return true;

        nint str = 0, attributed = 0, fontKey = 0, line = 0;
        try
        {
            fixed (char* chars = text)
            {
                str = CFStringCreateWithCharacters(0, (ushort*)chars, text.Length);
            }
            attributed = CFAttributedStringCreateMutable(0, 0);
            // kCTFontAttributeName is the NSFont attribute of the attributed string.
            const string key = "NSFont";
            fixed (char* chars = key)
            {
                fontKey = CFStringCreateWithCharacters(0, (ushort*)chars, key.Length);
            }
            if (str == 0 || attributed == 0 || fontKey == 0) return false;
            CFAttributedStringReplaceString(attributed, default, str);
            CFAttributedStringSetAttribute(attributed, new CFRange(0, text.Length), fontKey, font.FontRef);
            line = CTLineCreateWithAttributedString(attributed);
            if (line == 0) return false;

            // A single atlas entry includes every positioned mark and fallback run in the line.
            var width = (float)CTLineGetTypographicBounds(line, 0, 0, 0);
            element = new ShapedElement(line, ++_nextFontId, width);
            entries.Add(text.ToString(), element);
            _elementCount++;
            line = 0;
            return true;
        }
        finally
        {
            ReleaseCf(ref line);
            ReleaseCf(ref fontKey);
            ReleaseCf(ref attributed);
            ReleaseCf(ref str);
        }
    }

    private void ClearShapedElementsLocked()
    {
        foreach (var entries in _elements.Values)
        {
            foreach (var element in entries.Values)
            {
                var line = element.Line;
                ReleaseCf(ref line);
            }
        }
        _elements.Clear();
        _elementCount = 0;
    }

    private static CGRect GetInkBounds(in StyledGlyphCluster cl, nint font, float scale)
    {
        if (cl.ShapedLine != 0)
        {
            const nuint useGlyphPathBounds = 1 << 3;
            var bounds = CTLineGetBoundsWithOptions(cl.ShapedLine, useGlyphPathBounds);
            return new CGRect(new CGPoint(bounds.Origin.X * scale, bounds.Origin.Y * scale),
                new CGSize(bounds.Size.Width * scale, bounds.Size.Height * scale));
        }
        var glyph = cl.GlyphId;
        CGRect box = default;
        _ = CTFontGetBoundingRectsForGlyphs(font, kCTFontOrientationDefault, &glyph, &box, 1);
        return box;
    }

    private static void DrawCluster(in StyledGlyphCluster cl, nint font, float scale, CGPoint position, nint context)
    {
        if (cl.ShapedLine != 0)
        {
            CGContextScaleCTM(context, scale, scale);
            CGContextSetTextPosition(context, position.X / scale, position.Y / scale);
            CTLineDraw(cl.ShapedLine, context);
            return;
        }
        var glyph = cl.GlyphId;
        CTFontDrawGlyphs(font, &glyph, &position, 1u, context);
    }

    [LibraryImport(CoreFoundationLib)]
    private static partial nint CFAttributedStringCreateMutable(nint allocator, nint maxLength);

    [LibraryImport(CoreFoundationLib)]
    private static partial void CFAttributedStringReplaceString(nint str, CFRange range, nint replacement);

    [LibraryImport(CoreFoundationLib)]
    private static partial void CFAttributedStringSetAttribute(nint str, CFRange range, nint key, nint value);

    [LibraryImport(CoreTextLib)]
    private static partial nint CTLineCreateWithAttributedString(nint str);

    [LibraryImport(CoreTextLib)]
    private static partial double CTLineGetTypographicBounds(nint line, nint ascent, nint descent, nint leading);

    [LibraryImport(CoreTextLib)]
    private static partial CGRect CTLineGetBoundsWithOptions(nint line, nuint options);

    [LibraryImport(CoreTextLib)]
    private static partial void CTLineDraw(nint line, nint context);

    [LibraryImport(CoreGraphicsLib)]
    private static partial void CGContextScaleCTM(nint context, double sx, double sy);

    [LibraryImport(CoreGraphicsLib)]
    private static partial void CGContextSetTextPosition(nint context, double x, double y);
}
