using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

namespace WowUI.Benchmarks;

/// <summary>
/// Entry point for the WowUI BenchmarkDotNet performance suite (M10-01).
/// </summary>
public static class Program
{
    /// <summary>
    /// Runs selected BenchmarkDotNet suites. Artifacts default to the gitignored <c>artifacts/benchmarks</c> directory.
    /// </summary>
    public static void Main(string[] args)
    {
        var artifactsPath = ResolveDefaultArtifactsPath();
        var config = DefaultConfig.Instance.WithArtifactsPath(artifactsPath);
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
    }

    private static string ResolveDefaultArtifactsPath()
    {
        var dir = new DirectoryInfo(Environment.CurrentDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
            {
                return Path.Combine(dir.FullName, "artifacts", "benchmarks");
            }
            dir = dir.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "BenchmarkDotNet.Artifacts");
    }
}
