using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Locates the owning <c>.csproj</c> for a <c>.wowui</c> file, performs cancellable incremental
/// <c>dotnet build</c> invocations, loads user assemblies via shadow-copied memory streams into a collectible
/// <see cref="AssemblyLoadContext"/> (zero file locks on Windows), discovers <see cref="WowPreviewAttribute"/>
/// scenarios, and applies AntDesign / ArcDesign / component-level themes cleanly.
/// </summary>
internal sealed partial class PreviewAssemblyLoader
{
    private static readonly HashSet<string> SharedFrameworkAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "WowUI.Core",
        "WowUI.Reactive",
        "WowUI.Reactive.R3",
        "WowUI.Reactive.Rx",
        "WowUI.Mvvm",
        "WowUI.Style",
        "WowUI.Layout",
        "WowUI.Controls",
        "WowUI.Platform.Abstractions",
        "WowUI.Rendering.Abstractions",
        "WowUI.Rendering.Web",
        "WowUI.HotReload",
        "WowUI.Compiler.Core",
        "WowUI.DevTools",
        "WowUI.DevTools.Protocol",
        "R3",
        "System.Reactive",
        "CommunityToolkit.Mvvm",
        "SkiaSharp",
        "Sdcb.SimdCodecs.Abstractions",
        "Sdcb.SimdCodecs.Png",
        "Sdcb.SimdCodecs.Jpeg",
        "Sdcb.SimdCodecs.Webp",
        "Sdcb.SimdCodecs.Bmp",
        "Sdcb.SimdCodecs.Gif",
        "Sdcb.SimdCodecs.Qoi"
    };

    [GeneratedRegex(@"^(?<file>.+?)\((?<line>\d+),(?<col>\d+)\):\s*(?<sev>error|warning)\s+(?<code>[A-Za-z]+\d+):\s*(?<msg>.+?)(?:\s+\[[^\]]+\])?$", RegexOptions.CultureInvariant)]
    private static partial Regex MsBuildDiagRegex();

    public sealed record ProjectInfo(
        string ProjectPath,
        string ProjectDirectory,
        string AssemblyName,
        string TargetFramework,
        string OutputAssemblyPath);

    public sealed record BuildResult(
        bool Succeeded,
        string? OutputAssemblyPath,
        IReadOnlyList<PreviewDiagnostic> Diagnostics,
        double ElapsedMs,
        string Summary);

    public sealed record DiscoveredScenario(
        PreviewScenarioInfo Info,
        Type? ComponentType,
        MethodInfo? FactoryMethod,
        IReadOnlyDictionary<string, object?>? PropertyOverrides = null,
        bool ApplyDesignTimeSampleContent = false);

    public sealed class LoadedPreviewBundle : IDisposable
    {
        private CollectibleShadowLoadContext? _alc;
        private bool _siblingAssembliesPreloaded;

        public LoadedPreviewBundle(
            CollectibleShadowLoadContext alc,
            Assembly primaryAssembly,
            string assemblyPath,
            DateTime assemblyWriteUtc)
        {
            _alc = alc;
            PrimaryAssembly = primaryAssembly;
            AssemblyPath = assemblyPath;
            AssemblyWriteUtc = assemblyWriteUtc;
        }

        public Assembly PrimaryAssembly { get; }
        public string AssemblyPath { get; }
        public DateTime AssemblyWriteUtc { get; }

        public IEnumerable<Assembly> LoadedAssemblies => _alc?.Assemblies ?? [PrimaryAssembly];

        /// <summary>
        /// Ensures referenced assemblies and sibling WowUI library DLLs in the output directory are shadow-loaded
        /// into this collectible ALC so custom tokens and hybrid child components can be resolved on demand.
        /// </summary>
        public void EnsureReferencedAssembliesLoaded()
        {
            if (_siblingAssembliesPreloaded || _alc is null) return;
            _siblingAssembliesPreloaded = true;

            try
            {
                var refs = PrimaryAssembly.GetReferencedAssemblies();
                for (var i = 0; i < refs.Length; i++)
                {
                    var name = refs[i].Name;
                    if (string.IsNullOrEmpty(name) || SharedFrameworkAssemblies.Contains(name))
                    {
                        continue;
                    }
                    if (name.StartsWith("System.", StringComparison.Ordinal) ||
                        string.Equals(name, "System", StringComparison.Ordinal) ||
                        string.Equals(name, "netstandard", StringComparison.Ordinal) ||
                        string.Equals(name, "mscorlib", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    try
                    {
                        _alc.LoadFromAssemblyName(refs[i]);
                    }
                    catch
                    {
                        // Ignore optional or runtime-only references.
                    }
                }

                var dir = Path.GetDirectoryName(AssemblyPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    foreach (var dll in Directory.GetFiles(dir, "WowUI.*.dll", SearchOption.TopDirectoryOnly))
                    {
                        var simple = Path.GetFileNameWithoutExtension(dll);
                        if (string.IsNullOrEmpty(simple) || SharedFrameworkAssemblies.Contains(simple))
                        {
                            continue;
                        }
                        try
                        {
                            _alc.LoadFromAssemblyName(new AssemblyName(simple));
                        }
                        catch
                        {
                            // Ignore native/unmanaged or incompatible DLLs.
                        }
                    }
                }
            }
            catch
            {
                // Best-effort preload.
            }
        }

        public void Dispose()
        {
            var alc = Interlocked.Exchange(ref _alc, null);
            if (alc is not null)
            {
                try
                {
                    alc.Unload();
                }
                catch
                {
                    // Ignore best-effort unload exceptions.
                }
            }
        }
    }

    internal sealed class CollectibleShadowLoadContext : AssemblyLoadContext
    {
        private readonly string _baseDirectory;
        private readonly AssemblyDependencyResolver? _dependencyResolver;
        private readonly Dictionary<string, Assembly> _loadedByName = new(StringComparer.OrdinalIgnoreCase);

        public CollectibleShadowLoadContext(string baseDirectory, string? primaryAssemblyPath = null)
            : base($"WowUIPreview-{Guid.NewGuid():N}", isCollectible: true)
        {
            _baseDirectory = baseDirectory;
            if (!string.IsNullOrEmpty(primaryAssemblyPath) && File.Exists(primaryAssemblyPath))
            {
                try
                {
                    _dependencyResolver = new AssemblyDependencyResolver(primaryAssemblyPath);
                }
                catch
                {
                    // .deps.json may be absent for lightweight class libraries.
                }
            }
        }

        public Assembly LoadFromShadowBytes(string dllPath)
        {
            var bytes = File.ReadAllBytes(dllPath);
            using var peStream = new MemoryStream(bytes, writable: false);
            var pdbPath = Path.ChangeExtension(dllPath, ".pdb");
            if (File.Exists(pdbPath))
            {
                try
                {
                    var pdbBytes = File.ReadAllBytes(pdbPath);
                    using var pdbStream = new MemoryStream(pdbBytes, writable: false);
                    var asmWithSymbols = LoadFromStream(peStream, pdbStream);
                    if (asmWithSymbols.GetName().Name is { } n1)
                    {
                        _loadedByName[n1] = asmWithSymbols;
                    }
                    return asmWithSymbols;
                }
                catch
                {
                    peStream.Position = 0;
                }
            }

            var asm = LoadFromStream(peStream);
            if (asm.GetName().Name is { } name)
            {
                _loadedByName[name] = asm;
            }
            return asm;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var simpleName = assemblyName.Name;
            if (string.IsNullOrEmpty(simpleName))
            {
                return null;
            }

            // Share WowUI core runtime assemblies with Default ALC so `is WowComponent` and NodeArena identity match.
            if (SharedFrameworkAssemblies.Contains(simpleName))
            {
                return null;
            }

            if (_loadedByName.TryGetValue(simpleName, out var cached))
            {
                return cached;
            }

            var candidate = Path.Combine(_baseDirectory, simpleName + ".dll");
            if (File.Exists(candidate))
            {
                return LoadFromShadowBytes(candidate);
            }

            if (_dependencyResolver is not null)
            {
                try
                {
                    var resolvedPath = _dependencyResolver.ResolveAssemblyToPath(assemblyName);
                    if (!string.IsNullOrEmpty(resolvedPath) && File.Exists(resolvedPath))
                    {
                        return LoadFromShadowBytes(resolvedPath);
                    }
                }
                catch
                {
                    // Fall through to default ALC resolution.
                }
            }

            return null;
        }
    }

    public static ProjectInfo? TryFindOwningProject(string wowuiFilePath)
    {
        if (string.IsNullOrWhiteSpace(wowuiFilePath)) return null;

        string? dir;
        try
        {
            dir = Path.GetDirectoryName(Path.GetFullPath(wowuiFilePath));
        }
        catch
        {
            return null;
        }

        while (!string.IsNullOrEmpty(dir))
        {
            try
            {
                var projects = Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly);
                if (projects.Length > 0)
                {
                    Array.Sort(projects, StringComparer.OrdinalIgnoreCase);
                    return ParseProjectInfo(projects[0]);
                }
            }
            catch
            {
                return null;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    private static ProjectInfo ParseProjectInfo(string csprojPath)
    {
        var projectDir = Path.GetDirectoryName(csprojPath) ?? ".";
        var assemblyName = Path.GetFileNameWithoutExtension(csprojPath);
        var tfm = "net11.0";

        try
        {
            var doc = XDocument.Load(csprojPath);
            var asmEl = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "AssemblyName" && !string.IsNullOrWhiteSpace(e.Value));
            if (asmEl is not null && !asmEl.Value.Contains('$', StringComparison.Ordinal))
            {
                assemblyName = asmEl.Value.Trim();
            }

            var tfmEl = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "TargetFramework" && !string.IsNullOrWhiteSpace(e.Value));
            if (tfmEl is not null && !tfmEl.Value.Contains('$', StringComparison.Ordinal))
            {
                tfm = tfmEl.Value.Trim();
            }
            else
            {
                var tfmsEl = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "TargetFrameworks" && !string.IsNullOrWhiteSpace(e.Value));
                if (tfmsEl is not null)
                {
                    var parts = tfmsEl.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var net = parts.FirstOrDefault(static p => p.StartsWith("net", StringComparison.OrdinalIgnoreCase) && !p.Contains('-', StringComparison.Ordinal));
                    if (!string.IsNullOrEmpty(net))
                    {
                        tfm = net;
                    }
                }
            }
        }
        catch
        {
            // Keep sensible defaults when csproj XML is temporarily incomplete while editing.
        }

        var outputDll = ResolveExistingOrDefaultOutputDll(projectDir, assemblyName, tfm);
        return new ProjectInfo(csprojPath, projectDir, assemblyName, tfm, outputDll);
    }

    public static string ResolveExistingOrDefaultOutputDll(string projectDir, string assemblyName, string tfm)
    {
        var debugDefault = Path.Combine(projectDir, "bin", "Debug", tfm, assemblyName + ".dll");
        var releaseDefault = Path.Combine(projectDir, "bin", "Release", tfm, assemblyName + ".dll");
        var hasDebug = File.Exists(debugDefault);
        var hasRelease = File.Exists(releaseDefault);

        if (hasDebug && hasRelease)
        {
            return File.GetLastWriteTimeUtc(releaseDefault) > File.GetLastWriteTimeUtc(debugDefault)
                ? releaseDefault
                : debugDefault;
        }
        if (hasDebug)
        {
            return debugDefault;
        }
        if (hasRelease)
        {
            return releaseDefault;
        }

        string? newestCandidate = null;
        var newestWriteUtc = DateTime.MinValue;
        foreach (var cfg in new[] { "Debug", "Release" })
        {
            var cfgBin = Path.Combine(projectDir, "bin", cfg);
            if (!Directory.Exists(cfgBin))
            {
                continue;
            }

            try
            {
                foreach (var file in Directory.GetFiles(cfgBin, assemblyName + ".dll", SearchOption.AllDirectories))
                {
                    var writeUtc = File.GetLastWriteTimeUtc(file);
                    if (newestCandidate is null || writeUtc > newestWriteUtc)
                    {
                        newestCandidate = file;
                        newestWriteUtc = writeUtc;
                    }
                }
            }
            catch
            {
                // Ignore IO errors.
            }
        }

        return newestCandidate ?? debugDefault;
    }

    public static async Task<BuildResult> BuildProjectAsync(ProjectInfo project, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var (exitCode, output) = await RunDotnetBuildAsync(project.ProjectPath, noRestore: true, ct).ConfigureAwait(false);
        if (exitCode != 0 && output.Contains("NETSDK1004", StringComparison.OrdinalIgnoreCase))
        {
            (exitCode, output) = await RunDotnetBuildAsync(project.ProjectPath, noRestore: false, ct).ConfigureAwait(false);
        }

        sw.Stop();
        var diagnostics = ParseMsBuildDiagnostics(output);
        var dllPath = ResolveExistingOrDefaultOutputDll(project.ProjectDirectory, project.AssemblyName, project.TargetFramework);
        var succeeded = exitCode == 0 && File.Exists(dllPath);
        if (!succeeded && diagnostics.Count == 0)
        {
            var firstErrorLine = output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(static l => l.Contains("error ", StringComparison.OrdinalIgnoreCase))
                ?? $"dotnet build exited with code {exitCode}.";
            diagnostics.Add(new PreviewDiagnostic("BUILD", firstErrorLine, "error", project.ProjectPath, 1, 1));
        }

        return new BuildResult(
            succeeded,
            succeeded ? dllPath : null,
            diagnostics,
            sw.Elapsed.TotalMilliseconds,
            succeeded
                ? $"Built {project.AssemblyName} in {sw.Elapsed.TotalMilliseconds:0} ms"
                : $"Build failed ({diagnostics.Count} diagnostic(s))");
    }

    private static async Task<(int ExitCode, string Output)> RunDotnetBuildAsync(
        string projectPath,
        bool noRestore,
        CancellationToken ct)
    {
        var args = noRestore
            ? $"build \"{projectPath}\" -c Debug --no-restore -p:WowUICompilationMode=Jit -nologo -v:minimal"
            : $"build \"{projectPath}\" -c Debug -p:WowUICompilationMode=Jit -nologo -v:minimal";

        var psi = new ProcessStartInfo("dotnet", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(projectPath) ?? Environment.CurrentDirectory
        };
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return (-1, "Failed to launch 'dotnet build'.");
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var combined = (await stdoutTask.ConfigureAwait(false)) + "\n" + (await stderrTask.ConfigureAwait(false));
        return (proc.ExitCode, combined);
    }

    private static List<PreviewDiagnostic> ParseMsBuildDiagnostics(string output)
    {
        var list = new List<PreviewDiagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var m = MsBuildDiagRegex().Match(lines[i].Trim());
            if (!m.Success) continue;
            var file = m.Groups["file"].Value.Trim();
            var line = int.TryParse(m.Groups["line"].Value, out var l) ? l : 1;
            var col = int.TryParse(m.Groups["col"].Value, out var c) ? c : 1;
            var sev = m.Groups["sev"].Value.ToLowerInvariant();
            var code = m.Groups["code"].Value;
            var msg = m.Groups["msg"].Value.Trim();
            var key = $"{file}:{line}:{col}:{code}:{msg}";
            if (seen.Add(key))
            {
                list.Add(new PreviewDiagnostic(code, msg, sev, file, line, col));
            }
        }
        return list;
    }

    public static LoadedPreviewBundle LoadBundle(string assemblyPath)
    {
        var baseDir = Path.GetDirectoryName(assemblyPath) ?? ".";
        var alc = new CollectibleShadowLoadContext(baseDir, assemblyPath);
        var writeUtc = File.GetLastWriteTimeUtc(assemblyPath);
        var primary = alc.LoadFromShadowBytes(assemblyPath);
        return new LoadedPreviewBundle(alc, primary, assemblyPath, writeUtc);
    }

    public static Type? ResolveTypeByName(
        LoadedPreviewBundle bundle,
        string typeName,
        string? currentNamespace,
        IReadOnlyList<string>? usings)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return null;
        bundle.EnsureReferencedAssembliesLoaded();

        var trimmed = typeName.Trim();
        var candidates = new List<string>(8) { trimmed };
        if (!trimmed.Contains('.'))
        {
            if (!string.IsNullOrWhiteSpace(currentNamespace))
            {
                candidates.Add($"{currentNamespace}.{trimmed}");
            }
            if (usings is not null)
            {
                for (var i = 0; i < usings.Count; i++)
                {
                    var u = usings[i].Trim();
                    if (!string.IsNullOrEmpty(u) && !u.Contains('='))
                    {
                        candidates.Add($"{u}.{trimmed}");
                    }
                }
            }
        }

        // Also search default-ALC shared WowUI assemblies (e.g. WowUI.Controls, WowUI.Style)
        var assemblies = new List<Assembly>();
        var seenAsm = new HashSet<Assembly>(ReferenceEqualityComparer.Instance);
        foreach (var asm in bundle.LoadedAssemblies)
        {
            if (seenAsm.Add(asm)) assemblies.Add(asm);
        }
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var n = asm.GetName().Name;
            if (n is not null && n.StartsWith("WowUI.", StringComparison.OrdinalIgnoreCase) && seenAsm.Add(asm))
            {
                assemblies.Add(asm);
            }
        }

        // Pass 1: exact FullName match (including generic backtick arity)
        for (var a = 0; a < assemblies.Count; a++)
        {
            var asm = assemblies[a];
            for (var c = 0; c < candidates.Count; c++)
            {
                var exact = asm.GetType(candidates[c], throwOnError: false);
                if (exact is not null) return exact;
            }
        }

        // Pass 2: match simple name or generic-stripped name
        var simpleTarget = trimmed.Contains('.') ? trimmed[(trimmed.LastIndexOf('.') + 1)..] : trimmed;
        Type? simpleMatch = null;
        for (var a = 0; a < assemblies.Count; a++)
        {
            var types = GetLoadableTypes(assemblies[a]);
            for (var i = 0; i < types.Count; i++)
            {
                var t = types[i];
                var strippedFull = StripGenericArity(t.FullName);
                for (var c = 0; c < candidates.Count; c++)
                {
                    if (string.Equals(strippedFull, candidates[c], StringComparison.Ordinal))
                    {
                        return t;
                    }
                }

                if (simpleMatch is null && string.Equals(StripGenericArity(t.Name), simpleTarget, StringComparison.Ordinal))
                {
                    simpleMatch = t;
                }
            }
        }

        return simpleMatch;
    }

    public static Type? ResolveComponentType(LoadedPreviewBundle bundle, WowUiDocument doc, string filePath)
    {
        var fullName = string.IsNullOrWhiteSpace(doc.Namespace)
            ? doc.ComponentName
            : $"{doc.Namespace}.{doc.ComponentName}";
        var fileStem = Path.GetFileNameWithoutExtension(filePath);

        var types = GetLoadableTypes(bundle.PrimaryAssembly);
        Type? bySimpleName = null;
        Type? byFileStem = null;

        for (var i = 0; i < types.Count; i++)
        {
            var t = types[i];
            if (t.IsAbstract || !typeof(WowComponent).IsAssignableFrom(t))
            {
                continue;
            }

            var strippedFull = StripGenericArity(t.FullName);
            var strippedName = StripGenericArity(t.Name);

            if (string.Equals(t.FullName, fullName, StringComparison.Ordinal) ||
                string.Equals(strippedFull, fullName, StringComparison.Ordinal))
            {
                return t;
            }

            if (bySimpleName is null &&
                (string.Equals(t.Name, doc.ComponentName, StringComparison.Ordinal) ||
                 string.Equals(strippedName, doc.ComponentName, StringComparison.Ordinal)))
            {
                bySimpleName = t;
            }

            if (byFileStem is null &&
                (string.Equals(t.Name, fileStem, StringComparison.Ordinal) ||
                 string.Equals(strippedName, fileStem, StringComparison.Ordinal)))
            {
                byFileStem = t;
            }
        }

        return bySimpleName ?? byFileStem;
    }

    private static string StripGenericArity(string? name)
    {
        if (string.IsNullOrEmpty(name)) return string.Empty;
        var tick = name.IndexOf('`');
        return tick >= 0 ? name[..tick] : name;
    }

    public static List<DiscoveredScenario> DiscoverScenarios(LoadedPreviewBundle bundle, Type? targetComponentType)
    {
        var scenarios = new List<DiscoveredScenario>();
        if (targetComponentType is null)
        {
            return scenarios;
        }

        var concreteType = CloseGenericComponentType(targetComponentType);
        var displayName = StripGenericArity(targetComponentType.Name);

        // 1. Class-level [WowPreview] attributes on the component itself
        var classAttrs = targetComponentType.GetCustomAttributes<WowPreviewAttribute>(inherit: false).ToArray();
        for (var i = 0; i < classAttrs.Length; i++)
        {
            var a = classAttrs[i];
            var name = !string.IsNullOrWhiteSpace(a.Name) ? a.Name! : $"Preset #{i + 1}";
            scenarios.Add(new DiscoveredScenario(
                new PreviewScenarioInfo(
                    Id: $"class:{i}",
                    Name: name,
                    Kind: "classAttribute",
                    Width: a.Width,
                    Height: a.Height,
                    Theme: a.Theme,
                    PrimaryColor: a.PrimaryColor),
                concreteType ?? targetComponentType,
                FactoryMethod: null));
        }

        // 2. Static [WowPreview] factory methods on the component class or companion classes in the assembly
        var allTypes = GetLoadableTypes(bundle.PrimaryAssembly);
        for (var tIdx = 0; tIdx < allTypes.Count; tIdx++)
        {
            var hostType = allTypes[tIdx];
            if (hostType.ContainsGenericParameters) continue;

            MethodInfo[] methods;
            try
            {
                methods = hostType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }
            catch
            {
                continue;
            }

            for (var mIdx = 0; mIdx < methods.Length; mIdx++)
            {
                var method = methods[mIdx];
                if (method.ContainsGenericParameters || !typeof(WowComponent).IsAssignableFrom(method.ReturnType))
                {
                    continue;
                }

                var attrs = method.GetCustomAttributes<WowPreviewAttribute>(inherit: false).ToArray();
                if (attrs.Length == 0) continue;

                var pars = method.GetParameters();
                if (!AllParametersOptionalOrEmpty(pars)) continue;

                for (var aIdx = 0; aIdx < attrs.Length; aIdx++)
                {
                    var a = attrs[aIdx];
                    var matchesTarget =
                        hostType == targetComponentType
                        || a.TargetComponent == targetComponentType
                        || (a.TargetComponent is null && method.ReturnType == targetComponentType);
                    if (!matchesTarget) continue;

                    var name = !string.IsNullOrWhiteSpace(a.Name) ? a.Name! : method.Name;
                    scenarios.Add(new DiscoveredScenario(
                        new PreviewScenarioInfo(
                            Id: $"factory:{hostType.FullName}.{method.Name}:{aIdx}",
                            Name: name,
                            Kind: "factoryMethod",
                            Width: a.Width,
                            Height: a.Height,
                            Theme: a.Theme,
                            PrimaryColor: a.PrimaryColor),
                        concreteType ?? targetComponentType,
                        method));
                }
            }
        }

        var hasExplicitPreviewAttrs = scenarios.Count > 0;

        // 3. Always offer the zero-config default scenario when constructible (direct or via design-time DI synthesis)
        if (concreteType is not null && CanConstructDesignTime(concreteType))
        {
            scenarios.Insert(0, new DiscoveredScenario(
                new PreviewScenarioInfo(
                    Id: "default",
                    Name: $"Default ({displayName})",
                    Kind: "default"),
                concreteType,
                FactoryMethod: null,
                PropertyOverrides: null,
                ApplyDesignTimeSampleContent: !hasExplicitPreviewAttrs));

            // 4. Auto-discover interactive component variant scenarios (e.g., Primary / Danger / Disabled / Loading)
            //    for reusable UI components that do not declare explicit [WowPreview] presets.
            if (!hasExplicitPreviewAttrs)
            {
                AppendAutoVariantScenarios(scenarios, concreteType);
            }
        }

        return scenarios;
    }

    private static void AppendAutoVariantScenarios(List<DiscoveredScenario> scenarios, Type componentType)
    {
        var props = componentType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        string[] variantPropNames = ["Type", "Variant", "Color", "Status", "Severity"];

        PropertyInfo? primaryEnumProp = null;
        for (var n = 0; n < variantPropNames.Length && primaryEnumProp is null; n++)
        {
            for (var i = 0; i < props.Length; i++)
            {
                var p = props[i];
                if (p.CanWrite &&
                    p.PropertyType.IsEnum &&
                    string.Equals(p.Name, variantPropNames[n], StringComparison.Ordinal))
                {
                    primaryEnumProp = p;
                    break;
                }
            }
        }

        var added = 0;
        if (primaryEnumProp is not null)
        {
            var enumValues = Enum.GetValues(primaryEnumProp.PropertyType);
            for (var i = 0; i < enumValues.Length && added < 6; i++)
            {
                var val = enumValues.GetValue(i);
                if (val is null) continue;
                var valName = val.ToString() ?? string.Empty;
                if (i == 0 && string.Equals(valName, "Default", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scenarios.Add(new DiscoveredScenario(
                    new PreviewScenarioInfo(
                        Id: $"auto:{primaryEnumProp.Name}={valName}",
                        Name: $"{primaryEnumProp.Name}: {valName}",
                        Kind: "autoVariant"),
                    componentType,
                    FactoryMethod: null,
                    PropertyOverrides: new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        [primaryEnumProp.Name] = val
                    },
                    ApplyDesignTimeSampleContent: true));
                added++;
            }
        }

        string[] stateBoolNames = ["Danger", "Disabled", "Loading"];
        for (var s = 0; s < stateBoolNames.Length && added < 8; s++)
        {
            var stateProp = props.FirstOrDefault(p =>
                p.CanWrite &&
                p.PropertyType == typeof(bool) &&
                string.Equals(p.Name, stateBoolNames[s], StringComparison.Ordinal));
            if (stateProp is null) continue;

            var overrides = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [stateProp.Name] = true
            };
            // Pair Danger with Primary when available so the red visual intent is unmistakable
            if (string.Equals(stateProp.Name, "Danger", StringComparison.Ordinal) && primaryEnumProp is not null)
            {
                try
                {
                    var primaryVal = Enum.Parse(primaryEnumProp.PropertyType, "Primary", ignoreCase: true);
                    overrides[primaryEnumProp.Name] = primaryVal;
                }
                catch
                {
                    // Keep default variant.
                }
            }

            scenarios.Add(new DiscoveredScenario(
                new PreviewScenarioInfo(
                    Id: $"auto:{stateProp.Name}=true",
                    Name: $"State: {stateProp.Name}",
                    Kind: "autoVariant"),
                componentType,
                FactoryMethod: null,
                PropertyOverrides: overrides,
                ApplyDesignTimeSampleContent: true));
            added++;
        }
    }

    public static WowComponent? InstantiateScenario(DiscoveredScenario scenario, out string? error)
    {
        error = null;
        try
        {
            if (scenario.FactoryMethod is not null)
            {
                var args = BuildDefaultArguments(scenario.FactoryMethod.GetParameters());
                return scenario.FactoryMethod.Invoke(null, args) as WowComponent;
            }

            if (scenario.ComponentType is null)
            {
                error = "No component type matched.";
                return null;
            }

            var targetType = CloseGenericComponentType(scenario.ComponentType);
            if (targetType is null)
            {
                error = $"Generic component '{scenario.ComponentType.Name}' could not be closed automatically. Add a static [WowPreview] factory method.";
                return null;
            }

            var instance = TryConstructDesignTimeComponent(targetType, out error);
            if (instance is null)
            {
                return null;
            }

            HydrateDesignTimeProperties(instance, scenario.ApplyDesignTimeSampleContent, scenario.PropertyOverrides);
            return instance;
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            error = $"{tie.InnerException.GetType().Name}: {tie.InnerException.Message}";
            return null;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return null;
        }
    }

    public static WowComponent? TryConstructDesignTimeComponent(Type rawType, out string? error)
    {
        error = null;
        var targetType = CloseGenericComponentType(rawType);
        if (targetType is null)
        {
            error = $"Generic component '{rawType.Name}' could not be closed.";
            return null;
        }

        // 1. Prefer zero-arg or all-optional constructor
        var defaultCtor = FindBestDefaultConstructor(targetType);
        if (defaultCtor is not null)
        {
            var ctorArgs = BuildDefaultArguments(defaultCtor.GetParameters());
            return defaultCtor.Invoke(ctorArgs) as WowComponent;
        }

        // 2. Fallback: design-time DI / parameterized constructor synthesis
        var ctors = targetType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .OrderBy(static c => c.GetParameters().Length)
            .ToArray();
        Exception? lastError = null;
        for (var i = 0; i < ctors.Length; i++)
        {
            var ctor = ctors[i];
            var ps = ctor.GetParameters();
            var args = new object?[ps.Length];
            var ok = true;
            for (var p = 0; p < ps.Length; p++)
            {
                var param = ps[p];
                if (param.HasDefaultValue)
                {
                    args[p] = param.DefaultValue;
                }
                else if (TrySynthesizeValue(param.ParameterType, param.Name, depth: 0, new HashSet<Type>(), out var val))
                {
                    args[p] = val;
                }
                else
                {
                    ok = false;
                    break;
                }
            }

            if (!ok) continue;

            try
            {
                if (ctor.Invoke(args) is WowComponent created)
                {
                    return created;
                }
            }
            catch (TargetInvocationException tie)
            {
                lastError = tie.InnerException ?? tie;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        error = lastError is not null
            ? $"Component '{StripGenericArity(targetType.Name)}' design-time construction failed: {lastError.Message}"
            : $"Component '{StripGenericArity(targetType.Name)}' requires constructor parameters. Add a static [WowPreview] factory method.";
        return null;
    }

    public static void HydrateDesignTimeProperties(
        WowComponent instance,
        bool applySampleContent,
        IReadOnlyDictionary<string, object?>? propertyOverrides = null)
    {
        var type = instance.GetType();
        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var simpleName = StripGenericArity(type.Name);

        // 1. Hydrate null reactive signals / Task delegates so templates evaluating `.Value` never throw NullReferenceException
        for (var i = 0; i < props.Length; i++)
        {
            var p = props[i];
            if (!p.CanWrite || !p.CanRead || p.GetIndexParameters().Length != 0) continue;

            object? current;
            try { current = p.GetValue(instance); } catch { continue; }
            if (current is not null) continue;

            var pt = p.PropertyType;
            if (TryCreateDefaultSignal(pt, out var sig))
            {
                try { p.SetValue(instance, sig); } catch { }
            }
            else if (pt == typeof(Func<Task>))
            {
                try { p.SetValue(instance, (Func<Task>)(static () => Task.CompletedTask)); } catch { }
            }
        }

        // 2. Seed readable design-time sample text for standalone controls whose default text is blank (e.g., AntButton, ArcButton, AdmButton)
        if (applySampleContent && instance.DefaultSlot is null)
        {
            var isButtonLike = simpleName.Contains("Button", StringComparison.OrdinalIgnoreCase);
            var isTagLike = simpleName.Contains("Tag", StringComparison.OrdinalIgnoreCase) ||
                            simpleName.Contains("Badge", StringComparison.OrdinalIgnoreCase);
            var isInputLike = simpleName.Contains("Input", StringComparison.OrdinalIgnoreCase);
            var isCardLike = simpleName.Contains("Card", StringComparison.OrdinalIgnoreCase);
            var isAlertLike = simpleName.Contains("Alert", StringComparison.OrdinalIgnoreCase);
            var isStandaloneControl = isButtonLike || isTagLike || isInputLike || isCardLike || isAlertLike ||
                                      simpleName.Contains("Link", StringComparison.OrdinalIgnoreCase) ||
                                      simpleName.Contains("Title", StringComparison.OrdinalIgnoreCase) ||
                                      simpleName.Contains("Text", StringComparison.OrdinalIgnoreCase);

            if (isStandaloneControl)
            {
                var sampleText = isButtonLike ? "Button"
                    : isTagLike ? "Tag"
                    : isAlertLike ? "Informational Alert"
                    : isCardLike ? simpleName
                    : simpleName;

                string[] textProps = isInputLike
                    ? ["Placeholder", "Text"]
                    : isCardLike
                        ? ["Title", "Header", "Text"]
                        : isAlertLike
                            ? ["Message", "Title", "Text"]
                            : ["Text", "Label", "Title", "Content"];

                for (var k = 0; k < textProps.Length; k++)
                {
                    var prop = props.FirstOrDefault(p =>
                        p.CanWrite && p.CanRead &&
                        p.PropertyType == typeof(string) &&
                        string.Equals(p.Name, textProps[k], StringComparison.Ordinal));
                    if (prop is null) continue;

                    try
                    {
                        var existing = prop.GetValue(instance) as string;
                        if (string.IsNullOrWhiteSpace(existing))
                        {
                            prop.SetValue(instance, isInputLike ? "Enter text..." : sampleText);
                        }
                        break;
                    }
                    catch
                    {
                        // Ignore setter failures.
                    }
                }
            }
        }

        // 3. Apply explicit scenario / attribute property overrides last
        if (propertyOverrides is not null)
        {
            foreach (var kv in propertyOverrides)
            {
                var prop = props.FirstOrDefault(p =>
                    p.CanWrite &&
                    p.GetIndexParameters().Length == 0 &&
                    string.Equals(p.Name, kv.Key, StringComparison.OrdinalIgnoreCase));
                if (prop is null) continue;

                try
                {
                    if (TryConvertPropertyValue(kv.Value, prop.PropertyType, out var converted))
                    {
                        prop.SetValue(instance, converted);
                    }
                }
                catch
                {
                    // Ignore incompatible override values.
                }
            }
        }
    }

    public static bool TryConvertPropertyValue(object? rawValue, Type targetType, out object? converted)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (rawValue is null)
        {
            converted = targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null
                ? Activator.CreateInstance(targetType)
                : null;
            return true;
        }

        if (underlying.IsInstanceOfType(rawValue))
        {
            converted = rawValue;
            return true;
        }

        if (rawValue is PreviewExpressionEvaluator.EnumToken enumTok)
        {
            if (underlying.IsEnum)
            {
                try
                {
                    converted = Enum.Parse(underlying, enumTok.MemberName, ignoreCase: true);
                    return true;
                }
                catch
                {
                    converted = null;
                    return false;
                }
            }
            if (underlying == typeof(string))
            {
                converted = enumTok.MemberName;
                return true;
            }
        }

        var str = rawValue as string ?? PreviewExpressionEvaluator.FormatValue(rawValue);

        if (underlying == typeof(string))
        {
            converted = str;
            return true;
        }

        if (underlying == typeof(bool))
        {
            if (rawValue is bool b) { converted = b; return true; }
            if (bool.TryParse(str, out var pb)) { converted = pb; return true; }
            converted = null;
            return false;
        }

        if (underlying.IsEnum)
        {
            var member = str.Contains('.') ? str[(str.LastIndexOf('.') + 1)..] : str;
            try
            {
                converted = Enum.Parse(underlying, member, ignoreCase: true);
                return true;
            }
            catch
            {
                converted = null;
                return false;
            }
        }

        if (underlying == typeof(int) && double.TryParse(str, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var di))
        {
            converted = (int)Math.Round(di);
            return true;
        }
        if (underlying == typeof(float) && float.TryParse(str.TrimEnd('p', 'x', 'f', 'F'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f))
        {
            converted = f;
            return true;
        }
        if (underlying == typeof(double) && double.TryParse(str.TrimEnd('p', 'x', 'd', 'D'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
        {
            converted = d;
            return true;
        }
        if (underlying == typeof(ColorRgba) && ColorRgba.TryParse(str, out var col))
        {
            converted = col;
            return true;
        }

        converted = null;
        return false;
    }

    private static Type? CloseGenericComponentType(Type type)
    {
        if (!type.ContainsGenericParameters) return type;
        if (!type.IsGenericTypeDefinition) return null;

        try
        {
            var gParams = type.GetGenericArguments();
            var gArgs = new Type[gParams.Length];
            for (var i = 0; i < gParams.Length; i++)
            {
                gArgs[i] = SelectGenericTypeArgument(gParams[i]);
            }
            return type.MakeGenericType(gArgs);
        }
        catch
        {
            return null;
        }
    }

    private static Type SelectGenericTypeArgument(Type genericParam)
    {
        var attrs = genericParam.GenericParameterAttributes;
        if ((attrs & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
        {
            return typeof(int);
        }

        var constraints = genericParam.GetGenericParameterConstraints();
        for (var i = 0; i < constraints.Length; i++)
        {
            var c = constraints[i];
            if (!c.IsInterface && !c.IsAbstract && c != typeof(ValueType) && c != typeof(object))
            {
                return c;
            }
        }

        if ((attrs & GenericParameterAttributes.DefaultConstructorConstraint) != 0)
        {
            return typeof(object);
        }

        return typeof(string);
    }

    private static bool TryCreateDefaultSignal(Type signalType, out object? instance)
    {
        instance = null;
        if (!signalType.IsGenericType) return false;
        var def = signalType.GetGenericTypeDefinition();
        if (def != typeof(Signal<>) && def != typeof(IReadOnlySignal<>)) return false;

        var elemType = signalType.GetGenericArguments()[0];
        TrySynthesizeValue(elemType, null, depth: 0, new HashSet<Type>(), out var innerVal);
        try
        {
            var concrete = typeof(Signal<>).MakeGenericType(elemType);
            var ctors = concrete.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            for (var i = 0; i < ctors.Length; i++)
            {
                var ps = ctors[i].GetParameters();
                if (ps.Length >= 1 && ps[0].ParameterType.IsAssignableFrom(elemType))
                {
                    var args = new object?[ps.Length];
                    args[0] = innerVal;
                    for (var k = 1; k < ps.Length; k++)
                    {
                        args[k] = ps[k].HasDefaultValue ? ps[k].DefaultValue : null;
                    }
                    instance = ctors[i].Invoke(args);
                    if (instance is not null) return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool TrySynthesizeValue(
        Type type,
        string? paramName,
        int depth,
        HashSet<Type> visiting,
        out object? value)
    {
        value = null;
        if (depth > 4) return false;

        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            value = null;
            return true;
        }

        if (type == typeof(string))
        {
            value = !string.IsNullOrWhiteSpace(paramName) ? paramName : string.Empty;
            return true;
        }

        if (type == typeof(IServiceProvider))
        {
            value = new DesignTimeServiceProvider();
            return true;
        }

        if (type == typeof(Action))
        {
            value = (Action)(static () => { });
            return true;
        }

        if (type == typeof(Func<Task>))
        {
            value = (Func<Task>)(static () => Task.CompletedTask);
            return true;
        }

        if (TryCreateDefaultSignal(type, out var sig))
        {
            value = sig;
            return true;
        }

        if (type.IsValueType)
        {
            try
            {
                value = Activator.CreateInstance(type);
                return true;
            }
            catch
            {
                return false;
            }
        }

        if (type.IsArray)
        {
            var elem = type.GetElementType();
            if (elem is not null)
            {
                value = Array.CreateInstance(elem, 0);
                return true;
            }
        }

        if (type.IsInterface || type.IsAbstract || typeof(Delegate).IsAssignableFrom(type))
        {
            value = null;
            return true;
        }

        if (!visiting.Add(type))
        {
            value = null;
            return true;
        }

        try
        {
            var defaultCtor = FindBestDefaultConstructor(type);
            if (defaultCtor is not null)
            {
                value = defaultCtor.Invoke(BuildDefaultArguments(defaultCtor.GetParameters()));
                return true;
            }

            var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .OrderBy(static c => c.GetParameters().Length)
                .ToArray();
            for (var i = 0; i < ctors.Length; i++)
            {
                var ps = ctors[i].GetParameters();
                var args = new object?[ps.Length];
                var ok = true;
                for (var p = 0; p < ps.Length; p++)
                {
                    if (ps[p].HasDefaultValue)
                    {
                        args[p] = ps[p].DefaultValue;
                    }
                    else if (TrySynthesizeValue(ps[p].ParameterType, ps[p].Name, depth + 1, visiting, out var argVal))
                    {
                        args[p] = argVal;
                    }
                    else
                    {
                        ok = false;
                        break;
                    }
                }
                if (!ok) continue;

                try
                {
                    value = ctors[i].Invoke(args);
                    return true;
                }
                catch
                {
                    // Try next constructor.
                }
            }

            value = null;
            return true;
        }
        finally
        {
            visiting.Remove(type);
        }
    }

    private sealed class DesignTimeServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => TrySynthesizeValue(serviceType, null, depth: 0, new HashSet<Type>(), out var val) ? val : null;
    }

    public static void ApplyThemesToMountedTree(
        LoadedPreviewBundle bundle,
        NodeArena arena,
        NodeId hostRoot,
        WowComponent rootComponent,
        in ResolvedTheme theme,
        StyleSheetCache styleCache)
    {
        ApplyThemesToMountedComponents(bundle, arena, hostRoot, [rootComponent], in theme, styleCache);
    }

    public static void ApplyThemesToMountedComponents(
        LoadedPreviewBundle bundle,
        NodeArena arena,
        NodeId hostRoot,
        IReadOnlyList<WowComponent> components,
        in ResolvedTheme theme,
        StyleSheetCache styleCache)
    {
        if (components.Count == 0) return;

        // 1. Register full AntDesign / ArcDesign / AntDesign.Mobile / Web3 / X registries if loaded
        ApplyAllKnownLibraryThemes(bundle, arena, hostRoot, in theme, styleCache);

        // 2. Recursively invoke ApplyTheme on every mounted component and its child components
        var visited = new HashSet<WowComponent>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < components.Count; i++)
        {
            InvokeComponentApplyThemeRecursive(components[i], arena, in theme, styleCache, visited);
        }

        // 3. Also register scoped stylesheets for any active ScopeId in the arena (covers slot/@for/@if child components
        //    mounted via MountScopedChild that are not listed in MountedChildren).
        RegisterActiveScopeStyleSheets(bundle, arena, hostRoot, in theme);

        // 4. Final single pass to ensure computed styles settle cleanly
        StyleResolver.ResolveTree(arena, hostRoot);
    }

    public static void ApplyAllKnownLibraryThemes(
        LoadedPreviewBundle bundle,
        NodeArena arena,
        NodeId hostRoot,
        in ResolvedTheme theme,
        StyleSheetCache styleCache)
    {
        TryInvokeFullThemeRegistry(bundle, "WowUI.AntDesign.AntdFullThemeRegistry", "ApplyFullTheme", arena, hostRoot, in theme, styleCache);
        TryInvokeFullThemeRegistry(bundle, "WowUI.ArcDesign.ArcFullThemeRegistry", "ApplyFullTheme", arena, hostRoot, in theme, styleCache);
        TryInvokeFullThemeRegistry(bundle, "WowUI.AntDesign.X.XThemeRegistry", "ApplyTheme", arena, hostRoot, in theme, styleCache);
        TryInvokeFullThemeRegistry(bundle, "WowUI.AntDesign.Web3.Web3ThemeRegistry", "ApplyWeb3Theme", arena, hostRoot, in theme, styleCache);
        TryInvokeAdmThemeRegistry(bundle, arena, in theme, styleCache);
    }

    private static void TryInvokeAdmThemeRegistry(
        LoadedPreviewBundle bundle,
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache styleCache)
    {
        foreach (var asm in bundle.LoadedAssemblies)
        {
            var regType = asm.GetType("WowUI.AntDesign.Mobile.AdmThemeRegistry", throwOnError: false);
            if (regType is null) continue;

            var methods = regType.GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (var i = 0; i < methods.Length; i++)
            {
                var m = methods[i];
                if (!string.Equals(m.Name, "RegisterAllWowUiSheets", StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length >= 3 &&
                    ps[0].ParameterType == typeof(NodeArena) &&
                    UnwrapByRef(ps[1].ParameterType) == typeof(ResolvedTheme) &&
                    ps[2].ParameterType == typeof(StyleSheetCache))
                {
                    var args = new object?[ps.Length];
                    args[0] = arena;
                    args[1] = theme;
                    args[2] = styleCache;
                    for (var k = 3; k < ps.Length; k++)
                    {
                        var pt = UnwrapByRef(ps[k].ParameterType);
                        args[k] = ps[k].HasDefaultValue ? ps[k].DefaultValue : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
                    }
                    try { m.Invoke(null, args); } catch { }
                    return;
                }
            }
        }
    }

    private static void RegisterActiveScopeStyleSheets(
        LoadedPreviewBundle bundle,
        NodeArena arena,
        NodeId hostRoot,
        in ResolvedTheme theme)
    {
        var activeScopes = new HashSet<ushort>();
        var stack = new Stack<NodeId>(32);
        stack.Push(hostRoot);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (!arena.IsAlive(cur)) continue;
            var scopeId = StyleResolver.GetNodeScope(arena, cur);
            if (scopeId != 0)
            {
                activeScopes.Add(scopeId);
            }
            var child = arena.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }

        if (activeScopes.Count == 0) return;

        foreach (var asm in bundle.LoadedAssemblies)
        {
            var types = GetLoadableTypes(asm);
            for (var i = 0; i < types.Count; i++)
            {
                var t = types[i];
                if (t.IsAbstract || t.ContainsGenericParameters || !typeof(WowComponent).IsAssignableFrom(t))
                {
                    continue;
                }

                var styleKeyField = t.GetField("StyleKey", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (styleKeyField is null || styleKeyField.FieldType != typeof(ComponentStyleKey))
                {
                    continue;
                }

                ComponentStyleKey styleKey;
                try
                {
                    styleKey = (ComponentStyleKey)styleKeyField.GetValue(null)!;
                }
                catch
                {
                    continue;
                }

                if (!activeScopes.Contains(styleKey.ScopeId) || StyleResolver.HasScopedStyleSheet(arena, styleKey.ScopeId))
                {
                    continue;
                }

                var genMethod = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .FirstOrDefault(static m =>
                        string.Equals(m.Name, "GenerateStyles", StringComparison.Ordinal) &&
                        m.GetParameters().Length == 1 &&
                        m.ReturnType == typeof(ResolvedStyleSheet));
                if (genMethod is null) continue;

                try
                {
                    var tokenType = UnwrapByRef(genMethod.GetParameters()[0].ParameterType);
                    var tokenVal = TryConstructComponentToken(tokenType, in theme);
                    if (tokenVal is null) continue;

                    var resolved = genMethod.Invoke(null, [tokenVal]) as ResolvedStyleSheet;
                    if (resolved is null) continue;

                    if (resolved.IsScoped)
                    {
                        StyleResolver.RegisterScopedStyleSheet(arena, resolved);
                    }
                    else
                    {
                        StyleResolver.AddGlobalStyleSheet(arena, resolved);
                    }
                }
                catch
                {
                    // Ignore optional stylesheet generation errors for custom token types.
                }
            }
        }
    }

    private static void TryInvokeFullThemeRegistry(
        LoadedPreviewBundle bundle,
        string registryFullName,
        string methodName,
        NodeArena arena,
        NodeId hostRoot,
        in ResolvedTheme theme,
        StyleSheetCache styleCache)
    {
        foreach (var asm in bundle.LoadedAssemblies)
        {
            var regType = asm.GetType(registryFullName, throwOnError: false);
            if (regType is null) continue;

            var methods = regType.GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (var i = 0; i < methods.Length; i++)
            {
                var m = methods[i];
                if (!string.Equals(m.Name, methodName, StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length >= 4 &&
                    ps[0].ParameterType == typeof(NodeArena) &&
                    ps[1].ParameterType == typeof(NodeId) &&
                    UnwrapByRef(ps[2].ParameterType) == typeof(ResolvedTheme) &&
                    ps[3].ParameterType == typeof(StyleSheetCache))
                {
                    var args = new object?[ps.Length];
                    args[0] = arena;
                    args[1] = hostRoot;
                    args[2] = theme;
                    args[3] = styleCache;
                    for (var k = 4; k < ps.Length; k++)
                    {
                        var pt = UnwrapByRef(ps[k].ParameterType);
                        args[k] = ps[k].HasDefaultValue ? ps[k].DefaultValue : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
                    }

                    try
                    {
                        m.Invoke(null, args);
                    }
                    catch
                    {
                        // Ignore optional theme registry mismatches.
                    }
                    return;
                }
            }
        }
    }

    private static void InvokeComponentApplyThemeRecursive(
        WowComponent component,
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        HashSet<WowComponent> visited)
    {
        if (!visited.Add(component)) return;

        var type = component.GetType();
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance);
        MethodInfo? standardOverload = null;
        MethodInfo? customTokenOverload = null;

        for (var i = 0; i < methods.Length; i++)
        {
            var m = methods[i];
            if (!string.Equals(m.Name, "ApplyTheme", StringComparison.Ordinal)) continue;
            var ps = m.GetParameters();
            if (ps.Length == 3 &&
                ps[0].ParameterType == typeof(NodeArena) &&
                UnwrapByRef(ps[1].ParameterType) == typeof(ResolvedTheme) &&
                ps[2].ParameterType == typeof(StyleSheetCache))
            {
                standardOverload = m;
                break;
            }
            if (ps.Length >= 4 &&
                ps[0].ParameterType == typeof(NodeArena) &&
                UnwrapByRef(ps[1].ParameterType) == typeof(ResolvedTheme) &&
                ps[3].ParameterType == typeof(StyleSheetCache))
            {
                customTokenOverload = m;
            }
        }

        if (standardOverload is not null)
        {
            try
            {
                standardOverload.Invoke(component, [arena, theme, cache]);
            }
            catch
            {
                // Ignore custom component theme exceptions during preview.
            }
        }
        else if (customTokenOverload is not null)
        {
            try
            {
                var ps = customTokenOverload.GetParameters();
                var tokenType = UnwrapByRef(ps[2].ParameterType);
                var tokenVal = TryConstructComponentToken(tokenType, in theme);
                if (tokenVal is not null)
                {
                    var args = new object?[ps.Length];
                    args[0] = arena;
                    args[1] = theme;
                    args[2] = tokenVal;
                    args[3] = cache;
                    for (var k = 4; k < ps.Length; k++)
                    {
                        args[k] = ps[k].HasDefaultValue ? ps[k].DefaultValue : 0u;
                    }
                    customTokenOverload.Invoke(component, args);
                }
            }
            catch
            {
                // Ignore custom token construction mismatches.
            }
        }

        var children = component.MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            InvokeComponentApplyThemeRecursive(children[i], arena, in theme, cache, visited);
        }
    }

    public static object? TryConstructComponentTokenPublic(Type tokenType, in ResolvedTheme theme)
        => TryConstructComponentToken(tokenType, in theme);

    private static object? TryConstructComponentToken(Type tokenType, in ResolvedTheme theme)
    {
        if (tokenType == typeof(AliasToken)) return theme.Alias;
        if (tokenType == typeof(MapToken)) return theme.Alias.Map;
        if (tokenType == typeof(SeedToken)) return theme.Alias.Map.Seed;

        var fromAlias = tokenType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m =>
                string.Equals(m.Name, "FromAlias", StringComparison.Ordinal) &&
                m.GetParameters().Length >= 1 &&
                UnwrapByRef(m.GetParameters()[0].ParameterType) == typeof(AliasToken));
        if (fromAlias is not null)
        {
            var ps = fromAlias.GetParameters();
            var args = new object?[ps.Length];
            args[0] = theme.Alias;
            for (var i = 1; i < ps.Length; i++)
            {
                var pt = UnwrapByRef(ps[i].ParameterType);
                args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
            }
            return fromAlias.Invoke(null, args);
        }

        return tokenType.IsValueType ? Activator.CreateInstance(tokenType) : null;
    }

    private static Type UnwrapByRef(Type t) => t.IsByRef ? t.GetElementType() ?? t : t;

    private static bool CanConstructDesignTime(Type type)
        => !type.IsAbstract && !type.ContainsGenericParameters &&
           type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length > 0;

    private static ConstructorInfo? FindBestDefaultConstructor(Type type)
    {
        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        ConstructorInfo? best = null;
        for (var i = 0; i < ctors.Length; i++)
        {
            var c = ctors[i];
            var ps = c.GetParameters();
            if (!AllParametersOptionalOrEmpty(ps)) continue;
            if (best is null || ps.Length < best.GetParameters().Length)
            {
                best = c;
            }
        }
        return best;
    }

    private static bool AllParametersOptionalOrEmpty(ParameterInfo[] parameters)
    {
        for (var i = 0; i < parameters.Length; i++)
        {
            if (!parameters[i].IsOptional && !parameters[i].HasDefaultValue)
            {
                return false;
            }
        }
        return true;
    }

    private static object?[] BuildDefaultArguments(ParameterInfo[] parameters)
    {
        if (parameters.Length == 0) return Array.Empty<object?>();
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            args[i] = parameters[i].HasDefaultValue
                ? parameters[i].DefaultValue
                : (parameters[i].ParameterType.IsValueType ? Activator.CreateInstance(parameters[i].ParameterType) : null);
        }
        return args;
    }

    private static List<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return [.. assembly.GetTypes()];
        }
        catch (ReflectionTypeLoadException ex)
        {
            var list = new List<Type>(ex.Types.Length);
            for (var i = 0; i < ex.Types.Length; i++)
            {
                if (ex.Types[i] is { } t) list.Add(t);
            }
            return list;
        }
    }
}
