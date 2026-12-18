using System.Runtime.CompilerServices;
using WowUI.Style;

namespace WowUI.Lucide.Icons;

/// <summary>
/// Immutable, thread-safe, Native AOT friendly geometry descriptor for a single Lucide 24x24 vector icon.
/// Lazily parses SVG path data into GPU-cacheable <see cref="VectorPath"/> instances on first render so unused
/// icons incur zero parse cost and unreferenced icon classes are trimmed completely by ILLink / Native AOT.
/// </summary>
public sealed class LucideIconData
{
    /// <summary>Canonical Lucide square SVG viewBox dimension (<c>24</c>).</summary>
    public const float ViewBoxSize = 24f;

    /// <summary>Canonical Lucide default stroke width in viewBox units (<c>2</c>).</summary>
    public const float DefaultStrokeWidth = 2f;

    private const int ParseLockStripeMask = 31;
    private static readonly Lock[] s_parseLocks = CreateParseLocks();
    private static readonly NodeVectorPathSpec s_emptySpec = new([]);

    private VectorPath? _strokePath;
    private VectorPath? _filledStrokePath;
    private bool _filledStrokePathInitialized;
    private NodeVectorPathSpec? _defaultSpec;
    private ushort _cssClassAtom;

    /// <summary>
    /// Creates an immutable Lucide icon geometry descriptor from canonical 24x24 SVG path data.
    /// </summary>
    /// <param name="name">Canonical Lucide kebab-case icon name (for example <c>"house"</c> or <c>"brain-circuit"</c>).</param>
    /// <param name="strokePathData">Combined SVG path <c>d</c> commands for standard stroked (<c>fill="none"</c>) geometry.</param>
    /// <param name="filledStrokePathData">Optional combined SVG path <c>d</c> commands for elements with <c>fill="currentColor"</c> and stroke.</param>
    public LucideIconData(string name, string strokePathData, string? filledStrokePathData = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(strokePathData);

        Name = name;
        StrokePathData = strokePathData;
        FilledStrokePathData = string.IsNullOrWhiteSpace(filledStrokePathData) ? null : filledStrokePathData;
        HasFilledStrokeLayer = FilledStrokePathData is not null;
    }

    /// <summary>Canonical Lucide kebab-case icon identifier (for example <c>"house"</c>).</summary>
    public string Name { get; }

    /// <summary>Canonical 24x24 SVG path data for the primary stroked layer.</summary>
    public string StrokePathData { get; }

    /// <summary>Optional canonical 24x24 SVG path data for the secondary <c>fill="currentColor"</c> + stroke layer.</summary>
    public string? FilledStrokePathData { get; }

    /// <summary>True when this icon includes a secondary filled+stroked layer (<c>fill="currentColor"</c>).</summary>
    public bool HasFilledStrokeLayer { get; }

    /// <summary>Lazily interned <c>lucide-{name}</c> CSS class atom cached once per icon per process.</summary>
    internal ushort CssClassAtom
    {
        get
        {
            var atom = Volatile.Read(ref _cssClassAtom);
            if (atom != 0)
            {
                return atom;
            }

            atom = CssAtomRegistry.Intern("lucide-" + Name);
            Volatile.Write(ref _cssClassAtom, atom);
            return atom;
        }
    }

    /// <summary>
    /// Lazily parsed immutable <see cref="VectorPath"/> for <see cref="StrokePathData"/>.
    /// Parsed at most once per icon per process in a thread-safe manner.
    /// </summary>
    public VectorPath StrokePath
    {
        get
        {
            var cached = Volatile.Read(ref _strokePath);
            if (cached is not null)
            {
                return cached;
            }

            lock (GetInitLock())
            {
                cached = _strokePath;
                if (cached is null)
                {
                    cached = string.IsNullOrWhiteSpace(StrokePathData)
                        ? VectorPath.Empty
                        : VectorPath.ParseSvg(StrokePathData);
                    Volatile.Write(ref _strokePath, cached);
                }
                return cached;
            }
        }
    }

    /// <summary>
    /// Lazily parsed immutable <see cref="VectorPath"/> for <see cref="FilledStrokePathData"/>,
    /// or <see langword="null"/> when <see cref="HasFilledStrokeLayer"/> is <see langword="false"/>.
    /// Parsed at most once per icon per process in a thread-safe manner.
    /// </summary>
    public VectorPath? FilledStrokePath
    {
        get
        {
            if (!HasFilledStrokeLayer)
            {
                return null;
            }

            if (Volatile.Read(ref _filledStrokePathInitialized))
            {
                return _filledStrokePath;
            }

            lock (GetInitLock())
            {
                if (!_filledStrokePathInitialized)
                {
                    _filledStrokePath = VectorPath.ParseSvg(FilledStrokePathData);
                    Volatile.Write(ref _filledStrokePathInitialized, true);
                }
                return _filledStrokePath;
            }
        }
    }

    /// <summary>
    /// Cached default <see cref="NodeVectorPathSpec"/> configured with <see cref="DefaultStrokeWidth"/>,
    /// <c>currentColor</c> stroke inheritance, <c>none</c> primary fill, <see cref="VectorStrokeCap.Round"/>,
    /// and <see cref="VectorStrokeJoin.Round"/>.
    /// </summary>
    public NodeVectorPathSpec DefaultSpec
    {
        get
        {
            var cached = Volatile.Read(ref _defaultSpec);
            if (cached is not null)
            {
                return cached;
            }

            lock (GetInitLock())
            {
                cached = _defaultSpec;
                if (cached is null)
                {
                    cached = CreateSpecCore(
                        DefaultStrokeWidth,
                        strokeColor: null,
                        fillColor: null,
                        VectorStrokeCap.Round,
                        VectorStrokeJoin.Round);
                    Volatile.Write(ref _defaultSpec, cached);
                }
                return cached;
            }
        }
    }

    /// <summary>
    /// Builds a <see cref="NodeVectorPathSpec"/> configured with the requested stroke width, colors, cap, and join.
    /// Returns <see cref="DefaultSpec"/> directly with zero heap allocations when all arguments match Lucide defaults.
    /// </summary>
    public NodeVectorPathSpec BuildSpec(
        float strokeWidth,
        ColorRgba? strokeColor = null,
        ColorRgba? fillColor = null,
        VectorStrokeCap strokeCap = VectorStrokeCap.Round,
        VectorStrokeJoin strokeJoin = VectorStrokeJoin.Round)
    {
        var safeStrokeWidth = float.IsFinite(strokeWidth) && strokeWidth >= 0f
            ? strokeWidth
            : DefaultStrokeWidth;

        if (safeStrokeWidth == DefaultStrokeWidth
            && !strokeColor.HasValue
            && !fillColor.HasValue
            && strokeCap == VectorStrokeCap.Round
            && strokeJoin == VectorStrokeJoin.Round)
        {
            return DefaultSpec;
        }

        return CreateSpecCore(safeStrokeWidth, strokeColor, fillColor, strokeCap, strokeJoin);
    }

    private NodeVectorPathSpec CreateSpecCore(
        float safeStrokeWidth,
        ColorRgba? strokeColor,
        ColorRgba? fillColor,
        VectorStrokeCap strokeCap,
        VectorStrokeJoin strokeJoin)
    {
        var strokePath = StrokePath;
        var hasStrokeLayer = strokePath.VerbCount > 0;

        var filledStrokePath = HasFilledStrokeLayer ? FilledStrokePath : null;
        var hasFilledLayer = filledStrokePath is { VerbCount: > 0 };

        if (!hasStrokeLayer && !hasFilledLayer)
        {
            return s_emptySpec;
        }

        var useCurrentStroke = !strokeColor.HasValue;
        var strokeRgba = strokeColor?.Packed ?? 0u;
        var fillRgba = fillColor?.Packed ?? 0u;

        if (hasStrokeLayer && hasFilledLayer)
        {
            return new NodeVectorPathSpec(
                new VectorPathLayer(
                    Path: strokePath,
                    ViewBoxWidth: ViewBoxSize,
                    ViewBoxHeight: ViewBoxSize,
                    FillRgba: fillRgba,
                    UseCurrentColorForFill: false,
                    StrokeRgba: strokeRgba,
                    UseCurrentColorForStroke: useCurrentStroke,
                    StrokeWidth: safeStrokeWidth,
                    StrokeCap: strokeCap,
                    StrokeJoin: strokeJoin),
                new VectorPathLayer(
                    Path: filledStrokePath!,
                    ViewBoxWidth: ViewBoxSize,
                    ViewBoxHeight: ViewBoxSize,
                    FillRgba: strokeRgba,
                    UseCurrentColorForFill: useCurrentStroke,
                    StrokeRgba: strokeRgba,
                    UseCurrentColorForStroke: useCurrentStroke,
                    StrokeWidth: safeStrokeWidth,
                    StrokeCap: strokeCap,
                    StrokeJoin: strokeJoin));
        }

        if (hasStrokeLayer)
        {
            return new NodeVectorPathSpec(
                new VectorPathLayer(
                    Path: strokePath,
                    ViewBoxWidth: ViewBoxSize,
                    ViewBoxHeight: ViewBoxSize,
                    FillRgba: fillRgba,
                    UseCurrentColorForFill: false,
                    StrokeRgba: strokeRgba,
                    UseCurrentColorForStroke: useCurrentStroke,
                    StrokeWidth: safeStrokeWidth,
                    StrokeCap: strokeCap,
                    StrokeJoin: strokeJoin));
        }

        return new NodeVectorPathSpec(
            new VectorPathLayer(
                Path: filledStrokePath!,
                ViewBoxWidth: ViewBoxSize,
                ViewBoxHeight: ViewBoxSize,
                FillRgba: strokeRgba,
                UseCurrentColorForFill: useCurrentStroke,
                StrokeRgba: strokeRgba,
                UseCurrentColorForStroke: useCurrentStroke,
                StrokeWidth: safeStrokeWidth,
                StrokeCap: strokeCap,
                StrokeJoin: strokeJoin));
    }

    private Lock GetInitLock() => s_parseLocks[RuntimeHelpers.GetHashCode(this) & ParseLockStripeMask];

    private static Lock[] CreateParseLocks()
    {
        var locks = new Lock[ParseLockStripeMask + 1];
        for (var i = 0; i < locks.Length; i++)
        {
            locks[i] = new Lock();
        }
        return locks;
    }
}
