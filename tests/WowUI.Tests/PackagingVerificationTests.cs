using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using R3;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using Xunit;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Tests;

/// <summary>
/// Verifies NuGet packaging metadata invariants, <c>WowUI.Compiler</c> analyzer and
/// <c>buildTransitive</c> layout, <c>build/pack.ps1</c> PowerShell 5.1 pure-ASCII compliance,
/// solution registration, and developer documentation links (M10-04).
/// </summary>
public sealed partial class PackagingVerificationTests
{
    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVer2Regex();

    [GeneratedRegex(@"\[[^\]]+\]\(([^)\s]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLinkRegex();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate WowUI.slnx above AppContext.BaseDirectory.");
    }

    [Fact]
    public void DirectoryBuildProps_ConfiguresSemVerAotAndNuGetPackagingDefaults()
    {
        var root = FindRepoRoot();
        var propsPath = Path.Combine(root, "Directory.Build.props");
        var doc = XDocument.Load(propsPath);
        var props = doc.Descendants().Where(static e => e.Parent?.Name.LocalName == "PropertyGroup").ToList();

        string? GetProp(string name) => props.FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

        var version = GetProp("Version");
        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.Matches(SemVer2Regex(), version!);

        Assert.Equal("MIT", GetProp("PackageLicenseExpression"));
        Assert.Equal("README.md", GetProp("PackageReadmeFile"));
        Assert.Equal("git", GetProp("RepositoryType"));
        Assert.Equal("true", GetProp("IncludeSymbols"));
        Assert.Equal("snupkg", GetProp("SymbolPackageFormat"));
        Assert.Equal("latest-recommended", GetProp("AnalysisLevel"));

        var ciBuild = props.FirstOrDefault(static e => e.Name.LocalName == "ContinuousIntegrationBuild");
        Assert.NotNull(ciBuild);
        Assert.Contains("GITHUB_ACTIONS", ciBuild!.Attribute("Condition")?.Value ?? string.Empty, StringComparison.Ordinal);

        Assert.Contains(props, static e => e.Name.LocalName == "IsAotCompatible" && e.Value == "true");
        Assert.Contains(props, static e => e.Name.LocalName == "EnableTrimAnalyzer" && e.Value == "true");
        Assert.Contains(props, static e => e.Name.LocalName == "EnableSingleFileAnalyzer" && e.Value == "true");
        Assert.Contains(props, static e => e.Name.LocalName == "IsPackable");

        // Ensure packable library detection is anchored to repo root (not unanchored .Contains('/src/'))
        var packableCond = props
            .Where(static e => e.Name.LocalName == "_WowUiIsPackableLibrary" && e.Attribute("Condition") is not null)
            .Select(static e => e.Attribute("Condition")!.Value)
            .Single();
        Assert.Contains("StartsWith('$(_WowUiNormalizedRoot)src/'", packableCond, StringComparison.Ordinal);
        Assert.DoesNotContain(".Contains('/src/')", packableCond, StringComparison.Ordinal);

        var readmePackItem = doc.Descendants()
            .FirstOrDefault(static e =>
                e.Name.LocalName == "None"
                && (e.Attribute("Include")?.Value ?? string.Empty).EndsWith("README.md", StringComparison.Ordinal)
                && string.Equals(e.Attribute("Pack")?.Value, "true", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(readmePackItem);
    }

    [Fact]
    public void AllPackableSrcProjects_HaveDescriptionsCentralPackageVersionsAndCleanAnalyzerRefs()
    {
        var root = FindRepoRoot();
        var propsDoc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var propsDescriptions = propsDoc.Descendants()
            .Where(static e => e.Name.LocalName == "PropertyGroup")
            .Where(static pg => pg.Elements().Any(static c => c.Name.LocalName == "Description"))
            .Select(static pg => pg.Attribute("Condition")?.Value ?? string.Empty)
            .ToList();

        var srcDir = Path.Combine(root, "src");
        var csprojFiles = Directory.GetFiles(srcDir, "*.csproj", SearchOption.AllDirectories);
        Assert.True(csprojFiles.Length >= 20, $"Expected at least 20 src/ projects, found {csprojFiles.Length}.");

        foreach (var csprojPath in csprojFiles)
        {
            var projectName = Path.GetFileNameWithoutExtension(csprojPath);
            var doc = XDocument.Load(csprojPath);

            // Central Package Management invariant: never hardcode Version on PackageReference in src/
            foreach (var pkgRef in doc.Descendants().Where(static e => e.Name.LocalName == "PackageReference"))
            {
                Assert.Null(pkgRef.Attribute("Version"));
            }

            if (string.Equals(projectName, "WowUI.LanguageServer", StringComparison.Ordinal))
            {
                continue;
            }

            var hasLocalDescription = doc.Descendants()
                .Any(static e => e.Name.LocalName == "Description" && !string.IsNullOrWhiteSpace(e.Value));
            var hasSharedDescription = propsDescriptions.Any(c => c.Contains(projectName, StringComparison.Ordinal));
            Assert.True(
                hasLocalDescription || hasSharedDescription,
                $"Packable library '{projectName}' must declare a NuGet <Description>.");

            // Analyzer references inside packable libraries must use PrivateAssets="all" to avoid bogus nuspec deps
            foreach (var projRef in doc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"))
            {
                var outputItemType = projRef.Attribute("OutputItemType")?.Value
                    ?? projRef.Elements().FirstOrDefault(static c => c.Name.LocalName == "OutputItemType")?.Value;
                if (string.Equals(outputItemType, "Analyzer", StringComparison.OrdinalIgnoreCase))
                {
                    var privateAssets = projRef.Attribute("PrivateAssets")?.Value
                        ?? projRef.Elements().FirstOrDefault(static c => c.Name.LocalName == "PrivateAssets")?.Value;
                    Assert.Equal("all", privateAssets);
                }
            }
        }
    }

    [Fact]
    public void WowUiCompiler_ConfiguresAnalyzerAndTransitivePropsLayout()
    {
        var root = FindRepoRoot();
        var compilerCsprojPath = Path.Combine(root, "src", "WowUI.Compiler", "WowUI.Compiler.csproj");
        var compilerDoc = XDocument.Load(compilerCsprojPath);

        string? GetProp(string name) => compilerDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

        Assert.Equal("netstandard2.0", GetProp("TargetFramework"));
        Assert.Equal("false", GetProp("IncludeBuildOutput"));
        Assert.Equal("false", GetProp("IncludeSymbols"));
        Assert.Equal("true", GetProp("SuppressDependenciesWhenPacking"));
        Assert.Contains("_AddWowUiCompilerAnalyzerToPackage", GetProp("TargetsForTfmSpecificContentInPackage") ?? string.Empty, StringComparison.Ordinal);

        var analyzerTarget = compilerDoc.Descendants()
            .FirstOrDefault(static e =>
                e.Name.LocalName == "TfmSpecificPackageFile"
                && string.Equals(e.Attribute("PackagePath")?.Value, "analyzers/dotnet/cs", StringComparison.Ordinal));
        Assert.NotNull(analyzerTarget);

        var packedPropsItem = compilerDoc.Descendants()
            .FirstOrDefault(static e =>
                e.Name.LocalName == "None"
                && string.Equals(e.Attribute("Pack")?.Value, "true", StringComparison.OrdinalIgnoreCase)
                && (e.Attribute("PackagePath")?.Value ?? string.Empty).Replace('\\', '/') == "buildTransitive/WowUI.Compiler.props");
        Assert.NotNull(packedPropsItem);

        var transitivePropsPath = Path.Combine(root, "src", "WowUI.Compiler", "buildTransitive", "WowUI.Compiler.props");
        Assert.True(File.Exists(transitivePropsPath), "buildTransitive/WowUI.Compiler.props must exist.");

        var propsDoc = XDocument.Load(transitivePropsPath);
        var additionalFiles = propsDoc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "AdditionalFiles");
        var watchItem = propsDoc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "Watch");
        Assert.NotNull(additionalFiles);
        Assert.NotNull(watchItem);
        Assert.Equal(@"**\*.wowui", additionalFiles!.Attribute("Include")?.Value);
        Assert.Equal(@"**\*.wowui", watchItem!.Attribute("Include")?.Value);
        Assert.Contains("bin", additionalFiles.Attribute("Exclude")?.Value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("obj", additionalFiles.Attribute("Exclude")?.Value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildPackScript_IsPureAsciiAndValidatesAnalyzerAndConsumerSmoke()
    {
        var root = FindRepoRoot();
        var packScriptPath = Path.Combine(root, "build", "pack.ps1");
        Assert.True(File.Exists(packScriptPath), "build/pack.ps1 must exist.");

        var bytes = File.ReadAllBytes(packScriptPath);
        var nonAsciiIndex = Array.FindIndex(bytes, static b => b > 127);
        Assert.True(nonAsciiIndex < 0, $"build/pack.ps1 must be pure ASCII, found byte 0x{bytes[Math.Max(0, nonAsciiIndex)]:X2} at offset {nonAsciiIndex}.");

        var text = Encoding.ASCII.GetString(bytes);
        Assert.Contains("#Requires -Version 5.1", text, StringComparison.Ordinal);
        Assert.DoesNotContain(" && ", text, StringComparison.Ordinal);
        Assert.Contains("analyzers/dotnet/cs/WowUI.Compiler.dll", text, StringComparison.Ordinal);
        Assert.Contains("buildTransitive/WowUI.Compiler.props", text, StringComparison.Ordinal);
        Assert.Contains("[NuGetSmoke] PASS", text, StringComparison.Ordinal);
        Assert.Contains("[DesktopNuGetSmoke] PASS", text, StringComparison.Ordinal);
        Assert.Contains("[TemplatesSmoke] PASS", text, StringComparison.Ordinal);
        Assert.Contains("--debug:custom-hive", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DevToolsHostPackages_RemainPhysicallyDecoupledFromCoreHostsAndWowUiSdkIsRemoved()
    {
        var root = FindRepoRoot();
        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.DoesNotContain("WowUI.Sdk", slnxText, StringComparison.OrdinalIgnoreCase);
        Assert.False(
            Directory.Exists(Path.Combine(root, "src", "WowUI.Sdk")),
            "Obsolete src/WowUI.Sdk directory must be removed now that standard NuGet packages flow WowUI.Compiler and prune DevTools in Release.");
        Assert.Contains("Path=\"src/WowUI.Desktop.DevTools/WowUI.Desktop.DevTools.csproj\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"src/WowUI.Mobile.DevTools/WowUI.Mobile.DevTools.csproj\"", slnxText, StringComparison.Ordinal);

        // Option A physical decoupling: WowUI.Desktop and WowUI.Mobile must never directly reference DevTools/HotReload
        foreach (var hostName in new[] { "WowUI.Desktop", "WowUI.Mobile" })
        {
            var hostDoc = XDocument.Load(Path.Combine(root, "src", hostName, $"{hostName}.csproj"));
            var projRefs = hostDoc.Descendants()
                .Where(static e => e.Name.LocalName == "ProjectReference")
                .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
                .ToList();
            Assert.DoesNotContain(projRefs, static r => r.Contains("WowUI.DevTools", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(projRefs, static r => r.Contains("WowUI.HotReload", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void WowUiUmbrellaPackage_TransitiveCompilerFlow_AndNonSdkDevToolsReleasePruning_AreConfigured()
    {
        var root = FindRepoRoot();
        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("Path=\"src/WowUI/WowUI.csproj\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"Directory.Build.targets\"", slnxText, StringComparison.Ordinal);

        // 1. Top-level 'WowUI' umbrella meta-package (Avalonia-style single package for cross-platform UI libraries & plugins)
        var umbrellaPath = Path.Combine(root, "src", "WowUI", "WowUI.csproj");
        Assert.True(File.Exists(umbrellaPath), "src/WowUI/WowUI.csproj must exist.");
        var umbrellaDoc = XDocument.Load(umbrellaPath);
        string? GetUmbrellaProp(string name) => umbrellaDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

        Assert.Equal("WowUI", GetUmbrellaProp("PackageId"));
        Assert.Equal("false", GetUmbrellaProp("IncludeBuildOutput"));
        Assert.Equal("false", GetUmbrellaProp("IncludeSymbols"));

        var umbrellaRefs = umbrellaDoc.Descendants()
            .Where(static e => e.Name.LocalName == "ProjectReference")
            .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();
        foreach (var expectedRef in new[]
        {
            "WowUI.Core.csproj",
            "WowUI.Reactive.csproj",
            "WowUI.Mvvm.csproj",
            "WowUI.Style.csproj",
            "WowUI.Layout.csproj",
            "WowUI.Rendering.Abstractions.csproj",
            "WowUI.Platform.Abstractions.csproj",
            "WowUI.Controls.csproj",
            "WowUI.Hosting.csproj",
            "WowUI.Compiler.csproj"
        })
        {
            Assert.Contains(umbrellaRefs, r => r.EndsWith(expectedRef, StringComparison.Ordinal));
        }

        // 2. WowUI.Core flows WowUI.Compiler from the root, and Directory.Build.targets flows analyzers across runtime packages
        var coreDoc = XDocument.Load(Path.Combine(root, "src", "WowUI.Core", "WowUI.Core.csproj"));
        var coreRefs = coreDoc.Descendants()
            .Where(static e => e.Name.LocalName == "ProjectReference")
            .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();
        Assert.Contains(coreRefs, static r => r.EndsWith("WowUI.Compiler.csproj", StringComparison.Ordinal));

        var dirTargetsText = File.ReadAllText(Path.Combine(root, "Directory.Build.targets"));
        Assert.Contains("<PrivateAssets>none</PrivateAssets>", dirTargetsText, StringComparison.Ordinal);
        Assert.Contains("_WowUiIsolateCompilerProjectReferenceBeforeResolve", dirTargetsText, StringComparison.Ordinal);
        Assert.Contains("_WowUiPruneCompilerFromInRepoRuntimeAssets", dirTargetsText, StringComparison.Ordinal);

        // 3. DevelopmentDependency=true on Compiler and DevTools packages so NuGet adds PrivateAssets=all on direct install
        foreach (var devPkg in new[] { "WowUI.Compiler", "WowUI.Desktop.DevTools", "WowUI.Mobile.DevTools" })
        {
            var devDoc = XDocument.Load(Path.Combine(root, "src", devPkg, $"{devPkg}.csproj"));
            var devDep = devDoc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "DevelopmentDependency")?.Value.Trim();
            Assert.Equal("true", devDep);
        }

        // 4. Non-SDK Release auto-pruning in WowUI.Desktop.DevTools.targets & WowUI.Mobile.DevTools.targets
        var desktopDevTargets = File.ReadAllText(Path.Combine(root, "src", "WowUI.Desktop.DevTools", "buildTransitive", "WowUI.Desktop.DevTools.targets"));
        Assert.Contains("_WowUiDesktopDevToolsActive", desktopDevTargets, StringComparison.Ordinal);
        Assert.Contains("_WowUiPruneInactiveDesktopDevToolsPackageAssets", desktopDevTargets, StringComparison.Ordinal);
        Assert.Contains("WowUI.Compiler.Core", desktopDevTargets, StringComparison.Ordinal);
        Assert.Contains("TrimDepsJsonLibrariesWithoutAssets", desktopDevTargets, StringComparison.Ordinal);

        var mobileDevTargets = File.ReadAllText(Path.Combine(root, "src", "WowUI.Mobile.DevTools", "buildTransitive", "WowUI.Mobile.DevTools.targets"));
        Assert.Contains("_WowUiMobileDevToolsActive", mobileDevTargets, StringComparison.Ordinal);
        Assert.Contains("_WowUiPruneInactiveMobileDevToolsPackageAssets", mobileDevTargets, StringComparison.Ordinal);
        Assert.Contains("TrimDepsJsonLibrariesWithoutAssets", mobileDevTargets, StringComparison.Ordinal);
    }

    [Fact]
    public void InRepoSamples_ComponentLibraries_Templates_AndCrossPlatformDevToolsTrimming_FollowUnifiedPackagingInvariants()
    {
        var root = FindRepoRoot();

        // 1. Root Directory.Build.props / Directory.Build.targets mirror WowUI.Compiler.props + WowUI.Compiler Analyzer
        //    and isolate net472 WowUI.VisualStudio from .NET 11 targets.
        var dirPropsText = File.ReadAllText(Path.Combine(root, "Directory.Build.props"));
        var dirTargetsText = File.ReadAllText(Path.Combine(root, "Directory.Build.targets"));
        Assert.Contains("_WowUiIsSampleProject", dirPropsText, StringComparison.Ordinal);
        Assert.Contains("_WowUiIsSrcUiComponentLibrary", dirPropsText, StringComparison.Ordinal);
        Assert.Contains("_WowUiUsesSourceGenerator", dirPropsText, StringComparison.Ordinal);
        Assert.Contains("WowUI.VisualStudio", dirPropsText, StringComparison.Ordinal);
        Assert.Contains("WowUI.Compiler.props", dirTargetsText, StringComparison.Ordinal);
        Assert.Contains("OutputItemType=\"Analyzer\"", dirTargetsText, StringComparison.Ordinal);
        Assert.Contains("net472", dirTargetsText, StringComparison.Ordinal);

        // 2. WowUI.Core.targets injects WowUI.DevTools.IsSupported / WowUI.HotReload.IsSupported Trim="true" switches
        //    across desktop, mobile (AndroidApplication=true / -ios), and browser app targets.
        var coreTargetsText = File.ReadAllText(Path.Combine(root, "src", "WowUI.Core", "buildTransitive", "WowUI.Core.targets"));
        Assert.Contains("_WowUiIsAnyExecutableApp", coreTargetsText, StringComparison.Ordinal);
        Assert.Contains("AndroidApplication", coreTargetsText, StringComparison.Ordinal);

        // 3. No samples/*.csproj manually references WowUI.Compiler.csproj, declares manual AdditionalFiles,
        //    or guards *.DevTools with a manual Configuration != Release Condition.
        var sampleCsprojs = Directory.GetFiles(Path.Combine(root, "samples"), "*.csproj", SearchOption.AllDirectories);
        Assert.True(sampleCsprojs.Length >= 9, $"Expected at least 9 sample projects, found {sampleCsprojs.Length}.");
        foreach (var sampleCsproj in sampleCsprojs)
        {
            var doc = XDocument.Load(sampleCsproj);
            var projRefs = doc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference").ToList();
            Assert.DoesNotContain(
                projRefs,
                static r => (r.Attribute("Include")?.Value ?? string.Empty).Contains("WowUI.Compiler.csproj", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(doc.Descendants(), static e => e.Name.LocalName == "AdditionalFiles");

            foreach (var devRef in projRefs.Where(static r => (r.Attribute("Include")?.Value ?? string.Empty).Contains(".DevTools.csproj", StringComparison.OrdinalIgnoreCase)))
            {
                Assert.Null(devRef.Attribute("Condition"));
            }

            foreach (var devImport in doc.Descendants().Where(static e =>
                         e.Name.LocalName == "Import"
                         && (e.Attribute("Project")?.Value ?? string.Empty).Contains(".DevTools.targets", StringComparison.OrdinalIgnoreCase)))
            {
                Assert.Null(devImport.Attribute("Condition"));
            }
        }

        // Demo.Mobile inherits $(Version) rather than hardcoding ApplicationDisplayVersion.
        var demoMobileDoc = XDocument.Load(Path.Combine(root, "samples", "WowUI.Demo.Mobile", "WowUI.Demo.Mobile.csproj"));
        var displayVersions = demoMobileDoc.Descendants()
            .Where(static e => e.Name.LocalName == "ApplicationDisplayVersion")
            .Select(static e => e.Value.Trim())
            .ToList();
        Assert.NotEmpty(displayVersions);
        Assert.All(displayVersions, static v => Assert.Equal("$(Version)", v));

        // 4. UI component / style / icon libraries in src/ do not duplicate manual WowUI.Compiler analyzer refs or AdditionalFiles.
        foreach (var libName in new[]
                 {
                     "WowUI.AntDesign",
                     "WowUI.AntDesign.Mobile",
                     "WowUI.AntDesign.Charts",
                     "WowUI.AntDesign.Web3",
                     "WowUI.AntDesign.X",
                     "WowUI.ArcDesign",
                     "WowUI.Style",
                     "WowUI.Lucide.Icons"
                 })
        {
            var libDoc = XDocument.Load(Path.Combine(root, "src", libName, $"{libName}.csproj"));
            Assert.DoesNotContain(libDoc.Descendants(), static e => e.Name.LocalName == "AdditionalFiles");
            Assert.DoesNotContain(
                libDoc.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"),
                static r => (r.Attribute("Include")?.Value ?? string.Empty).Contains("WowUI.Compiler.csproj", StringComparison.OrdinalIgnoreCase));
        }

        // 5. All 5 templates rely on WowUI.Core.props for LangVersion, wowui-mobile includes unconditional WowUI.Mobile.DevTools,
        //    and build/set-version.ps1 synchronizes wowui-mobile <ApplicationDisplayVersion>.
        foreach (var tplCsproj in Directory.GetFiles(Path.Combine(root, "templates"), "*.csproj", SearchOption.AllDirectories))
        {
            var tplDoc = XDocument.Load(tplCsproj);
            Assert.DoesNotContain(tplDoc.Descendants(), static e => e.Name.LocalName == "LangVersion");
        }

        var mobileTplDoc = XDocument.Load(Path.Combine(root, "templates", "wowui-mobile", "WowUIMobileApp.csproj"));
        var mobileTplPkgs = mobileTplDoc.Descendants()
            .Where(static e => e.Name.LocalName == "PackageReference")
            .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();
        Assert.Contains("WowUI.Mobile.DevTools", mobileTplPkgs);

        var setVersionText = File.ReadAllText(Path.Combine(root, "build", "set-version.ps1"));
        Assert.Contains("ApplicationDisplayVersion", setVersionText, StringComparison.Ordinal);
    }

    [Fact]
    public void WowUiTemplates_ConfiguresPackageTypeAllFiveManifestsAndMatchesRepoVersion()
    {
        var root = FindRepoRoot();
        var propsDoc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var repoVersion = propsDoc.Descendants()
            .First(static e => e.Parent?.Name.LocalName == "PropertyGroup" && e.Name.LocalName == "Version")
            .Value.Trim();

        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("Path=\"src/WowUI.Templates/WowUI.Templates.csproj\"", slnxText, StringComparison.Ordinal);

        var csprojPath = Path.Combine(root, "src", "WowUI.Templates", "WowUI.Templates.csproj");
        Assert.True(File.Exists(csprojPath), "src/WowUI.Templates/WowUI.Templates.csproj must exist.");
        var csprojDoc = XDocument.Load(csprojPath);
        string? GetProp(string name) => csprojDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

        Assert.Equal("Template", GetProp("PackageType"));
        Assert.Equal("WowUI.Templates", GetProp("PackageId"));
        Assert.Equal("false", GetProp("IncludeBuildOutput"));
        Assert.Equal("false", GetProp("IncludeSymbols"));
        Assert.Equal("true", GetProp("NoDefaultExcludes"));
        Assert.Equal("true", GetProp("SuppressDependenciesWhenPacking"));
        Assert.False(string.IsNullOrWhiteSpace(GetProp("Description")));

        (string ShortName, string SourceName)[] expectedTemplates =
        [
            ("wowui-desktop", "WowUIApp"),
            ("wowui-antd", "WowUIAntdApp"),
            ("wowui-arc", "WowUIArcApp"),
            ("wowui-mobile", "WowUIMobileApp"),
            ("wowui-wasm", "WowUIWasmApp")
        ];

        var seenIdentities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (shortName, sourceName) in expectedTemplates)
        {
            var templateDir = Path.Combine(root, "templates", shortName);
            var manifestPath = Path.Combine(templateDir, ".template.config", "template.json");
            Assert.True(File.Exists(manifestPath), $"Template manifest missing: {manifestPath}");

            using var json = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var obj = json.RootElement;
            Assert.Equal(shortName, obj.GetProperty("shortName").GetString());
            Assert.Equal(sourceName, obj.GetProperty("sourceName").GetString());
            var identity = obj.GetProperty("identity").GetString();
            Assert.False(string.IsNullOrWhiteSpace(identity));
            Assert.True(seenIdentities.Add(identity!), $"Duplicate template identity '{identity}'.");
            Assert.Equal("project", obj.GetProperty("tags").GetProperty("type").GetString());
            Assert.Equal("C#", obj.GetProperty("tags").GetProperty("language").GetString());
            Assert.Equal(repoVersion, obj.GetProperty("symbols").GetProperty("WowUIVersion").GetProperty("defaultValue").GetString());

            var templateCsproj = Path.Combine(templateDir, $"{sourceName}.csproj");
            Assert.True(File.Exists(templateCsproj), $"Template project missing: {templateCsproj}");
            var templateCsprojText = File.ReadAllText(templateCsproj);
            Assert.Contains($"Version=\"{repoVersion}\"", templateCsprojText, StringComparison.Ordinal);

            if (shortName is "wowui-desktop" or "wowui-antd" or "wowui-arc")
            {
                var fpsSymbol = obj.GetProperty("symbols").GetProperty("fps");
                Assert.Equal("vsync", fpsSymbol.GetProperty("defaultValue").GetString());
                Assert.True(fpsSymbol.TryGetProperty("onlyIf", out var onlyIf) && onlyIf.GetArrayLength() > 0,
                    $"Template '{shortName}' fps symbol must guard replacement with onlyIf so UI VSync labels stay intact.");

                var programCs = File.ReadAllText(Path.Combine(templateDir, "Program.cs"));
                Assert.Contains("TargetFps", programCs, StringComparison.Ordinal);
                Assert.Contains("TryParseTargetFps(\"vsync\"", programCs, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void DeveloperDocs_ExistAreRegisteredInSolutionAndHaveValidLinksAndCoverage()
    {
        var root = FindRepoRoot();
        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));

        string[] expectedDocs =
        [
            "docs/GETTING_STARTED.md",
            "docs/WOWUI_SYNTAX.md",
            "docs/COMPONENTS.md",
            "docs/VERSIONING.md",
            "docs/BENCHMARKS_AND_AOT.md",
            "docs/CROSS_PLATFORM.md"
        ];

        foreach (var relDoc in expectedDocs)
        {
            Assert.Contains($"Path=\"{relDoc}\"", slnxText, StringComparison.Ordinal);

            var fullPath = Path.Combine(root, relDoc.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing developer doc: {relDoc}");

            var content = File.ReadAllText(fullPath);
            Assert.True(content.Length > 500, $"Developer doc '{relDoc}' appears unexpectedly short.");

            var docDir = Path.GetDirectoryName(fullPath)!;
            foreach (Match match in MarkdownLinkRegex().Matches(content))
            {
                var target = match.Groups[1].Value;
                if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith('#'))
                {
                    continue;
                }

                var hashIdx = target.IndexOf('#', StringComparison.Ordinal);
                var filePart = hashIdx >= 0 ? target[..hashIdx] : target;
                if (string.IsNullOrWhiteSpace(filePart))
                {
                    continue;
                }

                var resolved = Path.GetFullPath(Path.Combine(docDir, filePart.Replace('/', Path.DirectorySeparatorChar)));
                Assert.True(
                    File.Exists(resolved) || Directory.Exists(resolved),
                    $"Broken relative link '{target}' in {relDoc} (resolved to '{resolved}').");
            }
        }

        Assert.Contains("Path=\"build/pack.ps1\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"build/set-version.ps1\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"README.md\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"README.en.md\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"build/visual-diff.ps1\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"build/check-aot-budget.ps1\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"build/aot-budgets.json\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"benchmarks/WowUI.Benchmarks/WowUI.Benchmarks.csproj\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"samples/WowUI.Demo.Mobile/WowUI.Demo.Mobile.csproj\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"samples/WowUI.Demo.Browser/WowUI.Demo.Browser.csproj\"", slnxText, StringComparison.Ordinal);

        // Confirm Demo.Mobile and Demo.Browser stay non-packable (still strictly 21 packable src/ libraries)
        foreach (var sampleProj in new[]
        {
            Path.Combine(root, "samples", "WowUI.Demo.Mobile", "WowUI.Demo.Mobile.csproj"),
            Path.Combine(root, "samples", "WowUI.Demo.Browser", "WowUI.Demo.Browser.csproj")
        })
        {
            var sampleDoc = XDocument.Load(sampleProj);
            var isPackable = sampleDoc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "IsPackable")?.Value.Trim();
            Assert.Equal("false", isPackable);
        }

        var packableSrcCount = Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Count(static p => !string.Equals(Path.GetFileNameWithoutExtension(p), "WowUI.LanguageServer", StringComparison.Ordinal));
        Assert.True(packableSrcCount >= 21, $"Expected at least 21 packable src/ libraries, found {packableSrcCount}.");

        // Verify docs/COMPONENTS.md covers all 22 M7 AntD ComponentTokens
        var componentsDoc = File.ReadAllText(Path.Combine(root, "docs", "COMPONENTS.md"));
        string[] all22Tokens =
        [
            "ButtonToken", "TypographyToken", "DividerToken", "SpaceToken",
            "InputToken", "CheckboxToken", "RadioToken", "SwitchToken", "SelectToken", "FormToken",
            "CardToken", "TagToken", "BadgeToken", "TabsToken", "ListToken", "TableToken",
            "ModalToken", "MessageToken", "NotificationToken", "TooltipToken", "PopoverToken", "SpinToken"
        ];
        foreach (var token in all22Tokens)
        {
            Assert.Contains(token, componentsDoc, StringComparison.Ordinal);
        }

        // Verify docs/WOWUI_SYNTAX.md documents all 17 compiler diagnostic codes
        var syntaxDoc = File.ReadAllText(Path.Combine(root, "docs", "WOWUI_SYNTAX.md"));
        string[] allDiagnostics =
        [
            "WOW001", "WOW002", "WOW003", "WOW004", "WOW005", "WOW006", "WOW007", "WOW008",
            "WOW009", "WOW010", "WOW011", "WOW012", "WOW013", "WOW014", "WOW015", "WOW016", "WOW020"
        ];
        foreach (var code in allDiagnostics)
        {
            Assert.Contains(code, syntaxDoc, StringComparison.Ordinal);
        }

        // Verify docs/CROSS_PLATFORM.md documents all 6 platforms and confirmed D-01/D-02/D-05 decisions
        var crossPlatformDoc = File.ReadAllText(Path.Combine(root, "docs", "CROSS_PLATFORM.md"));
        foreach (var marker in new[] { "Windows", "macOS", "Linux", "Android", "iOS", "WebAssembly", "D-01", "D-02", "D-05" })
        {
            Assert.Contains(marker, crossPlatformDoc, StringComparison.Ordinal);
        }

        // Verify every <File> and <Project> path declared in WowUI.slnx exists on disk
        var slnxDoc = XDocument.Load(Path.Combine(root, "WowUI.slnx"));
        var slnxPaths = slnxDoc.Descendants()
            .Where(static e => e.Name.LocalName is "File" or "Project")
            .Select(static e => e.Attribute("Path")?.Value)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .ToList();
        Assert.NotEmpty(slnxPaths);
        foreach (var relPath in slnxPaths)
        {
            var fullPath = Path.Combine(root, relPath!.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"WowUI.slnx references missing file: {relPath}");
        }
    }

    [Fact]
    public void ReactivePackages_D02Metadata_MarksR3PrimaryAndRxOfficialCompatibility()
    {
        var root = FindRepoRoot();
        var r3Doc = XDocument.Load(Path.Combine(root, "src", "WowUI.Reactive.R3", "WowUI.Reactive.R3.csproj"));
        var rxDoc = XDocument.Load(Path.Combine(root, "src", "WowUI.Reactive.Rx", "WowUI.Reactive.Rx.csproj"));

        var r3Desc = r3Doc.Descendants().First(static e => e.Name.LocalName == "Description").Value;
        var rxDesc = rxDoc.Descendants().First(static e => e.Name.LocalName == "Description").Value;

        Assert.Contains("Primary", r3Desc, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Native AOT", r3Desc, StringComparison.Ordinal);
        Assert.Contains("WebAssembly", r3Desc, StringComparison.Ordinal);

        Assert.Contains("compatibility", rxDesc, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("System.Reactive", rxDesc, StringComparison.Ordinal);
        Assert.Contains("WowUI.Reactive.R3", rxDesc, StringComparison.Ordinal);
    }

    [Fact]
    public void WowUiR3Extensions_BindToSignal_DebounceFrame_And_SubscribeWith_WorkDeterministicallyWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var frameProvider = new WowUiR3FrameProvider(scheduler);
        var disposables = new DisposableBag();

        using var bindSubject = new R3.Subject<string>();
        var existingSignal = new Signal<string>("start", scheduler);
        var bound = bindSubject
            .DebounceFrame(2, frameProvider)
            .BindToSignal(existingSignal, ref disposables);
        Assert.Same(existingSignal, bound);

        using var throttleFirstSubject = new R3.Subject<int>();
        var firstSig = throttleFirstSubject
            .ThrottleFirstFrame(2, frameProvider)
            .ToSignal(0, ref disposables, scheduler);

        using var throttleLastSubject = new R3.Subject<int>();
        var lastSig = throttleLastSubject
            .ThrottleLastFrame(2, frameProvider)
            .ToSignal(0, ref disposables, scheduler);

        using var callbackSubject = new R3.Subject<string>();
        var callbackLog = new List<string>();
        ReactiveScheduler? seenAmbient = null;
        callbackSubject.SubscribeWith(
            v =>
            {
                seenAmbient = ReactiveScheduler.Current;
                callbackLog.Add(v);
            },
            ref disposables,
            scheduler);

        using var statefulSubject = new R3.Subject<int>();
        var statefulLog = new List<int>();
        statefulSubject.SubscribeWith(
            statefulLog,
            static (value, target) => target.Add(value * 10),
            ref disposables,
            scheduler);

        // DebounceFrame(2) waits for 2 quiet frames before updating existingSignal
        bindSubject.OnNext("a");
        frameProvider.AdvanceFrame();
        bindSubject.OnNext("ab");
        frameProvider.AdvanceFrame();
        scheduler.FlushFrame();
        Assert.Equal("start", existingSignal.Value);

        frameProvider.AdvanceFrame();
        scheduler.FlushFrame();
        Assert.Equal("ab", existingSignal.Value);

        // ThrottleFirstFrame(2) emits leading value, suppresses within 2-frame window
        throttleFirstSubject.OnNext(1);
        throttleFirstSubject.OnNext(2);
        scheduler.FlushFrame();
        Assert.Equal(1, firstSig.Value);
        frameProvider.AdvanceFrames(2);
        throttleFirstSubject.OnNext(3);
        scheduler.FlushFrame();
        Assert.Equal(3, firstSig.Value);

        // ThrottleLastFrame(2) emits latest value after 2-frame window
        throttleLastSubject.OnNext(10);
        throttleLastSubject.OnNext(20);
        frameProvider.AdvanceFrames(2);
        scheduler.FlushFrame();
        Assert.Equal(20, lastSig.Value);

        // SubscribeWith marshals cross-thread emissions onto scheduler inside its ambient scope
        var bgThread = new Thread(() =>
        {
            callbackSubject.OnNext("from-bg");
            statefulSubject.OnNext(7);
        })
        { IsBackground = true };
        bgThread.Start();
        bgThread.Join();

        Assert.Empty(callbackLog);
        Assert.Empty(statefulLog);

        scheduler.FlushFrame();
        Assert.Equal(["from-bg"], callbackLog);
        Assert.Equal([70], statefulLog);
        Assert.Same(scheduler, seenAmbient);

        // Queue values right before component unmount/dispose -> must be dropped cleanly
        callbackSubject.OnNext("stale");
        statefulSubject.OnNext(99);
        bindSubject.OnNext("stale-bind");
        disposables.Dispose();

        frameProvider.AdvanceFrames(3);
        scheduler.FlushFrame();
        Assert.Equal(["from-bg"], callbackLog);
        Assert.Equal([70], statefulLog);
        Assert.Equal("ab", existingSignal.Value);
        Assert.Equal(0, frameProvider.ActiveWorkItemCount);
    }

    [Fact]
    public void PackedCompilerNupkg_WhenPresentInArtifacts_MatchesAnalyzerContract()
    {
        var root = FindRepoRoot();
        var propsDoc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var version = propsDoc.Descendants().First(static e => e.Name.LocalName == "Version").Value.Trim();
        var compilerNupkg = Path.Combine(root, "artifacts", "nupkgs", $"WowUI.Compiler.{version}.nupkg");

        if (!File.Exists(compilerNupkg))
        {
            return;
        }

        using var archive = ZipFile.OpenRead(compilerNupkg);
        var entries = archive.Entries
            .Select(static e => e.FullName.Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("analyzers/dotnet/cs/WowUI.Compiler.dll", entries);
        Assert.Contains("buildTransitive/WowUI.Compiler.props", entries);
        Assert.Contains("README.md", entries);
        Assert.DoesNotContain(entries, static e => e.StartsWith("lib/", StringComparison.Ordinal));
    }

    [Fact]
    public void CiWorkflow_HasValidYamlStructureRequiredJobsAndSolutionRegistration()
    {
        var root = FindRepoRoot();
        var ciPath = Path.Combine(root, ".github", "workflows", "ci.yml");
        Assert.True(File.Exists(ciPath), ".github/workflows/ci.yml must exist.");

        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("Path=\".github/workflows/ci.yml\"", slnxText, StringComparison.Ordinal);

        var bytes = File.ReadAllBytes(ciPath);
        var nonAsciiIndex = Array.FindIndex(bytes, static b => b > 127);
        Assert.True(nonAsciiIndex < 0, $".github/workflows/ci.yml should be pure ASCII, found byte 0x{bytes[Math.Max(0, nonAsciiIndex)]:X2}.");

        var content = Encoding.ASCII.GetString(bytes);
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        // YAML structural invariants: no leading tab indentation, balanced GitHub Actions expressions ${{ ... }}
        var inBlockScalar = false;
        var blockIndent = 0;
        var topLevelKeys = new HashSet<string>(StringComparer.Ordinal);
        var jobKeys = new HashSet<string>(StringComparer.Ordinal);
        var inJobs = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0)
            {
                continue;
            }

            var trimmed = line.TrimStart(' ');
            var indent = line.Length - trimmed.Length;
            Assert.False(trimmed.StartsWith('\t'), $"Tab indentation is invalid in YAML (line {i + 1}).");

            if (inBlockScalar)
            {
                if (indent > blockIndent)
                {
                    continue;
                }
                inBlockScalar = false;
            }

            if (trimmed.StartsWith('#'))
            {
                continue;
            }

            // Verify balanced ${{ ... }} expressions on every YAML metadata line
            var searchPos = 0;
            while (true)
            {
                var openIdx = line.IndexOf("${{", searchPos, StringComparison.Ordinal);
                if (openIdx < 0) break;
                var closeIdx = line.IndexOf("}}", openIdx + 3, StringComparison.Ordinal);
                Assert.True(closeIdx > openIdx, $"Unclosed GitHub Actions expression on line {i + 1}: {line}");
                searchPos = closeIdx + 2;
            }

            if (indent == 0 && trimmed.Contains(':', StringComparison.Ordinal))
            {
                var key = trimmed[..trimmed.IndexOf(':', StringComparison.Ordinal)].Trim();
                topLevelKeys.Add(key);
                inJobs = string.Equals(key, "jobs", StringComparison.Ordinal);
            }
            else if (inJobs && indent == 2 && trimmed.Contains(':', StringComparison.Ordinal))
            {
                var jobKey = trimmed[..trimmed.IndexOf(':', StringComparison.Ordinal)].Trim();
                jobKeys.Add(jobKey);
            }

            if (trimmed.EndsWith(": |", StringComparison.Ordinal) || trimmed.EndsWith(": >", StringComparison.Ordinal))
            {
                inBlockScalar = true;
                blockIndent = indent;
            }
        }

        Assert.Contains("name", topLevelKeys);
        Assert.Contains("on", topLevelKeys);
        Assert.Contains("permissions", topLevelKeys);
        Assert.Contains("concurrency", topLevelKeys);
        Assert.Contains("jobs", topLevelKeys);

        // Required jobs from M10-05 & M26-02 (full 6-platform coverage, with Linux decoupled from macOS queue)
        Assert.Contains("commit-attribution-guard", jobKeys);
        Assert.Contains("windows-x64", jobKeys);
        Assert.Contains("linux-x64", jobKeys);
        Assert.Contains("macos-arm64", jobKeys);
        Assert.Contains("vscode-extension", jobKeys);
        Assert.Contains("ios-simulator", jobKeys);
        Assert.Contains("android-apk", jobKeys);
        Assert.Contains("wasm-publish", jobKeys);

        // Verify vscode-extension depends only on commit-attribution-guard + linux-x64 (never blocked by macos-arm64 queue)
        var vsCodeSectionStart = content.IndexOf("\n  vscode-extension:\n", StringComparison.Ordinal);
        Assert.True(vsCodeSectionStart >= 0, "Expected vscode-extension job section in ci.yml.");
        var vsCodeStepsStart = content.IndexOf("\n    steps:\n", vsCodeSectionStart, StringComparison.Ordinal);
        Assert.True(vsCodeStepsStart > vsCodeSectionStart, "Expected steps section in vscode-extension job.");
        var vsCodeHeader = content[vsCodeSectionStart..vsCodeStepsStart];
        Assert.Contains("- linux-x64", vsCodeHeader, StringComparison.Ordinal);
        Assert.DoesNotContain("- macos-arm64", vsCodeHeader, StringComparison.Ordinal);
        Assert.DoesNotContain("- cross-platform", vsCodeHeader, StringComparison.Ordinal);

        // Verify key job commands and platform matrix coverage
        Assert.Contains(".githooks/commit-msg", content, StringComparison.Ordinal);
        Assert.Contains("windows-latest", content, StringComparison.Ordinal);
        Assert.Contains("ubuntu-latest", content, StringComparison.Ordinal);
        Assert.Contains("macos-latest", content, StringComparison.Ordinal);
        Assert.Contains("linux-x64", content, StringComparison.Ordinal);
        Assert.Contains("osx-arm64", content, StringComparison.Ordinal);
        Assert.Contains("--no-incremental -warnaserror", content, StringComparison.Ordinal);
        Assert.Contains("samples/WowUI.Demo.Desktop", content, StringComparison.Ordinal);
        Assert.Contains("samples/WowUI.Demo.Gallery", content, StringComparison.Ordinal);
        Assert.Contains("samples/WowUI.Demo.HotReload", content, StringComparison.Ordinal);
        Assert.Contains("samples/WowUI.Demo.Mobile", content, StringComparison.Ordinal);
        Assert.Contains("samples/WowUI.Demo.Browser", content, StringComparison.Ordinal);
        Assert.Contains("CrossPlatformDesktopTests", content, StringComparison.Ordinal);
        Assert.Contains("MobilePlatformTests", content, StringComparison.Ordinal);
        Assert.Contains("SkiaWasmBackendTests", content, StringComparison.Ordinal);
        Assert.Contains("src/WowUI.LanguageServer", content, StringComparison.Ordinal);
        Assert.Contains("check-aot-budget.ps1 -SkipGpu", content, StringComparison.Ordinal);
        Assert.Contains("pack.ps1", content, StringComparison.Ordinal);
        Assert.Contains("actions/checkout@v7", content, StringComparison.Ordinal);
        Assert.Contains("actions/setup-dotnet@v6", content, StringComparison.Ordinal);
        Assert.Contains("actions/upload-artifact@v7", content, StringComparison.Ordinal);
        Assert.Contains("actions/download-artifact@v8", content, StringComparison.Ordinal);
        Assert.DoesNotContain("actions/checkout@v4", content, StringComparison.Ordinal);
        Assert.DoesNotContain("actions/setup-dotnet@v4", content, StringComparison.Ordinal);
        Assert.DoesNotContain("actions/upload-artifact@v4", content, StringComparison.Ordinal);
        Assert.DoesNotContain("actions/download-artifact@v4", content, StringComparison.Ordinal);
        Assert.Contains("dotnet-quality: preview", content, StringComparison.Ordinal);
        Assert.Contains("wowui-lsp-linux-x64", content, StringComparison.Ordinal);
        Assert.Contains("WOWUI_LSP_PATH", content, StringComparison.Ordinal);
        Assert.Contains("bun test", content, StringComparison.Ordinal);
        Assert.Contains("bun test samples/WowUI.Demo.Browser/test/skwasm-host.test.js", content, StringComparison.Ordinal);
        Assert.Contains("bun run package", content, StringComparison.Ordinal);
        Assert.Contains(".vsix", content, StringComparison.Ordinal);
        Assert.Contains("tooling/vscode-wowui", content, StringComparison.Ordinal);
        Assert.Contains("check-visual-regression.ps1", content, StringComparison.Ordinal);
        Assert.Contains("EnableAndroidTarget=true", content, StringComparison.Ordinal);
        Assert.Contains("AndroidPackageFormat=apk", content, StringComparison.Ordinal);
        Assert.Contains("libimpeller\\.so", content, StringComparison.Ordinal);
        Assert.Contains("EnableWasmTarget=true", content, StringComparison.Ordinal);
        Assert.Contains("wasm-tools", content, StringComparison.Ordinal);
        Assert.Contains("dotnet.native*.wasm", content, StringComparison.Ordinal);
    }

    [Fact]
    public void VisualRegressionGate_ScriptIsPureAsciiAndCompressedGoldenBaselinesAreValidBmps()
    {
        var root = FindRepoRoot();
        var scriptPath = Path.Combine(root, "build", "check-visual-regression.ps1");
        Assert.True(File.Exists(scriptPath), "build/check-visual-regression.ps1 must exist.");

        var bytes = File.ReadAllBytes(scriptPath);
        Assert.Equal(0, bytes.Count(static b => b > 0x7F));
        var text = Encoding.ASCII.GetString(bytes);
        Assert.Contains("#Requires -Version 5.1", text, StringComparison.Ordinal);
        Assert.DoesNotContain(" && ", text, StringComparison.Ordinal);
        Assert.Contains("visual-diff.ps1", text, StringComparison.Ordinal);
        Assert.Contains("--deterministic", text, StringComparison.Ordinal);
        Assert.Contains("[VisualRegressionGate] PASS", text, StringComparison.Ordinal);

        string[] baselines = ["showcase-light.bmp.gz", "showcase-dark.bmp.gz"];
        byte[]? lightBmp = null;
        byte[]? darkBmp = null;
        foreach (var file in baselines)
        {
            var gzPath = Path.Combine(root, "tests", "visual-baselines", file);
            Assert.True(File.Exists(gzPath), $"Missing golden baseline: {gzPath}");
            using var fs = File.OpenRead(gzPath);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            var bmp = ms.ToArray();
            Assert.True(bmp.Length > 54 && bmp[0] == (byte)'B' && bmp[1] == (byte)'M');
            if (file.Contains("light", StringComparison.Ordinal)) lightBmp = bmp;
            else darkBmp = bmp;
        }

        // Golden Light & Dark baselines must self-match 0% and mutually diverge sharply.
        var selfLight = VisualRegressionComparer.Compare(lightBmp!, lightBmp!);
        Assert.True(selfLight.IsMatch);
        Assert.Equal(0, selfLight.MismatchedPixels);

        var crossTheme = VisualRegressionComparer.Compare(lightBmp!, darkBmp!);
        Assert.False(crossTheme.IsMatch);
    }

    [Fact]
    public void ReleaseMetadata_RootLicenseChangelogAndDirectoryBuildPropsMatchCurrentVersion()
    {
        var root = FindRepoRoot();
        var propsDoc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var props = propsDoc.Descendants()
            .Where(static e => e.Parent?.Name.LocalName == "PropertyGroup")
            .ToList();

        string? GetProp(string name) => props.FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

        var repoVersion = GetProp("Version");
        Assert.False(string.IsNullOrWhiteSpace(repoVersion));
        Assert.Matches(SemVer2Regex(), repoVersion!);

        Assert.Equal("https://github.com/joesdu/wow-ui", GetProp("RepositoryUrl"));
        Assert.Equal("https://joesdu.github.io/wow-ui/", GetProp("PackageProjectUrl"));
        var releaseNotes = GetProp("PackageReleaseNotes");
        Assert.False(string.IsNullOrWhiteSpace(releaseNotes));
        Assert.Contains("CHANGELOG.md", releaseNotes!, StringComparison.Ordinal);
        Assert.Contains(repoVersion!, releaseNotes!, StringComparison.Ordinal);

        var licensePath = Path.Combine(root, "LICENSE");
        Assert.True(File.Exists(licensePath), "Root LICENSE file must exist.");
        var licenseText = File.ReadAllText(licensePath);
        Assert.Contains("MIT License", licenseText, StringComparison.Ordinal);
        Assert.Contains("Permission is hereby granted, free of charge", licenseText, StringComparison.Ordinal);

        var changelogPath = Path.Combine(root, "CHANGELOG.md");
        Assert.True(File.Exists(changelogPath), "Root CHANGELOG.md file must exist.");
        var changelogText = File.ReadAllText(changelogPath);
        Assert.Contains($"## [{repoVersion}]", changelogText, StringComparison.Ordinal);

        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("Path=\"LICENSE\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"CHANGELOG.md\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"docs/playground/README.md\"", slnxText, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseAndPagesWorkflows_ArePureAsciiWithoutBomAndContainRequiredJobs()
    {
        var root = FindRepoRoot();
        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));

        // 1. GitHub Pages Skwasm Playground workflow
        var pagesPath = Path.Combine(root, ".github", "workflows", "pages.yml");
        Assert.True(File.Exists(pagesPath), ".github/workflows/pages.yml must exist.");
        Assert.Contains("Path=\".github/workflows/pages.yml\"", slnxText, StringComparison.Ordinal);

        var (pagesTopKeys, pagesJobs, pagesContent) = ParseAndValidateAsciiWorkflow(pagesPath);
        Assert.Contains("name", pagesTopKeys);
        Assert.Contains("on", pagesTopKeys);
        Assert.Contains("permissions", pagesTopKeys);
        Assert.Contains("concurrency", pagesTopKeys);
        Assert.Contains("jobs", pagesTopKeys);
        Assert.Contains("build-and-deploy", pagesJobs);
        Assert.Contains("samples/WowUI.Demo.Browser/WowUI.Demo.Browser.csproj", pagesContent, StringComparison.Ordinal);
        Assert.Contains("EnableWasmTarget=true", pagesContent, StringComparison.Ordinal);
        Assert.Contains("_site/playground", pagesContent, StringComparison.Ordinal);
        Assert.Contains("contents: write", pagesContent, StringComparison.Ordinal);
        Assert.Contains("actions/checkout@v7", pagesContent, StringComparison.Ordinal);
        Assert.Contains("actions/setup-dotnet@v6", pagesContent, StringComparison.Ordinal);
        Assert.Contains("git push origin gh-pages", pagesContent, StringComparison.Ordinal);
        Assert.Contains("release:", pagesContent, StringComparison.Ordinal);
        Assert.Contains("types: [published]", pagesContent, StringComparison.Ordinal);
        Assert.Contains("\"site/**\"", pagesContent, StringComparison.Ordinal);
        Assert.Contains("\"docs/**\"", pagesContent, StringComparison.Ordinal);
        Assert.Contains("\"CHANGELOG.md\"", pagesContent, StringComparison.Ordinal);
        Assert.Contains("\"Directory.Build.props\"", pagesContent, StringComparison.Ordinal);
        Assert.Contains("build-pages.ps1", pagesContent, StringComparison.Ordinal);
        Assert.Contains("set-version.ps1", pagesContent, StringComparison.Ordinal);

        // 2. NuGet Trusted Publishing + VS Code & Visual Studio VSIX GitHub Release workflow
        var releasePath = Path.Combine(root, ".github", "workflows", "release.yml");
        Assert.True(File.Exists(releasePath), ".github/workflows/release.yml must exist.");
        Assert.Contains("Path=\".github/workflows/release.yml\"", slnxText, StringComparison.Ordinal);

        var (releaseTopKeys, releaseJobs, releaseContent) = ParseAndValidateAsciiWorkflow(releasePath);
        Assert.Contains("name", releaseTopKeys);
        Assert.Contains("on", releaseTopKeys);
        Assert.Contains("permissions", releaseTopKeys);
        Assert.Contains("concurrency", releaseTopKeys);
        Assert.Contains("jobs", releaseTopKeys);
        Assert.Contains("nuget-pack-and-publish", releaseJobs);
        Assert.Contains("vscode-marketplace-build", releaseJobs);
        Assert.Contains("vscode-marketplace-publish", releaseJobs);
        Assert.Contains("vs-marketplace-build-and-publish", releaseJobs);
        Assert.Contains("github-release", releaseJobs);
        Assert.Contains("actions/checkout@v7", releaseContent, StringComparison.Ordinal);
        Assert.Contains("actions/setup-dotnet@v6", releaseContent, StringComparison.Ordinal);
        Assert.Contains("actions/upload-artifact@v7", releaseContent, StringComparison.Ordinal);
        Assert.Contains("actions/download-artifact@v8", releaseContent, StringComparison.Ordinal);
        Assert.Contains("actions/setup-node@v7", releaseContent, StringComparison.Ordinal);
        Assert.Contains("types: [published]", releaseContent, StringComparison.Ordinal);
        Assert.Contains("id-token: write", releaseContent, StringComparison.Ordinal);
        Assert.Contains("contents: write", releaseContent, StringComparison.Ordinal);
        Assert.Contains("NuGet/login@v1", releaseContent, StringComparison.Ordinal);
        Assert.Contains("set-version.ps1", releaseContent, StringComparison.Ordinal);
        Assert.Contains("pack.ps1", releaseContent, StringComparison.Ordinal);
        Assert.Contains("--bundle-preview", releaseContent, StringComparison.Ordinal);
        Assert.Contains("tooling/vscode-wowui", releaseContent, StringComparison.Ordinal);
        Assert.Contains("@vscode/vsce", releaseContent, StringComparison.Ordinal);
        Assert.Contains("tooling/vs-wowui/publishManifest.json", releaseContent, StringComparison.Ordinal);
        Assert.Contains("VsixPublisher.exe", releaseContent, StringComparison.Ordinal);
        Assert.Contains("gh release upload", releaseContent, StringComparison.Ordinal);
        Assert.Contains("SHA256SUMS.txt", releaseContent, StringComparison.Ordinal);

        // 3. Pure-ASCII build/set-version.ps1 helper
        var setVersionPath = Path.Combine(root, "build", "set-version.ps1");
        Assert.True(File.Exists(setVersionPath), "build/set-version.ps1 must exist.");
        var setVersionBytes = File.ReadAllBytes(setVersionPath);
        Assert.Equal(0, setVersionBytes.Count(static b => b > 0x7F));
        var setVersionText = Encoding.ASCII.GetString(setVersionBytes);
        Assert.Contains("#Requires -Version 5.1", setVersionText, StringComparison.Ordinal);
        Assert.DoesNotContain(" && ", setVersionText, StringComparison.Ordinal);
        Assert.Contains("Directory.Build.props", setVersionText, StringComparison.Ordinal);
        Assert.Contains("WowUIVersion", setVersionText, StringComparison.Ordinal);

        // 4. Bilingual root READMEs exist, cross-link each other, include Mermaid diagrams, and have valid relative links
        foreach (var readmeName in new[] { "README.md", "README.en.md" })
        {
            var readmePath = Path.Combine(root, readmeName);
            Assert.True(File.Exists(readmePath), $"Missing root README: {readmeName}");
            var readmeContent = File.ReadAllText(readmePath);
            Assert.Contains("```mermaid", readmeContent, StringComparison.Ordinal);
            Assert.Contains(readmeName == "README.md" ? "README.en.md" : "README.md", readmeContent, StringComparison.Ordinal);

            foreach (Match match in MarkdownLinkRegex().Matches(readmeContent))
            {
                var target = match.Groups[1].Value;
                if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith('#'))
                {
                    continue;
                }

                var hashIdx = target.IndexOf('#', StringComparison.Ordinal);
                var filePart = hashIdx >= 0 ? target[..hashIdx] : target;
                if (string.IsNullOrWhiteSpace(filePart))
                {
                    continue;
                }

                var resolved = Path.GetFullPath(Path.Combine(root, filePart.Replace('/', Path.DirectorySeparatorChar)));
                Assert.True(
                    File.Exists(resolved) || Directory.Exists(resolved),
                    $"Broken relative link '{target}' in {readmeName} (resolved to '{resolved}').");
            }
        }
    }

    [Fact]
    public void MarketplaceAssets_VsCodeAndVisualStudioExtensionsAreComplete()
    {
        var root = FindRepoRoot();
        ReadOnlySpan<byte> pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        // 1. VS Code Marketplace extension (tooling/vscode-wowui)
        var vscodeDir = Path.Combine(root, "tooling", "vscode-wowui");
        var vscodeLicensePath = Path.Combine(vscodeDir, "LICENSE");
        var vscodeChangelogPath = Path.Combine(vscodeDir, "CHANGELOG.md");
        var vscodeIconPath = Path.Combine(vscodeDir, "icon.png");
        var vscodePackageJsonPath = Path.Combine(vscodeDir, "package.json");

        Assert.True(File.Exists(vscodeLicensePath), "tooling/vscode-wowui/LICENSE must exist.");
        Assert.True(File.Exists(vscodeChangelogPath), "tooling/vscode-wowui/CHANGELOG.md must exist.");
        Assert.True(File.Exists(vscodeIconPath), "tooling/vscode-wowui/icon.png must exist.");
        Assert.Contains("MIT License", File.ReadAllText(vscodeLicensePath), StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(File.ReadAllText(vscodeChangelogPath)));

        var vscodeIconBytes = File.ReadAllBytes(vscodeIconPath);
        Assert.True(
            vscodeIconBytes.AsSpan().StartsWith(pngSignature),
            "tooling/vscode-wowui/icon.png must have a valid PNG header.");

        using (var pkgDoc = JsonDocument.Parse(File.ReadAllText(vscodePackageJsonPath)))
        {
            var pkg = pkgDoc.RootElement;
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("publisher").GetString()));
            Assert.Equal("MIT", pkg.GetProperty("license").GetString());
            Assert.Equal("icon.png", pkg.GetProperty("icon").GetString());
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("homepage").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("qna").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("repository").GetProperty("url").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("bugs").GetProperty("url").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("galleryBanner").GetProperty("color").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pkg.GetProperty("galleryBanner").GetProperty("theme").GetString()));
            Assert.True(pkg.GetProperty("keywords").GetArrayLength() > 0, "VS Code package.json must declare Marketplace keywords.");
        }

        // 2. Visual Studio Marketplace VSIX extension (tooling/vs-wowui)
        var vsDir = Path.Combine(root, "tooling", "vs-wowui");
        var vsLicensePath = Path.Combine(vsDir, "LICENSE");
        var vsIconPath = Path.Combine(vsDir, "icon.png");
        var vsPublishManifestPath = Path.Combine(vsDir, "publishManifest.json");
        var vsManifestPath = Path.Combine(vsDir, "source.extension.vsixmanifest");

        Assert.True(File.Exists(vsLicensePath), "tooling/vs-wowui/LICENSE must exist.");
        Assert.True(File.Exists(vsIconPath), "tooling/vs-wowui/icon.png must exist.");
        Assert.True(File.Exists(vsPublishManifestPath), "tooling/vs-wowui/publishManifest.json must exist.");
        Assert.Contains("MIT License", File.ReadAllText(vsLicensePath), StringComparison.Ordinal);

        var vsIconBytes = File.ReadAllBytes(vsIconPath);
        Assert.True(
            vsIconBytes.AsSpan().StartsWith(pngSignature),
            "tooling/vs-wowui/icon.png must have a valid PNG header.");

        using (var pubDoc = JsonDocument.Parse(File.ReadAllText(vsPublishManifestPath)))
        {
            var pub = pubDoc.RootElement;
            Assert.False(string.IsNullOrWhiteSpace(pub.GetProperty("publisher").GetString()));
            Assert.Equal("WowUI.VisualStudio", pub.GetProperty("identity").GetProperty("internalName").GetString());
            Assert.False(string.IsNullOrWhiteSpace(pub.GetProperty("overview").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pub.GetProperty("priceCategory").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(pub.GetProperty("repo").GetString()));
            Assert.True(pub.GetProperty("categories").GetArrayLength() > 0, "Visual Studio publishManifest.json must declare categories.");
        }

        XNamespace vsxNs = "http://schemas.microsoft.com/developer/vsx-schema/2011";
        var vsManifestDoc = XDocument.Load(vsManifestPath);
        var metadata = vsManifestDoc.Root?.Element(vsxNs + "Metadata");
        Assert.NotNull(metadata);
        Assert.Equal("LICENSE", metadata!.Element(vsxNs + "License")?.Value.Trim());
        Assert.Equal("icon.png", metadata.Element(vsxNs + "Icon")?.Value.Trim());
        Assert.False(string.IsNullOrWhiteSpace(metadata.Element(vsxNs + "MoreInfo")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(metadata.Element(vsxNs + "GettingStartedGuide")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(metadata.Element(vsxNs + "ReleaseNotes")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(metadata.Element(vsxNs + "Tags")?.Value));
    }

    [Fact]
    public void MobileNuGetPackaging_EnablesMultiTargetPacking_MetadataInspection_AndExternalAndroidConsumerSmoke()
    {
        var root = FindRepoRoot();
        var packScriptPath = Path.Combine(root, "build", "pack.ps1");
        var packBytes = File.ReadAllBytes(packScriptPath);
        Assert.False(
            packBytes.Length >= 3 && packBytes[0] == 0xEF && packBytes[1] == 0xBB && packBytes[2] == 0xBF,
            "build/pack.ps1 must not contain a UTF-8 BOM.");
        Assert.True(
            Array.FindIndex(packBytes, static b => b > 127) < 0,
            "build/pack.ps1 must remain pure ASCII for Windows PowerShell 5.1 compatibility.");

        var packText = Encoding.ASCII.GetString(packBytes);
        Assert.Contains("RequireMobileTargets", packText, StringComparison.Ordinal);
        Assert.Contains("src/WowUI.Platform.Mobile/WowUI.Platform.Mobile.csproj", packText, StringComparison.Ordinal);
        Assert.Contains("src/WowUI.Mobile/WowUI.Mobile.csproj", packText, StringComparison.Ordinal);
        Assert.Contains("WowUiAndroidActivity", packText, StringComparison.Ordinal);
        Assert.Contains("DefaultConfigurationChanges", packText, StringComparison.Ordinal);
        Assert.Contains("AndroidSurfaceHost", packText, StringComparison.Ordinal);
        Assert.Contains("WowUiAndroidSurfaceView", packText, StringComparison.Ordinal);
        Assert.Contains("WowUiIosViewController", packText, StringComparison.Ordinal);
        Assert.Contains("Mobile consumer smoke test", packText, StringComparison.Ordinal);
        Assert.Contains("<TargetFramework>net11.0-android</TargetFramework>", packText, StringComparison.Ordinal);
        Assert.Contains("<TargetFramework>net11.0-ios</TargetFramework>", packText, StringComparison.Ordinal);
        Assert.Contains("WasmBrowserJsHost", packText, StringComparison.Ordinal);
        Assert.Contains("BrowserWasmJsNative", packText, StringComparison.Ordinal);
        Assert.Contains("-p:EnableWasmTarget=true", packText, StringComparison.Ordinal);

        var (_, _, releaseYml) = ParseAndValidateAsciiWorkflow(Path.Combine(root, ".github", "workflows", "release.yml"));
        Assert.Contains("dotnet workload install android ios --skip-manifest-update", releaseYml, StringComparison.Ordinal);
        Assert.Contains("-RequireMobileTargets", releaseYml, StringComparison.Ordinal);

        var (_, _, ciYml) = ParseAndValidateAsciiWorkflow(Path.Combine(root, ".github", "workflows", "ci.yml"));
        Assert.Contains("dotnet workload install android ios --skip-manifest-update", ciYml, StringComparison.Ordinal);
        Assert.Contains("-RequireMobileTargets", ciYml, StringComparison.Ordinal);
    }

    [Fact]
    public void PagesSiteGenerator_IsPureAsciiAndBuildsSynchronizedDocsCatalogAndVersionFromMain()
    {
        var root = FindRepoRoot();
        var slnxText = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("Path=\"build/build-pages.ps1\"", slnxText, StringComparison.Ordinal);
        Assert.Contains("Path=\"site/docs-config.json\"", slnxText, StringComparison.Ordinal);

        var buildPagesPath = Path.Combine(root, "build", "build-pages.ps1");
        Assert.True(File.Exists(buildPagesPath), "build/build-pages.ps1 must exist.");
        var scriptBytes = File.ReadAllBytes(buildPagesPath);
        Assert.False(
            scriptBytes.Length >= 3 && scriptBytes[0] == 0xEF && scriptBytes[1] == 0xBB && scriptBytes[2] == 0xBF,
            "build/build-pages.ps1 must not contain a UTF-8 BOM.");
        Assert.True(
            Array.FindIndex(scriptBytes, static b => b > 127) < 0,
            "build/build-pages.ps1 must remain pure ASCII for Windows PowerShell 5.1 compatibility.");

        var scriptText = Encoding.ASCII.GetString(scriptBytes);
        Assert.Contains("#Requires -Version 5.1", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain(" && ", scriptText, StringComparison.Ordinal);

        var propsDoc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var repoVersion = propsDoc.Descendants("Version").First().Value.Trim();

        var packableProjectNames = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(static p => Path.GetFileNameWithoutExtension(p))
            .Where(static name => !string.Equals(name, "WowUI.LanguageServer", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();

        using var vscodePkgDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tooling", "vscode-wowui", "package.json")));
        var vscodeVersion = vscodePkgDoc.RootElement.GetProperty("version").GetString()!;

        var tempSiteDir = Path.Combine(Path.GetTempPath(), $"wowui-pages-verify-{Guid.NewGuid():N}");
        try
        {
            var shellExe = OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh";
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = shellExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = root
            };
            psi.ArgumentList.Add("-NoLogo");
            psi.ArgumentList.Add("-NoProfile");
            if (OperatingSystem.IsWindows())
            {
                psi.ArgumentList.Add("-ExecutionPolicy");
                psi.ArgumentList.Add("Bypass");
            }
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(buildPagesPath);
            psi.ArgumentList.Add("-OutputDir");
            psi.ArgumentList.Add(tempSiteDir);

            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0, $"build/build-pages.ps1 failed (exit={proc.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");

            Assert.True(File.Exists(Path.Combine(tempSiteDir, ".nojekyll")));
            Assert.True(File.Exists(Path.Combine(tempSiteDir, ".gitignore")));

            var indexHtml = File.ReadAllText(Path.Combine(tempSiteDir, "index.html"));
            Assert.Contains($"v{repoVersion}", indexHtml, StringComparison.Ordinal);
            Assert.Contains($"{packableProjectNames.Length} NuGet packages", indexHtml, StringComparison.Ordinal);
            Assert.DoesNotContain("{{", indexHtml, StringComparison.Ordinal);

            var ecosystemHtml = File.ReadAllText(Path.Combine(tempSiteDir, "ecosystem.html"));
            Assert.Contains($"v{repoVersion}", ecosystemHtml, StringComparison.Ordinal);
            Assert.Contains($"v{vscodeVersion}", ecosystemHtml, StringComparison.Ordinal);
            Assert.DoesNotContain("{{", ecosystemHtml, StringComparison.Ordinal);

            var catalogJs = File.ReadAllText(Path.Combine(tempSiteDir, "assets", "catalog-data.js"));
            Assert.Contains($"version: '{repoVersion}'", catalogJs, StringComparison.Ordinal);
            Assert.Contains($"packageCount: {packableProjectNames.Length}", catalogJs, StringComparison.Ordinal);
            foreach (var pkgName in packableProjectNames)
            {
                Assert.Contains($"id: '{pkgName}'", catalogJs, StringComparison.Ordinal);
            }

            using var manifestDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(tempSiteDir, "assets", "docs-manifest.json")));
            var manifestRoot = manifestDoc.RootElement;
            Assert.Equal(repoVersion, manifestRoot.GetProperty("version").GetString());
            var docsArray = manifestRoot.GetProperty("docs");
            Assert.Equal(24, docsArray.GetArrayLength());
            foreach (var docEl in docsArray.EnumerateArray())
            {
                var relFile = docEl.GetProperty("file").GetString()!;
                var fullDocPath = Path.Combine(tempSiteDir, relFile.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullDocPath), $"Missing generated doc file: {relFile}");
                Assert.False(string.IsNullOrWhiteSpace(File.ReadAllText(fullDocPath)), $"Empty generated doc file: {relFile}");
            }

            var generatedChangelog = File.ReadAllText(Path.Combine(tempSiteDir, "content", "docs", "changelog.md"));
            Assert.Contains($"## [{repoVersion}]", generatedChangelog, StringComparison.Ordinal);

            var llmsTxt = File.ReadAllText(Path.Combine(tempSiteDir, "llms.txt"));
            Assert.Contains($"Version: v{repoVersion} ({packableProjectNames.Length} lockstep NuGet packages", llmsTxt, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempSiteDir))
            {
                Directory.Delete(tempSiteDir, recursive: true);
            }
        }
    }

    private static (HashSet<string> TopLevelKeys, HashSet<string> JobKeys, string Content) ParseAndValidateAsciiWorkflow(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        Assert.False(
            bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            $"{filePath} must not contain a UTF-8 BOM.");

        var nonAsciiIndex = Array.FindIndex(bytes, static b => b > 127);
        Assert.True(
            nonAsciiIndex < 0,
            $"{filePath} must be pure ASCII, found byte 0x{bytes[Math.Max(0, nonAsciiIndex)]:X2} at offset {nonAsciiIndex}.");

        var content = Encoding.ASCII.GetString(bytes);
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        var inBlockScalar = false;
        var blockIndent = 0;
        var topLevelKeys = new HashSet<string>(StringComparer.Ordinal);
        var jobKeys = new HashSet<string>(StringComparer.Ordinal);
        var inJobs = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var trimmed = line.TrimStart(' ');
            var indent = line.Length - trimmed.Length;
            Assert.False(trimmed.StartsWith('\t'), $"Tab indentation is invalid in YAML ({filePath}:{i + 1}).");

            if (inBlockScalar)
            {
                if (indent > blockIndent)
                {
                    continue;
                }
                inBlockScalar = false;
            }

            if (trimmed.StartsWith('#'))
            {
                continue;
            }

            var searchPos = 0;
            while (true)
            {
                var openIdx = line.IndexOf("${{", searchPos, StringComparison.Ordinal);
                if (openIdx < 0)
                {
                    break;
                }

                var closeIdx = line.IndexOf("}}", openIdx + 3, StringComparison.Ordinal);
                Assert.True(closeIdx > openIdx, $"Unclosed GitHub Actions expression in {filePath}:{i + 1}: {line}");
                searchPos = closeIdx + 2;
            }

            if (indent == 0 && trimmed.Contains(':', StringComparison.Ordinal))
            {
                var key = trimmed[..trimmed.IndexOf(':', StringComparison.Ordinal)].Trim();
                topLevelKeys.Add(key);
                inJobs = string.Equals(key, "jobs", StringComparison.Ordinal);
            }
            else if (inJobs && indent == 2 && trimmed.Contains(':', StringComparison.Ordinal))
            {
                var jobKey = trimmed[..trimmed.IndexOf(':', StringComparison.Ordinal)].Trim();
                jobKeys.Add(jobKey);
            }

            if (trimmed.EndsWith(": |", StringComparison.Ordinal)
                || trimmed.EndsWith(": |-", StringComparison.Ordinal)
                || trimmed.EndsWith(": >", StringComparison.Ordinal)
                || trimmed.EndsWith(": >-", StringComparison.Ordinal))
            {
                inBlockScalar = true;
                blockIndent = indent;
            }
        }

        return (topLevelKeys, jobKeys, content);
    }
}
