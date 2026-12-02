using System.Globalization;
using System.Net;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using Xunit.Abstractions;

namespace ENVIT_Control.Transport.Tests;

/// <summary>A test that needs a real device. It is skipped unless the environment variable names the link.</summary>
public sealed class HardwareFactAttribute : FactAttribute
{
    public HardwareFactAttribute(string variable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
        {
            Skip = $"Device test: set {variable} to run it.";
        }
    }
}

/// <summary>
/// Device tests of Phase 1 (Plan section 11, Instruction v00.00.06 section 8). They connect in User Mode only:
/// reads, and one Lock when an earlier admin connection left the area open. Nothing is saved on the device and no
/// key is used. Links: ENVIT_CTRL_TEST_SERIAL = "COM7", ENVIT_CTRL_TEST_UDP and ENVIT_CTRL_TEST_TCP =
/// "192.168.0.100:1000".
/// </summary>
public class HardwareTests(ITestOutputHelper output)
{
    public const string SerialVariable = "ENVIT_CTRL_TEST_SERIAL";
    public const string UdpVariable = "ENVIT_CTRL_TEST_UDP";
    public const string TcpVariable = "ENVIT_CTRL_TEST_TCP";

    private readonly ProtocolDeviceConnector _connector = new();

    [HardwareFact(SerialVariable)]
    public void Serial_UserModeConnection() => Connect(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));

    [HardwareFact(UdpVariable)]
    public void Udp_UserModeConnection() => Connect(Ethernet(UdpVariable, EthernetProtocol.Udp));

    [HardwareFact(TcpVariable)]
    public void Tcp_UserModeConnection() => Connect(Ethernet(TcpVariable, EthernetProtocol.Tcp));

    [HardwareFact(TcpVariable)]
    public void Tcp_SecondConnection_IsRefused()
    {
        EthernetLink link = Ethernet(TcpVariable, EthernetProtocol.Tcp);
        using IControlDevice first = _connector.Open(link);
        output.WriteLine($"first connection: firmware {first.GetVersion()}");

        var ex = Assert.Throws<LinkOpenException>(() => _connector.Open(link));

        output.WriteLine($"second connection: {ex.Failure} ({ex.Message})");
        Assert.Equal(LinkOpenFailure.Refused, ex.Failure);
        Assert.Equal(first.GetVersion(), first.GetVersion());       // the first connection still works
    }

    [HardwareFact(TcpVariable)]
    // Measured 2026-12-02 on PSU_MAIN_APP v00.09.14: a closed TCP port of the device, and the device in UDP mode,
    // answer Refused after about 2 s. TimedOut stays allowed for a host that drops the request.
    public void Tcp_WrongPort_TimesOutOrIsRefused()
    {
        EthernetLink link = Ethernet(TcpVariable, EthernetProtocol.Tcp);
        var wrong = new EthernetLink(EthernetProtocol.Tcp, link.Address, link.Port == 65535 ? 65534 : link.Port + 1);

        var ex = Assert.Throws<LinkOpenException>(() => _connector.Open(wrong));

        output.WriteLine($"wrong port {wrong.Port}: {ex.Failure} ({ex.Message})");
        Assert.Contains(ex.Failure, new[] { LinkOpenFailure.TimedOut, LinkOpenFailure.Refused });
    }

    /// <summary>Runs the User Mode connection and writes what the device answered. A refusal is a valid answer of
    /// a device (not provisioned, bootloader); only a failed request fails the test.</summary>
    private void Connect(LinkSettings link)
    {
        using IControlDevice device = _connector.Open(link);
        var frames = new List<DeviceTraceEventArgs>();
        device.Trace += (_, e) => frames.Add(e);

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        output.WriteLine($"link: {device.LinkName}");
        output.WriteLine($"status: {result.Status}, refusal: {result.Refusal}, failed step: {result.FailedStep}, error: {result.Error?.Message}");
        output.WriteLine($"firmware: {result.FirmwareVersion}");
        if (result.Info is { } info)
        {
            output.WriteLine($"model '{info.ModelName}', S/N '{info.SerialNumber}', LED {info.LedChannels}, trigger in {info.TriggerInputs}, "
                + $"trigger out {info.TriggerOutputs}, motors {info.Motors}, mode mask 0x{info.ModeMask:X2}/0x{info.ModeDefined:X2}, "
                + $"brightness max {info.BrightnessMax}");
        }

        output.WriteLine($"operation mode: {result.OperationMode}");
        foreach (DeviceTraceEventArgs frame in frames)
        {
            output.WriteLine($"{frame.Kind,-9} {Convert.ToHexString(frame.Data)}");
        }

        Assert.NotEqual(ConnectStatus.Failed, result.Status);
        Assert.NotNull(result.FirmwareVersion);
        Assert.False(device.IsUnlocked());      // User Mode leaves the administrator area closed
        if (result.IsConnected)
        {
            Assert.True(result.Info!.IsProvisioned);
            Assert.InRange(result.Info.LedChannels, 1, 32);
            Assert.Equal(2, result.Info.TriggerOutputs);
            Assert.Equal(1023, result.Info.BrightnessMax);
            Assert.True(result.Info.Supports(OperationMode.Continuous));
            Assert.True(result.FirmwareVersion >= DeviceInfo.MinimumFirmware);
        }
    }

    private static EthernetLink Ethernet(string variable, EthernetProtocol protocol)
    {
        string[] parts = Environment.GetEnvironmentVariable(variable)!.Trim().Split(':');
        Assert.True(parts.Length == 2, $"{variable} must be address:port.");
        return new EthernetLink(protocol, IPAddress.Parse(parts[0]), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
