using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WowUI.Compiler.Core;
using WowUI.Core;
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
        MethodInfo? FactoryMethod);

    public sealed class LoadedPreviewBundle : IDisposable
    {
        private CollectibleShadowLoadContext? _alc;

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
        private readonly Dictionary<string, Assembly> _loadedByName = new(StringComparer.OrdinalIgnoreCase);

        public CollectibleShadowLoadContext(string baseDirectory)
            : base($"WowUIPreview-{Guid.NewGuid():N}", isCollectible: true)
        {
            _baseDirectory = baseDirectory;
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
        var alc = new CollectibleShadowLoadContext(baseDir);
        var writeUtc = File.GetLastWriteTimeUtc(assemblyPath);
        var primary = alc.LoadFromShadowBytes(assemblyPath);
        return new LoadedPreviewBundle(alc, primary, assemblyPath, writeUtc);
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

            if (string.Equals(t.FullName, fullName, StringComparison.Ordinal))
            {
                return t;
            }

            if (bySimpleName is null && string.Equals(t.Name, doc.ComponentName, StringComparison.Ordinal))
            {
                bySimpleName = t;
            }

            if (byFileStem is null && string.Equals(t.Name, fileStem, StringComparison.Ordinal))
            {
                byFileStem = t;
            }
        }

        return bySimpleName ?? byFileStem;
    }

    public static List<DiscoveredScenario> DiscoverScenarios(LoadedPreviewBundle bundle, Type? targetComponentType)
    {
        var scenarios = new List<DiscoveredScenario>();
        if (targetComponentType is null)
        {
            return scenarios;
        }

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
                targetComponentType,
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
                        targetComponentType,
                        method));
                }
            }
        }

        // 3. Always offer the zero-config default scenario when constructible (if not already covered)
        if (CanConstructWithDefaults(targetComponentType))
        {
            scenarios.Insert(0, new DiscoveredScenario(
                new PreviewScenarioInfo(
                    Id: "default",
                    Name: $"Default ({targetComponentType.Name})",
                    Kind: "default"),
                targetComponentType,
                FactoryMethod: null));
        }

        return scenarios;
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

            if (scenario.ComponentType.ContainsGenericParameters)
            {
                error = $"Generic component '{scenario.ComponentType.Name}' requires a static [WowPreview] factory method.";
                return null;
            }

            var ctor = FindBestDefaultConstructor(scenario.ComponentType);
            if (ctor is null)
            {
                error = $"Component '{scenario.ComponentType.Name}' has no parameterless or default-argument constructor. Add a static [WowPreview] factory method to supply preview data.";
                return null;
            }

            var ctorArgs = BuildDefaultArguments(ctor.GetParameters());
            return ctor.Invoke(ctorArgs) as WowComponent;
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

    public static void ApplyThemesToMountedTree(
        LoadedPreviewBundle bundle,
        NodeArena arena,
        NodeId hostRoot,
        WowComponent rootComponent,
        in ResolvedTheme theme,
        StyleSheetCache styleCache)
    {
        // 1. Register full AntDesign / ArcDesign registries if loaded in this preview bundle
        TryInvokeFullThemeRegistry(bundle, "WowUI.AntDesign.AntdFullThemeRegistry", arena, hostRoot, in theme, styleCache);
        TryInvokeFullThemeRegistry(bundle, "WowUI.ArcDesign.ArcFullThemeRegistry", arena, hostRoot, in theme, styleCache);

        // 2. Recursively invoke ApplyTheme on rootComponent and all mounted child components
        var visited = new HashSet<WowComponent>(ReferenceEqualityComparer.Instance);
        InvokeComponentApplyThemeRecursive(rootComponent, arena, in theme, styleCache, visited);

        // 3. Also register scoped stylesheets for any active ScopeId in the arena (covers slot/@for/@if child components
        //    mounted via MountScopedChild that are not listed in MountedChildren).
        RegisterActiveScopeStyleSheets(bundle, arena, hostRoot, in theme);

        // 4. Final single pass to ensure computed styles settle cleanly
        StyleResolver.ResolveTree(arena, hostRoot);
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

                if (!activeScopes.Contains(styleKey.ScopeId))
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
                if (!string.Equals(m.Name, "ApplyFullTheme", StringComparison.Ordinal)) continue;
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
                        args[k] = ps[k].HasDefaultValue ? ps[k].DefaultValue : null;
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

    private static bool CanConstructWithDefaults(Type type)
        => !type.ContainsGenericParameters && FindBestDefaultConstructor(type) is not null;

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
