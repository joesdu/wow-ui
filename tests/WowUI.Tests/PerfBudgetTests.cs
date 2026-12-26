using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M10-01 and M10-03 performance budget verification tests covering <c>build/aot-budgets.json</c>
/// schema invariants, pure-ASCII PowerShell 5.1 compliance of <c>build/check-aot-budget.ps1</c>,
/// deterministic median/ceiling evaluator invariants, and Central Package Management for BenchmarkDotNet.
/// </summary>
public sealed class PerfBudgetTests
{
    private static readonly string[] RequiredAotTargetIds =
    [
        "demo-desktop",
        "demo-gallery",
        "demo-hotreload",
        "wowui-lsp"
    ];

    private static readonly string[] RequiredBenchmarkFiles =
    [
        "Layout10kBenchmarks.cs",
        "StyleRecalc10kBenchmarks.cs",
        "ThemeSwitch10kBenchmarks.cs",
        "VirtualListScrollBenchmarks.cs"
    ];

    [Fact]
    public void AotBudgetsJson_HasValidSchemaCoversAllFourTargetsAndBudgetsExceedBaselines()
    {
        var repoRoot = FindRepoRoot();
        var budgetPath = Path.Combine(repoRoot, "build", "aot-budgets.json");
        Assert.True(File.Exists(budgetPath), $"Expected budget manifest at {budgetPath}.");

        using var doc = JsonDocument.Parse(File.ReadAllText(budgetPath, Encoding.UTF8));
        var root = doc.RootElement;

        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("win-x64", root.GetProperty("runtimeIdentifier").GetString());
        Assert.True(root.GetProperty("startupWarmupRuns").GetInt32() >= 0);
        Assert.True(root.GetProperty("startupMeasuredRuns").GetInt32() >= 5);

        // Validate Speed vs Size optimization comparison record
        var opt = root.GetProperty("optimizationComparison");
        Assert.Equal("demo-gallery", opt.GetProperty("targetId").GetString());
        Assert.Equal("Speed", opt.GetProperty("defaultPreference").GetString());
        var defaultDeployMb = opt.GetProperty("defaultDeployableMb").GetDouble();
        var sizeDeployMb = opt.GetProperty("sizePreferenceDeployableMb").GetDouble();
        Assert.True(defaultDeployMb > 0.0 && sizeDeployMb > 0.0);
        Assert.True(sizeDeployMb < defaultDeployMb, "Expected OptimizationPreference=Size deployable MB to be smaller than Speed.");
        Assert.True(opt.GetProperty("defaultColdStartMedianMs").GetDouble() > 0.0);
        Assert.True(opt.GetProperty("sizePreferenceColdStartMedianMs").GetDouble() > 0.0);
        Assert.False(string.IsNullOrWhiteSpace(opt.GetProperty("decision").GetString()));

        var targets = root.GetProperty("targets");
        Assert.Equal(JsonValueKind.Array, targets.ValueKind);
        Assert.Equal(RequiredAotTargetIds.Length, targets.GetArrayLength());

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in targets.EnumerateArray())
        {
            var id = target.GetProperty("id").GetString();
            Assert.False(string.IsNullOrWhiteSpace(id));
            Assert.True(seenIds.Add(id!), $"Duplicate AOT budget target id '{id}'.");

            var projectRel = target.GetProperty("project").GetString();
            Assert.False(string.IsNullOrWhiteSpace(projectRel));
            var projectDir = Path.Combine(repoRoot, projectRel!.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(Directory.Exists(projectDir), $"Target project directory does not exist: {projectDir}");

            var csprojFiles = Directory.GetFiles(projectDir, "*.csproj");
            Assert.Single(csprojFiles);
            var csprojXml = XDocument.Load(csprojFiles[0]);
            var publishAot = csprojXml.Descendants("PublishAot")
                .Select(static e => e.Value.Trim())
                .FirstOrDefault();
            Assert.Equal("true", publishAot);

            var executable = target.GetProperty("executable").GetString();
            Assert.False(string.IsNullOrWhiteSpace(executable));
            Assert.EndsWith(".exe", executable, StringComparison.OrdinalIgnoreCase);

            var maxMb = target.GetProperty("maxDeployableMb").GetDouble();
            var baselineMb = target.GetProperty("baselineDeployableMb").GetDouble();
            var baselineExeMb = target.GetProperty("baselineExeMb").GetDouble();
            var maxMs = target.GetProperty("maxColdStartMedianMs").GetDouble();
            var baselineMs = target.GetProperty("baselineColdStartMedianMs").GetDouble();

            Assert.True(baselineExeMb > 0.0 && baselineExeMb <= baselineMb);
            Assert.True(baselineMb > 0.0 && maxMb > baselineMb, $"Target '{id}' size budget ({maxMb} MB) must exceed baseline ({baselineMb} MB).");
            Assert.True(baselineMs > 0.0 && maxMs > baselineMs, $"Target '{id}' startup budget ({maxMs} ms) must exceed baseline ({baselineMs} ms).");

            var requiresGpu = target.GetProperty("requiresGpu").GetBoolean();
            var startupKind = target.GetProperty("startupKind").GetString();
            var extraFiles = target.GetProperty("additionalDeployFiles")
                .EnumerateArray()
                .Select(static e => e.GetString())
                .ToArray();

            if (requiresGpu)
            {
                Assert.Equal("GpuTimeToFirstFrame", startupKind);
                if (string.Equals(id, "demo-desktop", StringComparison.Ordinal))
                {
                    Assert.Contains("impeller.dll", extraFiles);
                }
                else
                {
                    Assert.Empty(extraFiles);
                }
                Assert.False(string.IsNullOrWhiteSpace(target.GetProperty("gpuExpectedPattern").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(target.GetProperty("headlessExpectedPattern").GetString()));
            }
            else
            {
                Assert.Equal("LspStdioInitialize", startupKind);
                Assert.Empty(extraFiles);
            }
        }

        foreach (var requiredId in RequiredAotTargetIds)
        {
            Assert.Contains(requiredId, seenIds);
        }
    }

    [Fact]
    public void CheckAotBudgetScript_AndManifest_ArePureAsciiAndPowerShell51Compatible()
    {
        var repoRoot = FindRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "build", "check-aot-budget.ps1");
        var budgetPath = Path.Combine(repoRoot, "build", "aot-budgets.json");

        Assert.True(File.Exists(scriptPath), $"Expected AOT gate script at {scriptPath}.");
        Assert.True(File.Exists(budgetPath), $"Expected AOT budget JSON at {budgetPath}.");

        foreach (var path in new[] { scriptPath, budgetPath })
        {
            var rawBytes = File.ReadAllBytes(path);
            var nonAsciiCount = rawBytes.Count(static b => b > 0x7F);
            Assert.Equal(0, nonAsciiCount);
        }

        var scriptText = File.ReadAllText(scriptPath, Encoding.ASCII);
        Assert.Contains("#Requires -Version 5.1", scriptText, StringComparison.Ordinal);
        Assert.Contains("[switch]$SkipGpu", scriptText, StringComparison.Ordinal);
        Assert.Contains("[switch]$ProbeFail", scriptText, StringComparison.Ordinal);
        Assert.Contains("[switch]$NoPublish", scriptText, StringComparison.Ordinal);
        Assert.Contains("[string]$BudgetFile", scriptText, StringComparison.Ordinal);
        Assert.Contains("-warnaserror", scriptText, StringComparison.Ordinal);
        Assert.Contains("exit 1", scriptText, StringComparison.Ordinal);
        Assert.Contains("($count - 1) / 2", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain("$sorted[[int]($count / 2)]", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain("&&", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain("||", scriptText, StringComparison.Ordinal);
        Assert.Contains("-prerelease", scriptText, StringComparison.Ordinal);

        // Regression guard for TD-16: verify.ps1 must also stay pure ASCII and pass -prerelease to vswhere
        // so Visual Studio Insiders / preview C++ toolsets are detected cleanly.
        var verifyPath = Path.Combine(repoRoot, "build", "verify.ps1");
        Assert.True(File.Exists(verifyPath), $"Expected verification script at {verifyPath}.");
        var verifyBytes = File.ReadAllBytes(verifyPath);
        Assert.Equal(0, verifyBytes.Count(static b => b > 0x7F));
        var verifyText = Encoding.ASCII.GetString(verifyBytes);
        Assert.Contains("-prerelease", verifyText, StringComparison.Ordinal);
        Assert.Contains("link.exe", verifyText, StringComparison.Ordinal);
    }

    [Fact]
    public void BudgetEvaluator_ComputesExactMedianAndEnforcesStrictBudgetCeilings()
    {
        // Odd sample counts
        Assert.Equal(196.0, ComputeMedian([205.0, 207.0, 191.0, 196.0, 186.0]), precision: 6);
        Assert.Equal(25.26, ComputeMedian([25.99, 23.27, 25.26, 25.79, 23.75]), precision: 6);
        Assert.Equal(42.5, ComputeMedian([42.5]), precision: 6);

        // Even sample counts
        Assert.Equal(180.0, ComputeMedian([195.0, 175.0, 185.0, 170.0]), precision: 6);

        // Exact boundary passes; any strictly higher value or non-finite value fails
        Assert.True(EvaluateWithinBudget(measured: 14.15, maxBudget: 16.0));
        Assert.True(EvaluateWithinBudget(measured: 16.0, maxBudget: 16.0));
        Assert.False(EvaluateWithinBudget(measured: 16.01, maxBudget: 16.0));
        Assert.False(EvaluateWithinBudget(measured: 300.1, maxBudget: 300.0));
        Assert.False(EvaluateWithinBudget(measured: -1.0, maxBudget: 16.0));
        Assert.False(EvaluateWithinBudget(measured: double.NaN, maxBudget: 16.0));
        Assert.False(EvaluateWithinBudget(measured: double.PositiveInfinity, maxBudget: 16.0));
        Assert.False(EvaluateWithinBudget(measured: 10.0, maxBudget: 0.0));
    }

    [Fact]
    public void BenchmarksProject_FollowsCentralPackageManagementAndCoversAllM1001Suites()
    {
        var repoRoot = FindRepoRoot();
        var propsPath = Path.Combine(repoRoot, "Directory.Packages.props");
        var benchDir = Path.Combine(repoRoot, "benchmarks", "WowUI.Benchmarks");
        var benchCsprojPath = Path.Combine(benchDir, "WowUI.Benchmarks.csproj");

        Assert.True(File.Exists(benchCsprojPath), $"Expected benchmark project at {benchCsprojPath}.");

        var propsDoc = XDocument.Load(propsPath);
        var bdnVersion = propsDoc.Descendants("PackageVersion")
            .FirstOrDefault(static e => string.Equals(e.Attribute("Include")?.Value, "BenchmarkDotNet", StringComparison.Ordinal))
            ?.Attribute("Version")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(bdnVersion));

        var benchDoc = XDocument.Load(benchCsprojPath);
        Assert.Equal("false", benchDoc.Descendants("IsPackable").FirstOrDefault()?.Value.Trim());
        Assert.Equal("false", benchDoc.Descendants("IsAotCompatible").FirstOrDefault()?.Value.Trim());
        foreach (var pkgRef in benchDoc.Descendants("PackageReference"))
        {
            Assert.Null(pkgRef.Attribute("Version"));
        }

        foreach (var fileName in RequiredBenchmarkFiles)
        {
            var fullPath = Path.Combine(benchDir, fileName);
            Assert.True(File.Exists(fullPath), $"Missing M10-01 benchmark suite: {fullPath}");
            var text = File.ReadAllText(fullPath, Encoding.UTF8);
            Assert.Contains("[MemoryDiagnoser]", text, StringComparison.Ordinal);
            Assert.Contains("[Benchmark(", text, StringComparison.Ordinal);
        }
    }

    private static double ComputeMedian(ReadOnlySpan<double> samples)
    {
        if (samples.IsEmpty)
        {
            throw new ArgumentException("Sample span cannot be empty.", nameof(samples));
        }

        var copy = samples.ToArray();
        Array.Sort(copy);
        var mid = copy.Length / 2;
        return (copy.Length & 1) == 1
            ? copy[mid]
            : (copy[mid - 1] + copy[mid]) * 0.5;
    }

    private static bool EvaluateWithinBudget(double measured, double maxBudget)
        => double.IsFinite(measured)
        && double.IsFinite(maxBudget)
        && measured >= 0.0
        && maxBudget > 0.0
        && measured <= maxBudget;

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

        throw new DirectoryNotFoundException("Could not locate WowUI.slnx above AppContext.BaseDirectory.");
    }
}
