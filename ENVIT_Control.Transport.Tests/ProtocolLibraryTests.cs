using System.Security.Cryptography;
using ENVIT_Protocol;
using ENVIT_Protocol.Admin;
using ENVIT_Protocol.Transport;

namespace ENVIT_Control.Transport.Tests;

/// <summary>The protocol DLL in use is the one the Plan names (Plan D4, section 4.1).</summary>
public class ProtocolLibraryTests
{
    [Fact]
    public void Version_IsTheExpectedOne()
    {
        Assert.Equal(ProtocolLibrary.ExpectedVersion, ProtocolLibrary.Version);
        Assert.Equal("0.10.1", ProtocolLibrary.VersionText);
        Assert.Equal("ENVIT_Protocol_Full_CS_Admin", ProtocolLibrary.Assembly.GetName().Name);
    }

    [Fact]
    public void File_NextToTheProgram_HasThePinnedHash()
    {
        string path = Path.Combine(AppContext.BaseDirectory, ProtocolLibrary.FileName);

        Assert.True(File.Exists(path), path);
        string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal(ProtocolLibrary.Sha256, hash);
    }

    [Fact]
    public void LoadedAssembly_IsTheFileNextToTheProgram()
    {
        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, ProtocolLibrary.FileName),
            ProtocolLibrary.Assembly.Location,
            ignoreCase: true);
    }

    [Fact]
    public void Dll_HasTheTypesTheProgramUses()
    {
        // The three transports, the device and the administrator commands in one DLL (Plan D4, sections 4.2, 7).
        Assert.Same(ProtocolLibrary.Assembly, typeof(IEnvitTransport).Assembly);
        Assert.Same(ProtocolLibrary.Assembly, typeof(EnvitAdminSysCommands).Assembly);
        Assert.Same(ProtocolLibrary.Assembly, typeof(EnvitAdminPsCommands).Assembly);
        Assert.Same(ProtocolLibrary.Assembly, typeof(EnvitAdminDfuCommands).Assembly);
        Assert.Same(ProtocolLibrary.Assembly, typeof(EnvitAdminFirmwareImage).Assembly);

        Assert.True(typeof(IEnvitTransport).IsAssignableFrom(typeof(EnvitSerialTransport)));
        Assert.True(typeof(IEnvitTransport).IsAssignableFrom(typeof(EnvitUdpTransport)));
        Assert.True(typeof(IEnvitTransport).IsAssignableFrom(typeof(EnvitTcpTransport)));
    }

    [Fact]
    public void Dll_HasTheDeviceInformationRead()
    {
        // Sys.GetDevInfo() builds the screen (Plan D9, R2); it came with DLL 0.10.1.
        Assert.NotNull(typeof(EnvitSysCommands).GetMethod("GetDevInfo", Type.EmptyTypes));
    }

    [Fact]
    public void Dll_HasNoOtherDependencyThanTheFramework()
    {
        string[] references = ProtocolLibrary.Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();

        Assert.Equal(["netstandard"], references);
    }
}
