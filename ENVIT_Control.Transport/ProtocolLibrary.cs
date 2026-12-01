using System.Reflection;
using ENVIT_Protocol;

namespace ENVIT_Control.Transport;

/// <summary>
/// The protocol DLL the program talks through (Plan D4, section 4.1). When the DLL file in the repository folder
/// DLL/CS/Full is replaced, the values here and the Plan are changed together.
/// </summary>
public static class ProtocolLibrary
{
    /// <summary>File name of the DLL.</summary>
    public const string FileName = "ENVIT_Protocol_Full_CS_Admin.dll";

    /// <summary>Version and commit of ENVIT_Protocol_DLL the file was built from (no tag yet: feature branch).</summary>
    public const string Source = "ENVIT_PROTO_DLL v00.10.01, commit a59f86d";

    /// <summary>SHA-256 of the DLL file, lower case.</summary>
    public const string Sha256 = "ecc4bfe9c464f79bae4ab461fb660591946d8d445033c899a72b844ccbdfbbb7";

    /// <summary>Version the program was built and tested with.</summary>
    public static Version ExpectedVersion { get; } = new(0, 10, 1, 0);

    /// <summary>Assembly of the DLL in use.</summary>
    public static Assembly Assembly { get; } = typeof(EnvitDevice).Assembly;

    /// <summary>Version of the DLL in use.</summary>
    public static Version Version { get; } = Assembly.GetName().Version ?? new Version(0, 0);

    /// <summary>Version text for the screen and the log, for example "0.10.1".</summary>
    public static string VersionText { get; } = Version.ToString(3);
}
