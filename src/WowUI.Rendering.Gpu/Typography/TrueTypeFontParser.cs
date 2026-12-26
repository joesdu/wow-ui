using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Pure C#, zero-dependency OpenType / TrueType (<c>.ttf</c>, <c>.ttc</c>, <c>.otf</c>) binary font parser,
/// <c>COLR</c> (v0) + <c>CPAL</c> (v0) multi-layer color vector glyph compositor,
/// and 4x supersampled analytical scanline coverage glyph rasterizer.
/// Maps disk font files via OS-shared read-only <see cref="MemoryMappedFile"/> pages to avoid LOH copies.
/// </summary>
internal static class TrueTypeFontParser
{
    private const uint TagTtcf = 0x74746366u; // 'ttcf'
    private const uint TagSfntTrueType = 0x00010000u;
    private const uint TagSfntOtto = 0x4F54544Fu; // 'OTTO'
    private const uint TagSfntAppleTrue = 0x74727565u; // 'true'
    private const uint TagSfntTyp1 = 0x74797031u; // 'typ1'
    private const uint TagCmap = 0x636D6170u; // 'cmap'
    private const uint TagHead = 0x68656164u; // 'head'
    private const uint TagHhea = 0x68686561u; // 'hhea'
    private const uint TagHmtx = 0x686D7478u; // 'hmtx'
    private const uint TagMaxp = 0x6D617870u; // 'maxp'
    private const uint TagLoca = 0x6C6F6361u; // 'loca'
    private const uint TagGlyf = 0x676C7966u; // 'glyf'
    private const uint TagOs2 = 0x4F532F32u;  // 'OS/2'
    private const uint TagName = 0x6E616D65u; // 'name'
    private const uint TagPost = 0x706F7374u; // 'post'
    internal const uint TagColr = 0x434F4C52u; // 'COLR'
    internal const uint TagCpal = 0x4350414Cu; // 'CPAL'

    internal static readonly byte[] Gamma85Lut = BuildGammaLut();

    private static byte[] BuildGammaLut()
    {
        var lut = new byte[256];
        lut[0] = 0;
        lut[255] = 255;
        for (var i = 1; i < 255; i++)
        {
            var boosted = MathF.Pow(i / 255f, 0.85f) * 255f;
            lut[i] = (byte)Math.Clamp((int)MathF.Round(boosted), 0, 255);
        }
        return lut;
    }

    /// <summary>
    /// Fast zero-full-parse helper extracting the primary OpenType family name (Name ID 16 or Name ID 1)
    /// from an in-memory <c>.ttf</c>/<c>.ttc</c>/<c>.otf</c> buffer.
    /// </summary>
    public static bool TryReadFamilyName(ReadOnlySpan<byte> data, [NotNullWhen(true)] out string? familyName, int faceIndex = 0)
    {
        familyName = null;
        if (!TryResolveFaceDirectoryOffset(data, faceIndex, out var dirOffset))
        {
            return false;
        }

        if (!TryFindTable(data, dirOffset, TagName, out var nameOffset, out var nameLength))
        {
            return false;
        }

        var nameSpan = data.Slice(nameOffset, nameLength);
        return TryExtractFamilyFromNameTable(nameSpan, out familyName);
    }

    /// <summary>
    /// Fast disk helper reading only the OpenType header and <c>name</c> table via memory mapping to resolve the family name.
    /// </summary>
    public static unsafe bool TryReadFamilyNameFromFile(string filePath, [NotNullWhen(true)] out string? familyName, int faceIndex = 0)
    {
        familyName = null;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        using var mapped = MappedFontBuffer.TryOpen(filePath);
        if (mapped is null)
        {
            return false;
        }

        return TryReadFamilyName(mapped.AsSpan(), out familyName, faceIndex);
    }

    /// <summary>
    /// Returns the number of font faces contained in an OpenType/TrueType buffer:
    /// <c>numFonts</c> for a <c>ttcf</c> (<c>.ttc</c>) collection, <c>1</c> for a single-face SFNT (<c>.ttf</c>/<c>.otf</c>),
    /// or <c>0</c> if the header is invalid or truncated.
    /// </summary>
    public static int GetCollectionFaceCount(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return 0;
        }

        var tag = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (tag == TagTtcf)
        {
            if (data.Length < 16)
            {
                return 0;
            }

            var numFonts = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4));
            if (numFonts == 0u || numFonts > 65535u || 12UL + (ulong)numFonts * 4UL > (ulong)data.Length)
            {
                return 0;
            }

            return (int)numFonts;
        }

        if (tag is TagSfntTrueType or TagSfntOtto or TagSfntAppleTrue or TagSfntTyp1)
        {
            var numTables = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(4, 2));
            return numTables > 0 && 12 + numTables * 16 <= data.Length ? 1 : 0;
        }

        return 0;
    }

    public static bool TryOpenMemory(
        ReadOnlyMemory<byte> fontData,
        uint faceId,
        [NotNullWhen(true)] out TrueTypeFontFace? face,
        int faceIndex = 0)
    {
        face = null;
        if (fontData.Length < 12)
        {
            return false;
        }

        if (MemoryMarshalTryGetFullByteArray(fontData, out var backingArray))
        {
            return TrueTypeFontFace.TryParse(faceId, backingArray, mappedFile: null, faceIndex, out face);
        }

        var copy = fontData.ToArray();
        return TrueTypeFontFace.TryParse(faceId, copy, mappedFile: null, faceIndex, out face);
    }

    private static bool MemoryMarshalTryGetFullByteArray(ReadOnlyMemory<byte> memory, [NotNullWhen(true)] out byte[]? array)
    {
        if (MemoryMarshal.TryGetArray(memory, out var seg)
            && seg.Array is not null
            && seg.Offset == 0
            && seg.Count == seg.Array.Length)
        {
            array = seg.Array;
            return true;
        }

        array = null;
        return false;
    }

    public static bool TryOpenFile(
        string filePath,
        uint faceId,
        [NotNullWhen(true)] out TrueTypeFontFace? face,
        out long byteLength,
        int faceIndex = 0)
    {
        face = null;
        byteLength = 0L;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        var mapped = MappedFontBuffer.TryOpen(filePath);
        if (mapped is not null)
        {
            byteLength = mapped.ByteLength;
            if (TrueTypeFontFace.TryParse(faceId, managedBytes: null, mapped, faceIndex, out face))
            {
                return true;
            }

            mapped.Dispose();
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            byteLength = bytes.Length;
            return TrueTypeFontFace.TryParse(faceId, bytes, mappedFile: null, faceIndex, out face);
        }
        catch
        {
            return false;
        }
    }

    internal static bool TryResolveFaceDirectoryOffset(ReadOnlySpan<byte> data, int faceIndex, out int directoryOffset)
    {
        directoryOffset = 0;
        if (faceIndex < 0 || data.Length < 12)
        {
            return false;
        }

        var tag = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (tag == TagTtcf)
        {
            if (data.Length < 16)
            {
                return false;
            }

            var numFonts = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4));
            if (numFonts == 0u || (uint)faceIndex >= numFonts)
            {
                return false;
            }

            var entryPos = 12L + (long)faceIndex * 4L;
            if (entryPos + 4L > data.Length)
            {
                return false;
            }

            var faceOff = BinaryPrimitives.ReadUInt32BigEndian(data.Slice((int)entryPos, 4));
            if (faceOff > (uint)(data.Length - 12))
            {
                return false;
            }

            directoryOffset = (int)faceOff;
            return true;
        }

        if (faceIndex != 0)
        {
            return false;
        }

        directoryOffset = 0;
        return true;
    }

    internal static bool TryFindTable(
        ReadOnlySpan<byte> data,
        int directoryOffset,
        uint targetTag,
        out int tableOffset,
        out int tableLength)
    {
        tableOffset = 0;
        tableLength = 0;
        if (directoryOffset < 0 || directoryOffset + 12 > data.Length)
        {
            return false;
        }

        var numTables = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(directoryOffset + 4, 2));
        var recordsStart = directoryOffset + 12;
        var recordsEnd = recordsStart + numTables * 16;
        if (recordsEnd > data.Length)
        {
            return false;
        }

        for (var i = 0; i < numTables; i++)
        {
            var rec = data.Slice(recordsStart + i * 16, 16);
            var tag = BinaryPrimitives.ReadUInt32BigEndian(rec);
            if (tag != targetTag)
            {
                continue;
            }

            var off = BinaryPrimitives.ReadUInt32BigEndian(rec.Slice(8, 4));
            var len = BinaryPrimitives.ReadUInt32BigEndian(rec.Slice(12, 4));
            if (off > (uint)data.Length || len > (uint)data.Length - off)
            {
                return false;
            }

            tableOffset = (int)off;
            tableLength = (int)len;
            return true;
        }

        return false;
    }

    internal static bool TryExtractFamilyFromNameTable(ReadOnlySpan<byte> nameTable, [NotNullWhen(true)] out string? familyName)
    {
        familyName = null;
        if (nameTable.Length < 6)
        {
            return false;
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(nameTable.Slice(2, 2));
        var stringOffset = BinaryPrimitives.ReadUInt16BigEndian(nameTable.Slice(4, 2));
        var bestScore = -1;
        string? best = null;

        for (var i = 0; i < count; i++)
        {
            var recPos = 6 + i * 12;
            if (recPos + 12 > nameTable.Length)
            {
                break;
            }

            var rec = nameTable.Slice(recPos, 12);
            var platformId = BinaryPrimitives.ReadUInt16BigEndian(rec);
            var encodingId = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(2, 2));
            var languageId = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(4, 2));
            var nameId = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(6, 2));
            var length = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(8, 2));
            var offset = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(10, 2));

            // Name ID 16 = Typographic Family, Name ID 1 = Font Family
            if (nameId is not (16 or 1) || length == 0)
            {
                continue;
            }

            var strStart = stringOffset + offset;
            if (strStart < 0 || strStart + length > nameTable.Length)
            {
                continue;
            }

            var raw = nameTable.Slice(strStart, length);
            string? decoded = null;
            var score = nameId == 16 ? 100 : 50;

            if (platformId == 3 && encodingId is 1 or 10)
            {
                if ((length & 1) != 0)
                {
                    continue;
                }
                decoded = Encoding.BigEndianUnicode.GetString(raw);
                score += languageId == 0x0409 ? 30 : 20;
            }
            else if (platformId == 0)
            {
                if ((length & 1) != 0)
                {
                    continue;
                }
                decoded = Encoding.BigEndianUnicode.GetString(raw);
                score += 15;
            }
            else if (platformId == 1 && encodingId == 0)
            {
                decoded = Encoding.ASCII.GetString(raw);
                score += 5;
            }

            if (!string.IsNullOrWhiteSpace(decoded) && score > bestScore)
            {
                bestScore = score;
                best = decoded.Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(best))
        {
            return false;
        }

        familyName = best;
        return true;
    }

    internal sealed unsafe class MappedFontBuffer : IDisposable
    {
        private readonly MemoryMappedFile _mmf;
        private readonly MemoryMappedViewAccessor _view;
        private byte* _ptr;
        private readonly int _length;
        private bool _disposed;

        private MappedFontBuffer(MemoryMappedFile mmf, MemoryMappedViewAccessor view, byte* ptr, int length)
        {
            _mmf = mmf;
            _view = view;
            _ptr = ptr;
            _length = length;
        }

        public long ByteLength => _length;

        public ReadOnlySpan<byte> AsSpan() => _disposed || _ptr == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(_ptr, _length);

        public static MappedFontBuffer? TryOpen(string filePath)
        {
            FileStream? fs = null;
            MemoryMappedFile? mmf = null;
            MemoryMappedViewAccessor? view = null;
            byte* ptr = null;
            try
            {
                fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var len = fs.Length;
                if (len is <= 12L or > int.MaxValue)
                {
                    fs.Dispose();
                    return null;
                }

                mmf = MemoryMappedFile.CreateFromFile(
                    fs,
                    mapName: null,
                    capacity: 0L,
                    MemoryMappedFileAccess.Read,
                    HandleInheritability.None,
                    leaveOpen: false);
                fs = null;
                view = mmf.CreateViewAccessor(0L, len, MemoryMappedFileAccess.Read);
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
                if (ptr == null)
                {
                    view.Dispose();
                    mmf.Dispose();
                    return null;
                }

                return new MappedFontBuffer(mmf, view, ptr, (int)len);
            }
            catch
            {
                if (ptr != null && view is not null)
                {
                    view.SafeMemoryMappedViewHandle.ReleasePointer();
                }
                view?.Dispose();
                mmf?.Dispose();
                fs?.Dispose();
                return null;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_ptr != null)
            {
                _view.SafeMemoryMappedViewHandle.ReleasePointer();
                _ptr = null;
            }
            _view.Dispose();
            _mmf.Dispose();
        }
    }
}

/// <summary>
/// Parsed zero-copy OpenType/TrueType font face providing O(log N) <c>cmap</c> codepoint lookup,
/// O(1) <c>hmtx</c> advance metrics, simple &amp; compound <c>glyf</c> contour decoding, and
/// 4x supersampled analytical scanline alpha glyph rasterization.
/// </summary>
internal sealed class TrueTypeFontFace : IDisposable
{
    private const ushort CompoundArg1And2AreWords = 0x0001;
    private const ushort CompoundArgsAreXYValues = 0x0002;
    private const ushort CompoundWeHaveAScale = 0x0008;
    private const ushort CompoundMoreComponents = 0x0020;
    private const ushort CompoundWeHaveAnXYScale = 0x0040;
    private const ushort CompoundWeHaveATwoByTwo = 0x0080;
    private const int MaxCompoundDepth = 8;
    private const int MaxGlyphBitmapDimension = 256;

    private readonly byte[]? _managedBytes;
    private readonly TrueTypeFontParser.MappedFontBuffer? _mappedBuffer;

    private readonly int _hmtxOffset;
    private readonly int _hmtxLength;
    private readonly int _locaOffset;
    private readonly int _locaLength;
    private readonly int _glyfOffset;
    private readonly int _glyfLength;
    private readonly int _cmapFormat12Offset;
    private readonly int _cmapFormat12Length;
    private readonly int _cmapFormat4Offset;
    private readonly int _cmapFormat4Length;
    private readonly int _colrOffset;
    private readonly int _colrLength;
    private readonly int _cpalOffset;
    private readonly int _cpalLength;

    private readonly ushort _unitsPerEm;
    private readonly short _indexToLocFormat;
    private readonly ushort _numGlyphs;
    private readonly ushort _numHMetrics;
    private readonly short _ascentUnits;
    private readonly short _descentUnits;
    private readonly short _lineGapUnits;
    private readonly short _strikeoutPosUnits;
    private readonly short _strikeoutSizeUnits;
    private readonly short _underlinePosUnits;
    private readonly short _underlineSizeUnits;

    private bool _disposed;

    private readonly record struct ContourPoint(float X, float Y, bool OnCurve);
    private readonly record struct RasterEdge(float X0, float Y0, float X1, float Y1, int Winding);
    private readonly record struct ResolvedColorLayer(VectorPath Path, byte R, byte G, byte B, byte A);

    private TrueTypeFontFace(
        uint faceId,
        string familyName,
        byte[]? managedBytes,
        TrueTypeFontParser.MappedFontBuffer? mappedBuffer,
        ushort unitsPerEm,
        short indexToLocFormat,
        ushort numGlyphs,
        ushort numHMetrics,
        short ascentUnits,
        short descentUnits,
        short lineGapUnits,
        short strikeoutPosUnits,
        short strikeoutSizeUnits,
        short underlinePosUnits,
        short underlineSizeUnits,
        int hmtxOffset,
        int hmtxLength,
        int locaOffset,
        int locaLength,
        int glyfOffset,
        int glyfLength,
        int cmapFormat12Offset,
        int cmapFormat12Length,
        int cmapFormat4Offset,
        int cmapFormat4Length,
        int colrOffset,
        int colrLength,
        int cpalOffset,
        int cpalLength)
    {
        FaceId = faceId;
        FamilyName = familyName;
        _managedBytes = managedBytes;
        _mappedBuffer = mappedBuffer;
        _unitsPerEm = unitsPerEm;
        _indexToLocFormat = indexToLocFormat;
        _numGlyphs = numGlyphs;
        _numHMetrics = numHMetrics;
        _ascentUnits = ascentUnits;
        _descentUnits = descentUnits;
        _lineGapUnits = lineGapUnits;
        _strikeoutPosUnits = strikeoutPosUnits;
        _strikeoutSizeUnits = strikeoutSizeUnits;
        _underlinePosUnits = underlinePosUnits;
        _underlineSizeUnits = underlineSizeUnits;
        _hmtxOffset = hmtxOffset;
        _hmtxLength = hmtxLength;
        _locaOffset = locaOffset;
        _locaLength = locaLength;
        _glyfOffset = glyfOffset;
        _glyfLength = glyfLength;
        _cmapFormat12Offset = cmapFormat12Offset;
        _cmapFormat12Length = cmapFormat12Length;
        _cmapFormat4Offset = cmapFormat4Offset;
        _cmapFormat4Length = cmapFormat4Length;
        _colrOffset = colrOffset;
        _colrLength = colrLength;
        _cpalOffset = cpalOffset;
        _cpalLength = cpalLength;
    }

    public uint FaceId { get; }

    public string FamilyName { get; }

    public bool IsMemoryMapped => _mappedBuffer is not null;

    public bool HasColorTable => _colrLength >= 14 && _cpalLength >= 14;

    public ushort UnitsPerEm => _unitsPerEm;

    public short AscentUnits => _ascentUnits;

    public short DescentUnits => _descentUnits;

    public short LineGapUnits => _lineGapUnits;

    public short StrikeoutPositionUnits => _strikeoutPosUnits;

    public short StrikeoutSizeUnits => _strikeoutSizeUnits;

    public short UnderlinePositionUnits => _underlinePosUnits;

    public short UnderlineSizeUnits => _underlineSizeUnits;

    public bool HasTrueTypeOutlines => _glyfLength > 0 && _locaLength > 0;

    private ReadOnlySpan<byte> Data => _disposed
        ? ReadOnlySpan<byte>.Empty
        : (_managedBytes is not null ? _managedBytes : (_mappedBuffer is not null ? _mappedBuffer.AsSpan() : ReadOnlySpan<byte>.Empty));

    internal static bool TryParse(
        uint faceId,
        byte[]? managedBytes,
        TrueTypeFontParser.MappedFontBuffer? mappedFile,
        int faceIndex,
        [NotNullWhen(true)] out TrueTypeFontFace? face)
    {
        face = null;
        var data = managedBytes is not null ? managedBytes.AsSpan() : (mappedFile is not null ? mappedFile.AsSpan() : ReadOnlySpan<byte>.Empty);
        if (!TrueTypeFontParser.TryResolveFaceDirectoryOffset(data, faceIndex, out var dirOff))
        {
            return false;
        }

        if (!TrueTypeFontParser.TryFindTable(data, dirOff, 0x68656164u /* head */, out var headOff, out var headLen) || headLen < 54)
        {
            return false;
        }

        if (!TrueTypeFontParser.TryFindTable(data, dirOff, 0x68686561u /* hhea */, out var hheaOff, out var hheaLen) || hheaLen < 36)
        {
            return false;
        }

        if (!TrueTypeFontParser.TryFindTable(data, dirOff, 0x6D617870u /* maxp */, out var maxpOff, out var maxpLen) || maxpLen < 6)
        {
            return false;
        }

        if (!TrueTypeFontParser.TryFindTable(data, dirOff, 0x686D7478u /* hmtx */, out var hmtxOff, out var hmtxLen) || hmtxLen < 4)
        {
            return false;
        }

        if (!TrueTypeFontParser.TryFindTable(data, dirOff, 0x636D6170u /* cmap */, out var cmapOff, out var cmapLen) || cmapLen < 4)
        {
            return false;
        }

        var head = data.Slice(headOff, headLen);
        var unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(head.Slice(18, 2));
        if (unitsPerEm == 0)
        {
            unitsPerEm = 1000;
        }
        var indexToLocFormat = BinaryPrimitives.ReadInt16BigEndian(head.Slice(50, 2));

        var hhea = data.Slice(hheaOff, hheaLen);
        var ascent = BinaryPrimitives.ReadInt16BigEndian(hhea.Slice(4, 2));
        var descentRaw = BinaryPrimitives.ReadInt16BigEndian(hhea.Slice(6, 2));
        var descent = (short)Math.Abs((int)descentRaw);
        var lineGap = BinaryPrimitives.ReadInt16BigEndian(hhea.Slice(8, 2));
        var numHMetrics = BinaryPrimitives.ReadUInt16BigEndian(hhea.Slice(34, 2));
        if (numHMetrics == 0)
        {
            numHMetrics = 1;
        }

        var numGlyphs = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(maxpOff + 4, 2));

        var strikePos = (short)(ascent * 3 / 10);
        var strikeSize = (short)Math.Max(1, unitsPerEm / 18);
        if (TrueTypeFontParser.TryFindTable(data, dirOff, 0x4F532F32u /* OS/2 */, out var os2Off, out var os2Len) && os2Len >= 74)
        {
            var os2 = data.Slice(os2Off, os2Len);
            strikeSize = BinaryPrimitives.ReadInt16BigEndian(os2.Slice(26, 2));
            strikePos = BinaryPrimitives.ReadInt16BigEndian(os2.Slice(28, 2));
            if (strikeSize <= 0)
            {
                strikeSize = (short)Math.Max(1, unitsPerEm / 18);
            }

            if (ascent <= 0)
            {
                var typoAsc = BinaryPrimitives.ReadInt16BigEndian(os2.Slice(68, 2));
                var typoDesc = BinaryPrimitives.ReadInt16BigEndian(os2.Slice(70, 2));
                var typoGap = BinaryPrimitives.ReadInt16BigEndian(os2.Slice(72, 2));
                if (typoAsc > 0)
                {
                    ascent = typoAsc;
                    descent = (short)Math.Abs((int)typoDesc);
                    lineGap = typoGap;
                }
            }
        }

        var underlinePos = (short)(-(unitsPerEm / 10));
        var underlineSize = (short)Math.Max(1, unitsPerEm / 16);
        if (TrueTypeFontParser.TryFindTable(data, dirOff, 0x706F7374u /* post */, out var postOff, out var postLen) && postLen >= 12)
        {
            var post = data.Slice(postOff, postLen);
            var uPos = BinaryPrimitives.ReadInt16BigEndian(post.Slice(8, 2));
            var uThk = BinaryPrimitives.ReadInt16BigEndian(post.Slice(10, 2));
            if (uThk > 0)
            {
                underlinePos = uPos;
                underlineSize = uThk;
            }
        }

        _ = TrueTypeFontParser.TryFindTable(data, dirOff, 0x6C6F6361u /* loca */, out var locaOff, out var locaLen);
        _ = TrueTypeFontParser.TryFindTable(data, dirOff, 0x676C7966u /* glyf */, out var glyfOff, out var glyfLen);
        _ = TrueTypeFontParser.TryFindTable(data, dirOff, TrueTypeFontParser.TagColr, out var colrOff, out var colrLen);
        _ = TrueTypeFontParser.TryFindTable(data, dirOff, TrueTypeFontParser.TagCpal, out var cpalOff, out var cpalLen);

        var familyName = "OpenType";
        if (TrueTypeFontParser.TryFindTable(data, dirOff, 0x6E616D65u /* name */, out var nameOff, out var nameLen)
            && TrueTypeFontParser.TryExtractFamilyFromNameTable(data.Slice(nameOff, nameLen), out var parsedFamily))
        {
            familyName = parsedFamily;
        }

        LocateUnicodeCmapSubtables(
            data,
            cmapOff,
            cmapLen,
            out var fmt12Off,
            out var fmt12Len,
            out var fmt4Off,
            out var fmt4Len);
        if (fmt12Len == 0 && fmt4Len == 0)
        {
            return false;
        }

        if (ascent <= 0)
        {
            ascent = (short)(unitsPerEm * 4 / 5);
        }
        if (descent <= 0)
        {
            descent = (short)(unitsPerEm / 5);
        }

        face = new TrueTypeFontFace(
            faceId,
            familyName,
            managedBytes,
            mappedFile,
            unitsPerEm,
            indexToLocFormat,
            numGlyphs,
            numHMetrics,
            ascent,
            descent,
            Math.Max((short)0, lineGap),
            strikePos,
            strikeSize,
            underlinePos,
            underlineSize,
            hmtxOff,
            hmtxLen,
            locaOff,
            locaLen,
            glyfOff,
            glyfLen,
            fmt12Off,
            fmt12Len,
            fmt4Off,
            fmt4Len,
            colrOff,
            colrLen,
            cpalOff,
            cpalLen);
        return true;
    }

    public ushort MapCodePointToGlyphIndex(int codePoint)
    {
        if (codePoint < 0)
        {
            return 0;
        }

        var data = Data;
        if (data.IsEmpty)
        {
            return 0;
        }

        if (_cmapFormat12Length >= 16)
        {
            var gid12 = LookupCmapFormat12(data.Slice(_cmapFormat12Offset, _cmapFormat12Length), (uint)codePoint);
            if (gid12 != 0)
            {
                return gid12;
            }
        }

        if (codePoint <= 0xFFFF && _cmapFormat4Length >= 16)
        {
            return LookupCmapFormat4(data.Slice(_cmapFormat4Offset, _cmapFormat4Length), (ushort)codePoint);
        }

        return 0;
    }

    public ushort GetGlyphAdvanceUnits(ushort glyphIndex)
    {
        var data = Data;
        if (data.IsEmpty || _hmtxLength < 4)
        {
            return (ushort)(_unitsPerEm * 3 / 5);
        }

        var hmtx = data.Slice(_hmtxOffset, _hmtxLength);
        var metricIdx = glyphIndex < _numHMetrics ? glyphIndex : (_numHMetrics - 1);
        var bytePos = metricIdx * 4;
        if (bytePos + 2 > hmtx.Length)
        {
            return (ushort)(_unitsPerEm * 3 / 5);
        }

        return BinaryPrimitives.ReadUInt16BigEndian(hmtx.Slice(bytePos, 2));
    }

    public float GetGlyphAdvancePx(ushort glyphIndex, float fontSizePx)
        => GetGlyphAdvanceUnits(glyphIndex) * (fontSizePx / _unitsPerEm);

    public (float AscentPx, float DescentPx, float LineGapPx) GetVerticalMetricsPx(float fontSizePx)
    {
        var scale = fontSizePx / _unitsPerEm;
        return (_ascentUnits * scale, _descentUnits * scale, _lineGapUnits * scale);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="glyphId"/> has a <c>COLR</c> v0 multi-layer color glyph record
    /// paired with a valid <c>CPAL</c> color palette table.
    /// </summary>
    public bool HasColorGlyph(ushort glyphId)
    {
        if (!HasColorTable || glyphId == 0)
        {
            return false;
        }

        var data = Data;
        if (data.IsEmpty)
        {
            return false;
        }

        return TryFindColrV0BaseGlyph(data, glyphId, out _, out var numLayers) && numLayers > 0;
    }

    /// <summary>
    /// Rasterizes a <c>COLR</c> v0 + <c>CPAL</c> v0 multi-layer color vector glyph for <paramref name="codePoint"/>
    /// at <paramref name="pixelHeight"/> by composing each layer's 8-bit coverage mask from
    /// <see cref="GpuAnalyticPathRasterizer"/> with its <c>CPAL</c> RGBA color into premultiplied <c>RGBA8888</c>.
    /// </summary>
    public bool TryRasterizeColorGlyph(
        int codePoint,
        float pixelHeight,
        out byte[] premulRgbaPixels,
        out int width,
        out int height,
        out float bearingX,
        out float bearingY,
        out float advanceX)
        => TryRasterizeColorGlyph(
            MapCodePointToGlyphIndex(codePoint),
            pixelHeight,
            foregroundColorRgba: 0xFFFF_FFFFu,
            out premulRgbaPixels,
            out width,
            out height,
            out bearingX,
            out bearingY,
            out advanceX);

    internal bool TryRasterizeColorGlyph(
        ushort glyphId,
        float pixelHeight,
        uint foregroundColorRgba,
        out byte[] premulRgbaPixels,
        out int width,
        out int height,
        out float bearingX,
        out float bearingY,
        out float advanceX)
    {
        premulRgbaPixels = [];
        width = 0;
        height = 0;
        bearingX = 0f;
        bearingY = 0f;
        advanceX = 0f;

        if (!HasColorTable || !HasTrueTypeOutlines || glyphId == 0 || glyphId >= _numGlyphs || pixelHeight <= 0.5f)
        {
            return false;
        }

        var data = Data;
        if (data.IsEmpty)
        {
            return false;
        }

        if (!TryFindColrV0BaseGlyph(data, glyphId, out var firstLayerIndex, out var numLayers) || numLayers == 0)
        {
            return false;
        }

        var colr = data.Slice(_colrOffset, _colrLength);
        var layerRecordsOffset = BinaryPrimitives.ReadUInt32BigEndian(colr.Slice(8, 4));
        var totalLayerRecords = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(12, 2));
        if ((uint)firstLayerIndex + numLayers > totalLayerRecords
            || layerRecordsOffset + ((ulong)firstLayerIndex + numLayers) * 4UL > (ulong)colr.Length)
        {
            return false;
        }

        advanceX = GetGlyphAdvancePx(glyphId, pixelHeight);
        var scale = pixelHeight / _unitsPerEm;
        var transform = Matrix3x2.CreateScale(scale, -scale);

        var resolvedLayers = new List<ResolvedColorLayer>(numLayers);
        var scratchPoints = new List<ContourPoint>(64);
        var minX = float.PositiveInfinity;
        var minY = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var maxY = float.NegativeInfinity;

        for (var i = 0; i < numLayers; i++)
        {
            var recOff = (int)layerRecordsOffset + (firstLayerIndex + i) * 4;
            var layerGlyphId = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(recOff, 2));
            var paletteIndex = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(recOff + 2, 2));
            if (layerGlyphId >= _numGlyphs)
            {
                continue;
            }

            if (!TryResolveCpalColor(data, paletteIndex, foregroundColorRgba, out var r, out var g, out var b, out var a) || a == 0)
            {
                continue;
            }

            var pathBuilder = new VectorPathBuilder(16);
            if (!AppendGlyphVectorPath(
                    data,
                    layerGlyphId,
                    transform,
                    depth: 0,
                    pathBuilder,
                    scratchPoints,
                    ref minX,
                    ref minY,
                    ref maxX,
                    ref maxY))
            {
                continue;
            }

            var path = pathBuilder.Build();
            if (path.VerbCount > 0)
            {
                resolvedLayers.Add(new ResolvedColorLayer(path, r, g, b, a));
            }
        }

        if (resolvedLayers.Count == 0 || !float.IsFinite(minX) || !float.IsFinite(minY) || maxX <= minX || maxY <= minY)
        {
            return false;
        }

        var x0 = (int)MathF.Floor(minX);
        var y0 = (int)MathF.Floor(minY);
        var x1 = (int)MathF.Ceiling(maxX);
        var y1 = (int)MathF.Ceiling(maxY);

        var bmpW = Math.Clamp(x1 - x0, 1, MaxGlyphBitmapDimension);
        var bmpH = Math.Clamp(y1 - y0, 1, MaxGlyphBitmapDimension);
        var pixelCount = bmpW * bmpH;

        var dstRgba = new byte[pixelCount * 4];
        var layerMask = ArrayPool<byte>.Shared.Rent(pixelCount);
        var anyCoverage = false;

        try
        {
            var maskSpan = layerMask.AsSpan(0, pixelCount);
            for (var l = 0; l < resolvedLayers.Count; l++)
            {
                var layer = resolvedLayers[l];
                if (!GpuAnalyticPathRasterizer.RasterizeFill(
                        layer.Path,
                        bmpW,
                        bmpH,
                        scaleX: 1f,
                        scaleY: 1f,
                        offsetX: -x0,
                        offsetY: -y0,
                        VectorFillRule.NonZero,
                        maskSpan))
                {
                    continue;
                }

                anyCoverage = true;
                int lr = layer.R;
                int lg = layer.G;
                int lb = layer.B;
                int la = layer.A;

                for (var p = 0; p < pixelCount; p++)
                {
                    int cov = maskSpan[p];
                    if (cov == 0)
                    {
                        continue;
                    }

                    var sa = (la * cov + 127) / 255;
                    if (sa == 0)
                    {
                        continue;
                    }

                    var sr = (lr * sa + 127) / 255;
                    var sg = (lg * sa + 127) / 255;
                    var sb = (lb * sa + 127) / 255;
                    var di = p * 4;

                    if (sa == 255)
                    {
                        dstRgba[di] = (byte)sr;
                        dstRgba[di + 1] = (byte)sg;
                        dstRgba[di + 2] = (byte)sb;
                        dstRgba[di + 3] = 255;
                    }
                    else
                    {
                        var invSa = 255 - sa;
                        dstRgba[di] = (byte)Math.Min(255, sr + (dstRgba[di] * invSa + 127) / 255);
                        dstRgba[di + 1] = (byte)Math.Min(255, sg + (dstRgba[di + 1] * invSa + 127) / 255);
                        dstRgba[di + 2] = (byte)Math.Min(255, sb + (dstRgba[di + 2] * invSa + 127) / 255);
                        dstRgba[di + 3] = (byte)Math.Min(255, sa + (dstRgba[di + 3] * invSa + 127) / 255);
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(layerMask);
        }

        if (!anyCoverage)
        {
            return false;
        }

        premulRgbaPixels = dstRgba;
        width = bmpW;
        height = bmpH;
        bearingX = x0;
        bearingY = y0;
        return true;
    }

    private bool TryFindColrV0BaseGlyph(
        ReadOnlySpan<byte> data,
        ushort targetGlyphId,
        out ushort firstLayerIndex,
        out ushort numLayers)
    {
        firstLayerIndex = 0;
        numLayers = 0;

        if (_colrLength < 14)
        {
            return false;
        }

        var colr = data.Slice(_colrOffset, _colrLength);
        var version = BinaryPrimitives.ReadUInt16BigEndian(colr);
        if (version > 1)
        {
            return false;
        }

        var numBaseRecords = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(2, 2));
        if (numBaseRecords == 0)
        {
            return false;
        }

        var baseRecordsOff = BinaryPrimitives.ReadUInt32BigEndian(colr.Slice(4, 4));
        if (baseRecordsOff + (ulong)numBaseRecords * 6UL > (ulong)colr.Length)
        {
            return false;
        }

        var lo = 0;
        var hi = numBaseRecords - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            var recPos = (int)baseRecordsOff + mid * 6;
            var gid = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(recPos, 2));
            if (targetGlyphId < gid)
            {
                hi = mid - 1;
            }
            else if (targetGlyphId > gid)
            {
                lo = mid + 1;
            }
            else
            {
                firstLayerIndex = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(recPos + 2, 2));
                numLayers = BinaryPrimitives.ReadUInt16BigEndian(colr.Slice(recPos + 4, 2));
                return true;
            }
        }

        return false;
    }

    private bool TryResolveCpalColor(
        ReadOnlySpan<byte> data,
        ushort paletteIndex,
        uint foregroundColorRgba,
        out byte r,
        out byte g,
        out byte b,
        out byte a)
    {
        if (paletteIndex == 0xFFFF)
        {
            a = (byte)((foregroundColorRgba >> 24) & 0xFFu);
            r = (byte)((foregroundColorRgba >> 16) & 0xFFu);
            g = (byte)((foregroundColorRgba >> 8) & 0xFFu);
            b = (byte)(foregroundColorRgba & 0xFFu);
            return true;
        }

        r = 0;
        g = 0;
        b = 0;
        a = 0;
        if (_cpalLength < 14)
        {
            return false;
        }

        var cpal = data.Slice(_cpalOffset, _cpalLength);
        var version = BinaryPrimitives.ReadUInt16BigEndian(cpal);
        if (version > 1)
        {
            return false;
        }

        var numPaletteEntries = BinaryPrimitives.ReadUInt16BigEndian(cpal.Slice(2, 2));
        var numPalettes = BinaryPrimitives.ReadUInt16BigEndian(cpal.Slice(4, 2));
        var numColorRecords = BinaryPrimitives.ReadUInt16BigEndian(cpal.Slice(6, 2));
        var colorRecordsOff = BinaryPrimitives.ReadUInt32BigEndian(cpal.Slice(8, 4));
        if (numPalettes == 0 || paletteIndex >= numPaletteEntries)
        {
            return false;
        }

        var firstColorIndex = BinaryPrimitives.ReadUInt16BigEndian(cpal.Slice(12, 2));
        var recordIndex = (uint)firstColorIndex + paletteIndex;
        if (recordIndex >= numColorRecords || colorRecordsOff + ((ulong)recordIndex + 1UL) * 4UL > (ulong)cpal.Length)
        {
            return false;
        }

        // OpenType CPAL ColorRecord layout: Blue (+0), Green (+1), Red (+2), Alpha (+3)
        var entryOff = (int)colorRecordsOff + (int)recordIndex * 4;
        b = cpal[entryOff];
        g = cpal[entryOff + 1];
        r = cpal[entryOff + 2];
        a = cpal[entryOff + 3];
        return true;
    }

    private bool AppendGlyphVectorPath(
        ReadOnlySpan<byte> data,
        ushort glyphIndex,
        Matrix3x2 transform,
        int depth,
        VectorPathBuilder builder,
        List<ContourPoint> scratchPoints,
        ref float minX,
        ref float minY,
        ref float maxX,
        ref float maxY)
    {
        if (depth > MaxCompoundDepth || glyphIndex >= _numGlyphs)
        {
            return false;
        }

        if (!TryGetGlyphSlice(data, glyphIndex, out var glyphData))
        {
            return false;
        }

        if (glyphData.IsEmpty)
        {
            return true;
        }

        if (glyphData.Length < 10)
        {
            return false;
        }

        var numberOfContours = BinaryPrimitives.ReadInt16BigEndian(glyphData);
        if (numberOfContours >= 0)
        {
            return DecodeSimpleGlyphToVectorPath(
                glyphData,
                numberOfContours,
                transform,
                builder,
                scratchPoints,
                ref minX,
                ref minY,
                ref maxX,
                ref maxY);
        }

        var pos = 10;
        ushort flags;
        do
        {
            if (pos + 4 > glyphData.Length)
            {
                return false;
            }

            flags = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(pos, 2));
            var childGlyph = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(pos + 2, 2));
            pos += 4;

            float dx = 0f;
            float dy = 0f;
            if ((flags & CompoundArg1And2AreWords) != 0)
            {
                if (pos + 4 > glyphData.Length)
                {
                    return false;
                }
                if ((flags & CompoundArgsAreXYValues) != 0)
                {
                    dx = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2));
                    dy = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 2, 2));
                }
                pos += 4;
            }
            else
            {
                if (pos + 2 > glyphData.Length)
                {
                    return false;
                }
                if ((flags & CompoundArgsAreXYValues) != 0)
                {
                    dx = (sbyte)glyphData[pos];
                    dy = (sbyte)glyphData[pos + 1];
                }
                pos += 2;
            }

            float m11 = 1f, m12 = 0f, m21 = 0f, m22 = 1f;
            if ((flags & CompoundWeHaveAScale) != 0)
            {
                if (pos + 2 > glyphData.Length)
                {
                    return false;
                }
                m11 = m22 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2)) / 16384f;
                pos += 2;
            }
            else if ((flags & CompoundWeHaveAnXYScale) != 0)
            {
                if (pos + 4 > glyphData.Length)
                {
                    return false;
                }
                m11 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2)) / 16384f;
                m22 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 2, 2)) / 16384f;
                pos += 4;
            }
            else if ((flags & CompoundWeHaveATwoByTwo) != 0)
            {
                if (pos + 8 > glyphData.Length)
                {
                    return false;
                }
                m11 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2)) / 16384f;
                m12 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 2, 2)) / 16384f;
                m21 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 4, 2)) / 16384f;
                m22 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 6, 2)) / 16384f;
                pos += 8;
            }

            var combined = new Matrix3x2(m11, m12, m21, m22, dx, dy) * transform;
            _ = AppendGlyphVectorPath(
                data,
                childGlyph,
                combined,
                depth + 1,
                builder,
                scratchPoints,
                ref minX,
                ref minY,
                ref maxX,
                ref maxY);
        }
        while ((flags & CompoundMoreComponents) != 0);

        return true;
    }

    private static bool DecodeSimpleGlyphToVectorPath(
        ReadOnlySpan<byte> glyphData,
        int contourCount,
        Matrix3x2 transform,
        VectorPathBuilder builder,
        List<ContourPoint> contourPts,
        ref float minX,
        ref float minY,
        ref float maxX,
        ref float maxY)
    {
        if (contourCount == 0)
        {
            return true;
        }

        var endPtsStart = 10;
        var endPtsBytes = contourCount * 2;
        if (endPtsStart + endPtsBytes + 2 > glyphData.Length)
        {
            return false;
        }

        var lastEndPt = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(endPtsStart + (contourCount - 1) * 2, 2));
        var pointCount = lastEndPt + 1;
        var instrLenPos = endPtsStart + endPtsBytes;
        var instrLen = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(instrLenPos, 2));
        var pos = instrLenPos + 2 + instrLen;
        if (pos > glyphData.Length)
        {
            return false;
        }

        var flags = ArrayPool<byte>.Shared.Rent(pointCount);
        var xs = ArrayPool<int>.Shared.Rent(pointCount);
        var ys = ArrayPool<int>.Shared.Rent(pointCount);

        try
        {
            var fIdx = 0;
            while (fIdx < pointCount)
            {
                if (pos >= glyphData.Length)
                {
                    return false;
                }
                var flag = glyphData[pos++];
                flags[fIdx++] = flag;
                if ((flag & 0x08) != 0)
                {
                    if (pos >= glyphData.Length)
                    {
                        return false;
                    }
                    int repeat = glyphData[pos++];
                    while (repeat-- > 0 && fIdx < pointCount)
                    {
                        flags[fIdx++] = flag;
                    }
                }
            }

            var curX = 0;
            for (var i = 0; i < pointCount; i++)
            {
                var flag = flags[i];
                if ((flag & 0x02) != 0)
                {
                    if (pos >= glyphData.Length)
                    {
                        return false;
                    }
                    int dx = glyphData[pos++];
                    curX += (flag & 0x10) != 0 ? dx : -dx;
                }
                else if ((flag & 0x10) == 0)
                {
                    if (pos + 2 > glyphData.Length)
                    {
                        return false;
                    }
                    curX += BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2));
                    pos += 2;
                }
                xs[i] = curX;
            }

            var curY = 0;
            for (var i = 0; i < pointCount; i++)
            {
                var flag = flags[i];
                if ((flag & 0x04) != 0)
                {
                    if (pos >= glyphData.Length)
                    {
                        return false;
                    }
                    int dy = glyphData[pos++];
                    curY += (flag & 0x20) != 0 ? dy : -dy;
                }
                else if ((flag & 0x20) == 0)
                {
                    if (pos + 2 > glyphData.Length)
                    {
                        return false;
                    }
                    curY += BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2));
                    pos += 2;
                }
                ys[i] = curY;
            }

            var startPt = 0;
            for (var c = 0; c < contourCount; c++)
            {
                int endPt = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(endPtsStart + c * 2, 2));
                if (endPt < startPt || endPt >= pointCount)
                {
                    return false;
                }

                contourPts.Clear();
                for (var p = startPt; p <= endPt; p++)
                {
                    var v = Vector2.Transform(new Vector2(xs[p], ys[p]), transform);
                    if (v.X < minX) minX = v.X;
                    if (v.X > maxX) maxX = v.X;
                    if (v.Y < minY) minY = v.Y;
                    if (v.Y > maxY) maxY = v.Y;
                    contourPts.Add(new ContourPoint(v.X, v.Y, (flags[p] & 0x01) != 0));
                }

                EmitContourToVectorPath(contourPts, builder);
                startPt = endPt + 1;
            }

            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(ys);
            ArrayPool<int>.Shared.Return(xs);
            ArrayPool<byte>.Shared.Return(flags);
        }
    }

    private static void EmitContourToVectorPath(List<ContourPoint> pts, VectorPathBuilder builder)
    {
        var n = pts.Count;
        if (n < 2)
        {
            return;
        }

        Vector2 startPos;
        int firstIdx;
        if (pts[0].OnCurve)
        {
            startPos = new Vector2(pts[0].X, pts[0].Y);
            firstIdx = 1;
        }
        else if (pts[n - 1].OnCurve)
        {
            startPos = new Vector2(pts[n - 1].X, pts[n - 1].Y);
            firstIdx = 0;
        }
        else
        {
            startPos = new Vector2((pts[n - 1].X + pts[0].X) * 0.5f, (pts[n - 1].Y + pts[0].Y) * 0.5f);
            firstIdx = 0;
        }

        builder.MoveTo(startPos.X, startPos.Y);
        var i = firstIdx;
        while (i < n)
        {
            var p = pts[i];
            if (p.OnCurve)
            {
                builder.LineTo(p.X, p.Y);
                i++;
            }
            else
            {
                var ctrl = new Vector2(p.X, p.Y);
                Vector2 end;
                if (i + 1 < n)
                {
                    var nextPt = pts[i + 1];
                    if (nextPt.OnCurve)
                    {
                        end = new Vector2(nextPt.X, nextPt.Y);
                        i += 2;
                    }
                    else
                    {
                        end = new Vector2((ctrl.X + nextPt.X) * 0.5f, (ctrl.Y + nextPt.Y) * 0.5f);
                        i += 1;
                    }
                }
                else
                {
                    end = startPos;
                    i += 1;
                }

                builder.QuadTo(ctrl.X, ctrl.Y, end.X, end.Y);
            }
        }

        builder.Close();
    }

    /// <summary>
    /// Rasterizes <paramref name="glyphIndex"/> at physical pixel size <paramref name="fontSizePhys"/> and fractional
    /// horizontal subpixel offset <paramref name="subpixelOffsetX"/> (<c>[0..0.75]</c>) into an 8-bit grayscale alpha bitmap.
    /// <paramref name="bearingLeftPx"/> and <paramref name="bearingTopPx"/> are relative to the glyph's baseline origin
    /// (<c>+Y</c> downward, so normal ascenders have negative <paramref name="bearingTopPx"/>).
    /// </summary>
    public bool TryRasterizeGlyph(
        ushort glyphIndex,
        float fontSizePhys,
        float subpixelOffsetX,
        out byte[] alphaPixels,
        out int width,
        out int height,
        out int bearingLeftPx,
        out int bearingTopPx)
    {
        alphaPixels = [];
        width = 0;
        height = 0;
        bearingLeftPx = 0;
        bearingTopPx = 0;

        if (!HasTrueTypeOutlines || fontSizePhys <= 0.5f || glyphIndex >= _numGlyphs)
        {
            return false;
        }

        var data = Data;
        if (data.IsEmpty)
        {
            return false;
        }

        var scale = fontSizePhys / _unitsPerEm;
        var transform = Matrix3x2.CreateScale(scale, -scale) * Matrix3x2.CreateTranslation(subpixelOffsetX, 0f);

        var edges = new List<RasterEdge>(32);
        var scratchPoints = new List<ContourPoint>(64);
        if (!AppendGlyphEdges(data, glyphIndex, transform, depth: 0, edges, scratchPoints))
        {
            return false;
        }

        if (edges.Count == 0)
        {
            // Legitimate empty-ink glyph (e.g., space U+0020)
            return true;
        }

        var minX = float.PositiveInfinity;
        var minY = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (e.X0 < minX) minX = e.X0;
            if (e.X1 < minX) minX = e.X1;
            if (e.X0 > maxX) maxX = e.X0;
            if (e.X1 > maxX) maxX = e.X1;
            if (e.Y0 < minY) minY = e.Y0;
            if (e.Y1 < minY) minY = e.Y1;
            if (e.Y0 > maxY) maxY = e.Y0;
            if (e.Y1 > maxY) maxY = e.Y1;
        }

        var x0 = (int)MathF.Floor(minX);
        var y0 = (int)MathF.Floor(minY);
        var x1 = (int)MathF.Ceiling(maxX);
        var y1 = (int)MathF.Ceiling(maxY);

        var bmpW = x1 - x0;
        var bmpH = y1 - y0;
        if (bmpW <= 0 || bmpH <= 0)
        {
            return true;
        }

        if (bmpW > MaxGlyphBitmapDimension) bmpW = MaxGlyphBitmapDimension;
        if (bmpH > MaxGlyphBitmapDimension) bmpH = MaxGlyphBitmapDimension;

        bearingLeftPx = x0;
        bearingTopPx = y0;
        width = bmpW;
        height = bmpH;
        alphaPixels = new byte[bmpW * bmpH];

        RasterizeScanlines4x(edges, x0, y0, bmpW, bmpH, alphaPixels);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _mappedBuffer?.Dispose();
    }

    private static void RasterizeScanlines4x(
        List<RasterEdge> edges,
        int originX,
        int originY,
        int width,
        int height,
        byte[] dstAlpha)
    {
        var rowAccum = ArrayPool<float>.Shared.Rent(width);
        var xHits = ArrayPool<(float X, int Winding)>.Shared.Rent(Math.Max(32, edges.Count + 4));
        var lut = TrueTypeFontParser.Gamma85Lut;

        try
        {
            for (var py = 0; py < height; py++)
            {
                Array.Clear(rowAccum, 0, width);

                for (var sub = 0; sub < 4; sub++)
                {
                    var scanY = originY + py + (sub + 0.5f) * 0.25f;
                    var hitCount = 0;

                    for (var eIdx = 0; eIdx < edges.Count; eIdx++)
                    {
                        var e = edges[eIdx];
                        if (scanY < e.Y0 || scanY >= e.Y1)
                        {
                            continue;
                        }

                        var t = (scanY - e.Y0) / (e.Y1 - e.Y0);
                        var ix = e.X0 + (e.X1 - e.X0) * t - originX;
                        if (hitCount == xHits.Length)
                        {
                            var grown = ArrayPool<(float X, int Winding)>.Shared.Rent(xHits.Length * 2);
                            Array.Copy(xHits, grown, hitCount);
                            ArrayPool<(float X, int Winding)>.Shared.Return(xHits);
                            xHits = grown;
                        }
                        xHits[hitCount++] = (ix, e.Winding);
                    }

                    if (hitCount < 2)
                    {
                        continue;
                    }

                    // Insertion sort (typically 2..10 intersections per scanline)
                    for (var i = 1; i < hitCount; i++)
                    {
                        var cur = xHits[i];
                        var j = i - 1;
                        while (j >= 0 && xHits[j].X > cur.X)
                        {
                            xHits[j + 1] = xHits[j];
                            j--;
                        }
                        xHits[j + 1] = cur;
                    }

                    var winding = 0;
                    var spanStart = 0f;
                    for (var i = 0; i < hitCount; i++)
                    {
                        var prevWinding = winding;
                        winding += xHits[i].Winding;
                        if (prevWinding == 0 && winding != 0)
                        {
                            spanStart = xHits[i].X;
                        }
                        else if (prevWinding != 0 && winding == 0)
                        {
                            AccumulateHorizontalSpan(rowAccum, width, spanStart, xHits[i].X);
                        }
                    }
                }

                var rowOff = py * width;
                for (var px = 0; px < width; px++)
                {
                    var cov = Math.Clamp(rowAccum[px] * 0.25f, 0f, 1f);
                    var linear = (int)MathF.Round(cov * 255f);
                    dstAlpha[rowOff + px] = lut[linear];
                }
            }
        }
        finally
        {
            ArrayPool<(float X, int Winding)>.Shared.Return(xHits);
            ArrayPool<float>.Shared.Return(rowAccum);
        }
    }

    private static void AccumulateHorizontalSpan(float[] rowAccum, int width, float x0, float x1)
    {
        var left = Math.Clamp(x0, 0f, width);
        var right = Math.Clamp(x1, 0f, width);
        if (right <= left)
        {
            return;
        }

        var firstPx = (int)MathF.Floor(left);
        var lastPx = (int)MathF.Floor(right);
        if (firstPx >= width)
        {
            return;
        }

        if (firstPx == lastPx)
        {
            rowAccum[firstPx] += right - left;
            return;
        }

        rowAccum[firstPx] += (firstPx + 1) - left;
        var fullEnd = Math.Min(lastPx, width);
        for (var px = firstPx + 1; px < fullEnd; px++)
        {
            rowAccum[px] += 1f;
        }
        if (lastPx < width)
        {
            rowAccum[lastPx] += right - lastPx;
        }
    }

    private bool AppendGlyphEdges(
        ReadOnlySpan<byte> data,
        ushort glyphIndex,
        Matrix3x2 transform,
        int depth,
        List<RasterEdge> edges,
        List<ContourPoint> scratchPoints)
    {
        if (depth > MaxCompoundDepth || glyphIndex >= _numGlyphs)
        {
            return false;
        }

        if (!TryGetGlyphSlice(data, glyphIndex, out var glyphData))
        {
            return false;
        }

        if (glyphData.IsEmpty)
        {
            return true;
        }

        if (glyphData.Length < 10)
        {
            return false;
        }

        var numberOfContours = BinaryPrimitives.ReadInt16BigEndian(glyphData);
        if (numberOfContours >= 0)
        {
            return DecodeSimpleGlyph(glyphData, numberOfContours, transform, edges, scratchPoints);
        }

        return DecodeCompoundGlyph(data, glyphData, transform, depth, edges, scratchPoints);
    }

    private bool TryGetGlyphSlice(ReadOnlySpan<byte> data, ushort glyphIndex, out ReadOnlySpan<byte> glyphSlice)
    {
        glyphSlice = ReadOnlySpan<byte>.Empty;
        var loca = data.Slice(_locaOffset, _locaLength);
        uint start;
        uint end;

        if (_indexToLocFormat == 0)
        {
            var pos = glyphIndex * 2;
            if (pos + 4 > loca.Length)
            {
                return false;
            }
            start = (uint)BinaryPrimitives.ReadUInt16BigEndian(loca.Slice(pos, 2)) * 2u;
            end = (uint)BinaryPrimitives.ReadUInt16BigEndian(loca.Slice(pos + 2, 2)) * 2u;
        }
        else
        {
            var pos = glyphIndex * 4;
            if (pos + 8 > loca.Length)
            {
                return false;
            }
            start = BinaryPrimitives.ReadUInt32BigEndian(loca.Slice(pos, 4));
            end = BinaryPrimitives.ReadUInt32BigEndian(loca.Slice(pos + 4, 4));
        }

        if (end <= start)
        {
            return true;
        }

        if (end > (uint)_glyfLength)
        {
            return false;
        }

        glyphSlice = data.Slice(_glyfOffset + (int)start, (int)(end - start));
        return true;
    }

    private static bool DecodeSimpleGlyph(
        ReadOnlySpan<byte> glyphData,
        int contourCount,
        Matrix3x2 transform,
        List<RasterEdge> edges,
        List<ContourPoint> contourPts)
    {
        if (contourCount == 0)
        {
            return true;
        }

        var endPtsStart = 10;
        var endPtsBytes = contourCount * 2;
        if (endPtsStart + endPtsBytes + 2 > glyphData.Length)
        {
            return false;
        }

        var lastEndPt = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(endPtsStart + (contourCount - 1) * 2, 2));
        var pointCount = lastEndPt + 1;
        var instrLenPos = endPtsStart + endPtsBytes;
        var instrLen = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(instrLenPos, 2));
        var pos = instrLenPos + 2 + instrLen;
        if (pos > glyphData.Length)
        {
            return false;
        }

        var flags = ArrayPool<byte>.Shared.Rent(pointCount);
        var xs = ArrayPool<int>.Shared.Rent(pointCount);
        var ys = ArrayPool<int>.Shared.Rent(pointCount);

        try
        {
            var fIdx = 0;
            while (fIdx < pointCount)
            {
                if (pos >= glyphData.Length)
                {
                    return false;
                }
                var flag = glyphData[pos++];
                flags[fIdx++] = flag;
                if ((flag & 0x08) != 0)
                {
                    if (pos >= glyphData.Length)
                    {
                        return false;
                    }
                    int repeat = glyphData[pos++];
                    while (repeat-- > 0 && fIdx < pointCount)
                    {
                        flags[fIdx++] = flag;
                    }
                }
            }

            var curX = 0;
            for (var i = 0; i < pointCount; i++)
            {
                var flag = flags[i];
                if ((flag & 0x02) != 0)
                {
                    if (pos >= glyphData.Length)
                    {
                        return false;
                    }
                    int dx = glyphData[pos++];
                    curX += (flag & 0x10) != 0 ? dx : -dx;
                }
                else if ((flag & 0x10) == 0)
                {
                    if (pos + 2 > glyphData.Length)
                    {
                        return false;
                    }
                    curX += BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2));
                    pos += 2;
                }
                xs[i] = curX;
            }

            var curY = 0;
            for (var i = 0; i < pointCount; i++)
            {
                var flag = flags[i];
                if ((flag & 0x04) != 0)
                {
                    if (pos >= glyphData.Length)
                    {
                        return false;
                    }
                    int dy = glyphData[pos++];
                    curY += (flag & 0x20) != 0 ? dy : -dy;
                }
                else if ((flag & 0x20) == 0)
                {
                    if (pos + 2 > glyphData.Length)
                    {
                        return false;
                    }
                    curY += BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2));
                    pos += 2;
                }
                ys[i] = curY;
            }

            var startPt = 0;
            for (var c = 0; c < contourCount; c++)
            {
                int endPt = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(endPtsStart + c * 2, 2));
                if (endPt < startPt || endPt >= pointCount)
                {
                    return false;
                }

                contourPts.Clear();
                for (var p = startPt; p <= endPt; p++)
                {
                    var v = Vector2.Transform(new Vector2(xs[p], ys[p]), transform);
                    contourPts.Add(new ContourPoint(v.X, v.Y, (flags[p] & 0x01) != 0));
                }

                EmitContourEdges(contourPts, edges);
                startPt = endPt + 1;
            }

            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(ys);
            ArrayPool<int>.Shared.Return(xs);
            ArrayPool<byte>.Shared.Return(flags);
        }
    }

    private static void EmitContourEdges(List<ContourPoint> pts, List<RasterEdge> edges)
    {
        var n = pts.Count;
        if (n < 2)
        {
            return;
        }

        // Determine starting on-curve point (inserting implicit midpoint if contour starts/ends off-curve)
        Vector2 startPos;
        int firstIdx;
        if (pts[0].OnCurve)
        {
            startPos = new Vector2(pts[0].X, pts[0].Y);
            firstIdx = 1;
        }
        else if (pts[n - 1].OnCurve)
        {
            startPos = new Vector2(pts[n - 1].X, pts[n - 1].Y);
            firstIdx = 0;
        }
        else
        {
            startPos = new Vector2((pts[n - 1].X + pts[0].X) * 0.5f, (pts[n - 1].Y + pts[0].Y) * 0.5f);
            firstIdx = 0;
        }

        var cur = startPos;
        var i = firstIdx;
        while (i < n)
        {
            var p = pts[i];
            if (p.OnCurve)
            {
                var next = new Vector2(p.X, p.Y);
                AddLineEdge(edges, cur, next);
                cur = next;
                i++;
            }
            else
            {
                var ctrl = new Vector2(p.X, p.Y);
                Vector2 end;
                if (i + 1 < n)
                {
                    var nextPt = pts[i + 1];
                    if (nextPt.OnCurve)
                    {
                        end = new Vector2(nextPt.X, nextPt.Y);
                        i += 2;
                    }
                    else
                    {
                        end = new Vector2((ctrl.X + nextPt.X) * 0.5f, (ctrl.Y + nextPt.Y) * 0.5f);
                        i += 1;
                    }
                }
                else
                {
                    end = startPos;
                    i += 1;
                }

                FlattenQuadraticBezier(edges, cur, ctrl, end);
                cur = end;
            }
        }

        if (Vector2.DistanceSquared(cur, startPos) > 1e-6f)
        {
            AddLineEdge(edges, cur, startPos);
        }
    }

    private static void FlattenQuadraticBezier(List<RasterEdge> edges, Vector2 p0, Vector2 p1, Vector2 p2)
    {
        // Deviation from chord midpoint determines adaptive segment count (4..8 steps)
        var midChord = (p0 + p2) * 0.5f;
        var dev = Vector2.Distance(p1, midChord);
        var steps = dev <= 0.35f ? 3 : (dev <= 1.5f ? 5 : 8);
        var inv = 1f / steps;
        var prev = p0;
        for (var s = 1; s <= steps; s++)
        {
            var t = s * inv;
            var omt = 1f - t;
            var pt = omt * omt * p0 + 2f * omt * t * p1 + t * t * p2;
            AddLineEdge(edges, prev, pt);
            prev = pt;
        }
    }

    private static void AddLineEdge(List<RasterEdge> edges, Vector2 a, Vector2 b)
    {
        if (MathF.Abs(a.Y - b.Y) < 1e-5f)
        {
            return;
        }

        if (a.Y < b.Y)
        {
            edges.Add(new RasterEdge(a.X, a.Y, b.X, b.Y, Winding: 1));
        }
        else
        {
            edges.Add(new RasterEdge(b.X, b.Y, a.X, a.Y, Winding: -1));
        }
    }

    private bool DecodeCompoundGlyph(
        ReadOnlySpan<byte> fontData,
        ReadOnlySpan<byte> glyphData,
        Matrix3x2 parentTransform,
        int depth,
        List<RasterEdge> edges,
        List<ContourPoint> scratchPoints)
    {
        var pos = 10;
        ushort flags;
        do
        {
            if (pos + 4 > glyphData.Length)
            {
                return false;
            }

            flags = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(pos, 2));
            var childGlyph = BinaryPrimitives.ReadUInt16BigEndian(glyphData.Slice(pos + 2, 2));
            pos += 4;

            float dx = 0f;
            float dy = 0f;
            if ((flags & CompoundArg1And2AreWords) != 0)
            {
                if (pos + 4 > glyphData.Length)
                {
                    return false;
                }
                if ((flags & CompoundArgsAreXYValues) != 0)
                {
                    dx = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2));
                    dy = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 2, 2));
                }
                pos += 4;
            }
            else
            {
                if (pos + 2 > glyphData.Length)
                {
                    return false;
                }
                if ((flags & CompoundArgsAreXYValues) != 0)
                {
                    dx = (sbyte)glyphData[pos];
                    dy = (sbyte)glyphData[pos + 1];
                }
                pos += 2;
            }

            float m11 = 1f, m12 = 0f, m21 = 0f, m22 = 1f;
            if ((flags & CompoundWeHaveAScale) != 0)
            {
                if (pos + 2 > glyphData.Length)
                {
                    return false;
                }
                m11 = m22 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2)) / 16384f;
                pos += 2;
            }
            else if ((flags & CompoundWeHaveAnXYScale) != 0)
            {
                if (pos + 4 > glyphData.Length)
                {
                    return false;
                }
                m11 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2)) / 16384f;
                m22 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 2, 2)) / 16384f;
                pos += 4;
            }
            else if ((flags & CompoundWeHaveATwoByTwo) != 0)
            {
                if (pos + 8 > glyphData.Length)
                {
                    return false;
                }
                m11 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos, 2)) / 16384f;
                m12 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 2, 2)) / 16384f;
                m21 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 4, 2)) / 16384f;
                m22 = BinaryPrimitives.ReadInt16BigEndian(glyphData.Slice(pos + 6, 2)) / 16384f;
                pos += 8;
            }

            var childLocal = new Matrix3x2(m11, m12, m21, m22, dx, dy);
            var combined = childLocal * parentTransform;
            _ = AppendGlyphEdges(fontData, childGlyph, combined, depth + 1, edges, scratchPoints);
        }
        while ((flags & CompoundMoreComponents) != 0);

        return true;
    }

    private static void LocateUnicodeCmapSubtables(
        ReadOnlySpan<byte> data,
        int cmapOffset,
        int cmapLength,
        out int fmt12Off,
        out int fmt12Len,
        out int fmt4Off,
        out int fmt4Len)
    {
        fmt12Off = 0;
        fmt12Len = 0;
        fmt4Off = 0;
        fmt4Len = 0;

        var cmap = data.Slice(cmapOffset, cmapLength);
        if (cmap.Length < 4)
        {
            return;
        }

        var numTables = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(2, 2));
        for (var i = 0; i < numTables; i++)
        {
            var recPos = 4 + i * 8;
            if (recPos + 8 > cmap.Length)
            {
                break;
            }

            var platformId = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(recPos, 2));
            var encodingId = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(recPos + 2, 2));
            var subOff = BinaryPrimitives.ReadUInt32BigEndian(cmap.Slice(recPos + 4, 4));
            if (subOff > (uint)(cmap.Length - 4))
            {
                continue;
            }

            var isUnicode = platformId == 0 || (platformId == 3 && encodingId is 1 or 10);
            if (!isUnicode)
            {
                continue;
            }

            var subPos = (int)subOff;
            var format = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(subPos, 2));
            if (format == 12 && subPos + 16 <= cmap.Length && fmt12Len == 0)
            {
                var subLen = BinaryPrimitives.ReadUInt32BigEndian(cmap.Slice(subPos + 4, 4));
                if (subLen >= 16u && subPos + subLen <= (uint)cmap.Length)
                {
                    fmt12Off = cmapOffset + subPos;
                    fmt12Len = (int)subLen;
                }
            }
            else if (format == 4 && subPos + 14 <= cmap.Length && fmt4Len == 0)
            {
                var subLen = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(subPos + 2, 2));
                if (subLen >= 16 && subPos + subLen <= cmap.Length)
                {
                    fmt4Off = cmapOffset + subPos;
                    fmt4Len = subLen;
                }
            }
        }
    }

    private static ushort LookupCmapFormat12(ReadOnlySpan<byte> subtable, uint codePoint)
    {
        if (subtable.Length < 16)
        {
            return 0;
        }

        var numGroups = BinaryPrimitives.ReadUInt32BigEndian(subtable.Slice(12, 4));
        var maxGroups = (uint)((subtable.Length - 16) / 12);
        if (numGroups > maxGroups)
        {
            numGroups = maxGroups;
        }

        var lo = 0;
        var hi = (int)numGroups - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            var gOff = 16 + mid * 12;
            var startChar = BinaryPrimitives.ReadUInt32BigEndian(subtable.Slice(gOff, 4));
            if (codePoint < startChar)
            {
                hi = mid - 1;
                continue;
            }

            var endChar = BinaryPrimitives.ReadUInt32BigEndian(subtable.Slice(gOff + 4, 4));
            if (codePoint > endChar)
            {
                lo = mid + 1;
                continue;
            }

            var startGlyph = BinaryPrimitives.ReadUInt32BigEndian(subtable.Slice(gOff + 8, 4));
            var gid = startGlyph + (codePoint - startChar);
            return gid <= ushort.MaxValue ? (ushort)gid : (ushort)0;
        }

        return 0;
    }

    private static ushort LookupCmapFormat4(ReadOnlySpan<byte> subtable, ushort codePoint)
    {
        if (subtable.Length < 16)
        {
            return 0;
        }

        var segCountX2 = BinaryPrimitives.ReadUInt16BigEndian(subtable.Slice(6, 2));
        var segCount = segCountX2 >> 1;
        if (segCount <= 0)
        {
            return 0;
        }

        var endCodesOff = 14;
        var startCodesOff = endCodesOff + segCountX2 + 2;
        var idDeltasOff = startCodesOff + segCountX2;
        var idRangeOffsetsOff = idDeltasOff + segCountX2;
        if (idRangeOffsetsOff + segCountX2 > subtable.Length)
        {
            return 0;
        }

        var lo = 0;
        var hi = segCount - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            var endCode = BinaryPrimitives.ReadUInt16BigEndian(subtable.Slice(endCodesOff + mid * 2, 2));
            if (codePoint > endCode)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (lo >= segCount)
        {
            return 0;
        }

        var startCode = BinaryPrimitives.ReadUInt16BigEndian(subtable.Slice(startCodesOff + lo * 2, 2));
        if (codePoint < startCode || codePoint == 0xFFFF)
        {
            return 0;
        }

        var idDelta = BinaryPrimitives.ReadInt16BigEndian(subtable.Slice(idDeltasOff + lo * 2, 2));
        var idRangeOffset = BinaryPrimitives.ReadUInt16BigEndian(subtable.Slice(idRangeOffsetsOff + lo * 2, 2));
        if (idRangeOffset == 0)
        {
            return unchecked((ushort)(codePoint + idDelta));
        }

        var glyphIdPos = idRangeOffsetsOff + lo * 2 + idRangeOffset + (codePoint - startCode) * 2;
        if (glyphIdPos + 2 > subtable.Length)
        {
            return 0;
        }

        var glyphId = BinaryPrimitives.ReadUInt16BigEndian(subtable.Slice(glyphIdPos, 2));
        return glyphId == 0 ? (ushort)0 : unchecked((ushort)(glyphId + idDelta));
    }
}
