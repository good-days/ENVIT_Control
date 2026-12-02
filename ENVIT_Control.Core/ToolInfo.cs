using System.Reflection;

namespace ENVIT_Control.Core;

/// <summary>
/// Tool name and version. The values come from Directory.Build.props (CLAUDE.md section 1).
/// </summary>
public static class ToolInfo
{
    private static readonly Assembly ThisAssembly = typeof(ToolInfo).Assembly;

    /// <summary>Tool name used in commit titles and tags ("ENVIT_Control").</summary>
    public static string ToolName { get; } = ReadMetadata("ToolName");

    /// <summary>Product name shown on the screen ("ENVIT Control").</summary>
    public static string ProductName { get; } =
        ThisAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? string.Empty;

    /// <summary>Version of the program.</summary>
    public static Version Version { get; } = ThisAssembly.GetName().Version ?? new Version(0, 0, 0);

    /// <summary>Version in the "vMM.mm.pp" form (e.g. "v00.00.01").</summary>
    public static string VersionText { get; } = ToVersionText(Version);

    /// <summary>Product name and version for the window title (e.g. "ENVIT Control v00.00.01").</summary>
    public static string Title { get; } = $"{ProductName} {VersionText}";

    /// <summary>
    /// Converts Major.Minor.Build to "vMM.mm.pp". Each part must be 0 to 99; a missing build part counts as 0.
    /// </summary>
    public static string ToVersionText(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);

        int major = version.Major;
        int minor = version.Minor;
        int patch = version.Build < 0 ? 0 : version.Build;

        CheckPart(major, nameof(version.Major));
        CheckPart(minor, nameof(version.Minor));
        CheckPart(patch, "Patch");

        return $"v{major:D2}.{minor:D2}.{patch:D2}";
    }

    private static void CheckPart(int value, string name)
    {
        if (value is < 0 or > 99)
        {
            throw new ArgumentOutOfRangeException(name, value, "Each version part must be 0 to 99.");
        }
    }

    private static string ReadMetadata(string key) =>
        ThisAssembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value ?? string.Empty;
}
