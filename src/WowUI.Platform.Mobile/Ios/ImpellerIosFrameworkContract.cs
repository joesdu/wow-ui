using System.Xml.Linq;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>Verified slice metadata for an <c>impeller.framework</c> bundle inside <c>Avalonia.NImpeller.Native.ios</c>.</summary>
public readonly record struct ImpellerFrameworkSliceInfo(
    string RuntimeIdentifier,
    string BinaryPath,
    string InfoPlistPath,
    bool Exists,
    long BinarySizeBytes,
    bool HasValidMachOMagic,
    string? BundleIdentifier,
    string? MinimumOsVersion);

/// <summary>Aggregate verification result for <c>Avalonia.NImpeller.Native.ios</c> device and simulator frameworks.</summary>
public readonly record struct ImpellerIosFrameworkVerificationResult(
    string PackageRootPath,
    string PackageVersion,
    ImpellerFrameworkSliceInfo DeviceSlice,
    ImpellerFrameworkSliceInfo SimulatorSlice)
{
    /// <summary>True when both <c>ios</c> and <c>iossimulator</c> <c>impeller.framework</c> slices pass structural and Mach-O checks.</summary>
    public bool IsValid =>
        DeviceSlice.Exists
        && DeviceSlice.HasValidMachOMagic
        && string.Equals(DeviceSlice.BundleIdentifier, ImpellerIosFrameworkContract.ExpectedBundleIdentifier, StringComparison.Ordinal)
        && SimulatorSlice.Exists
        && SimulatorSlice.HasValidMachOMagic
        && string.Equals(SimulatorSlice.BundleIdentifier, ImpellerIosFrameworkContract.ExpectedBundleIdentifier, StringComparison.Ordinal);
}

/// <summary>
/// Contract and NuGet asset verifier for <c>Avalonia.NImpeller.Native.ios</c> (<c>impeller.framework</c>),
/// validating both device (<c>runtimes/ios/native/impeller.framework/impeller</c>) and simulator
/// (<c>runtimes/iossimulator/native/impeller.framework/impeller</c>) Mach-O slices and <c>Info.plist</c> metadata.
/// </summary>
public static class ImpellerIosFrameworkContract
{
    public const string NuGetPackageId = "Avalonia.NImpeller.Native.ios";
    public const string DefaultPackageVersion = "3.50.0.7";
    public const string ExpectedBundleIdentifier = "com.avaloniaui.impeller";
    public const string ExpectedMinimumOsVersion = "15.0";

    public const string DeviceBinaryRelativePath = "runtimes/ios/native/impeller.framework/impeller";
    public const string DeviceInfoPlistRelativePath = "runtimes/ios/native/impeller.framework/Info.plist";
    public const string SimulatorBinaryRelativePath = "runtimes/iossimulator/native/impeller.framework/impeller";
    public const string SimulatorInfoPlistRelativePath = "runtimes/iossimulator/native/impeller.framework/Info.plist";

    /// <summary>Resolves the local global NuGet packages cache directory (<c>NUGET_PACKAGES</c> or <c>~/.nuget/packages</c>).</summary>
    public static string FindDefaultNuGetPackagesRoot()
    {
        var envRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrWhiteSpace(envRoot) && Directory.Exists(envRoot))
        {
            return envRoot;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".nuget", "packages");
    }

    /// <summary>Verifies that <paramref name="magicBytes"/> starts with a valid Mach-O fat or 64-bit header.</summary>
    public static bool IsValidMachOHeader(ReadOnlySpan<byte> magicBytes)
    {
        if (magicBytes.Length < 4)
        {
            return false;
        }

        var b0 = magicBytes[0];
        var b1 = magicBytes[1];
        var b2 = magicBytes[2];
        var b3 = magicBytes[3];

        // Fat Mach-O big-endian (0xCAFEBABE), Fat 64 (0xCAFEBABF), or 64-bit Mach-O little-endian (0xFEEDFACF -> CF FA ED FE)
        var isFat = b0 == 0xCA && b1 == 0xFE && b2 == 0xBA && (b3 == 0xBE || b3 == 0xBF);
        var isMachO64Le = b0 == 0xCF && b1 == 0xFA && b2 == 0xED && b3 == 0xFE;
        var isMachO64Be = b0 == 0xFE && b1 == 0xED && b2 == 0xFA && b3 == 0xCF;
        return isFat || isMachO64Le || isMachO64Be;
    }

    /// <summary>
    /// Inspects the restored <c>Avalonia.NImpeller.Native.ios</c> package directory under <paramref name="nugetPackagesRoot"/>
    /// and validates both iOS device and iOS simulator <c>impeller.framework</c> bundles.
    /// </summary>
    public static ImpellerIosFrameworkVerificationResult VerifyNuGetPackageLayout(
        string? nugetPackagesRoot = null,
        string version = DefaultPackageVersion)
    {
        var packagesRoot = string.IsNullOrWhiteSpace(nugetPackagesRoot)
            ? FindDefaultNuGetPackagesRoot()
            : nugetPackagesRoot;

        var packageRoot = Path.Combine(packagesRoot, NuGetPackageId.ToLowerInvariant(), version);
        var deviceSlice = InspectSlice(packageRoot, "ios", DeviceBinaryRelativePath, DeviceInfoPlistRelativePath);
        var simulatorSlice = InspectSlice(packageRoot, "iossimulator", SimulatorBinaryRelativePath, SimulatorInfoPlistRelativePath);

        return new ImpellerIosFrameworkVerificationResult(packageRoot, version, deviceSlice, simulatorSlice);
    }

    private static ImpellerFrameworkSliceInfo InspectSlice(
        string packageRoot,
        string rid,
        string binaryRelPath,
        string plistRelPath)
    {
        var binaryPath = Path.Combine(packageRoot, binaryRelPath.Replace('/', Path.DirectorySeparatorChar));
        var plistPath = Path.Combine(packageRoot, plistRelPath.Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(binaryPath) || !File.Exists(plistPath))
        {
            return new ImpellerFrameworkSliceInfo(rid, binaryPath, plistPath, Exists: false, 0L, HasValidMachOMagic: false, null, null);
        }

        var fileInfo = new FileInfo(binaryPath);
        Span<byte> header = stackalloc byte[4];
        int readBytes;
        using (var fs = File.OpenRead(binaryPath))
        {
            readBytes = fs.Read(header);
        }

        var validMagic = readBytes == 4 && IsValidMachOHeader(header);
        var (bundleId, minOs) = ParseInfoPlist(plistPath);

        return new ImpellerFrameworkSliceInfo(
            RuntimeIdentifier: rid,
            BinaryPath: binaryPath,
            InfoPlistPath: plistPath,
            Exists: true,
            BinarySizeBytes: fileInfo.Length,
            HasValidMachOMagic: validMagic,
            BundleIdentifier: bundleId,
            MinimumOsVersion: minOs);
    }

    private static (string? BundleId, string? MinimumOsVersion) ParseInfoPlist(string plistPath)
    {
        var doc = XDocument.Load(plistPath);
        var dict = doc.Root?.Element("dict");
        if (dict is null)
        {
            return (null, null);
        }

        string? bundleId = null;
        string? minOs = null;
        string? currentKey = null;

        foreach (var element in dict.Elements())
        {
            if (string.Equals(element.Name.LocalName, "key", StringComparison.Ordinal))
            {
                currentKey = element.Value.Trim();
            }
            else if (currentKey is not null)
            {
                if (string.Equals(currentKey, "CFBundleIdentifier", StringComparison.Ordinal))
                {
                    bundleId = element.Value.Trim();
                }
                else if (string.Equals(currentKey, "MinimumOSVersion", StringComparison.Ordinal))
                {
                    minOs = element.Value.Trim();
                }
                currentKey = null;
            }
        }

        return (bundleId, minOs);
    }
}
