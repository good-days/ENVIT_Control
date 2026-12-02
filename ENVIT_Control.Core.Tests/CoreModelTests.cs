using System.Net;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>Models of the device contract (Instruction v00.00.02 sections 2 to 4, 6).</summary>
public class CoreModelTests
{
    // ---- key text ----

    [Theory]
    [InlineData("abcd", 4)]
    [InlineData("A key with spaces ~!", 20)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", 32)]
    public void AdminKeyText_AcceptsPrintableAscii(string text, int length)
    {
        byte[]? key = AdminKeyText.ToKey(text);

        Assert.NotNull(key);
        Assert.Equal(length, key.Length);
        Assert.Equal((byte)text[0], key[0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0")]
    [InlineData("abc\tdef")]
    [InlineData("한글키입력")]
    public void AdminKeyText_RefusesOtherText(string? text)
    {
        Assert.Null(AdminKeyText.ToKey(text));
    }

    // ---- device information ----

    [Fact]
    public void DeviceInfo_TellsTheSupportedModes()
    {
        DeviceInfo info = SimulatedDevice.DefaultInfo with { ModeMask = 0x05 };

        Assert.True(info.Supports(OperationMode.Continuous));
        Assert.False(info.Supports(OperationMode.Strobe));
        Assert.True(info.Supports(OperationMode.Sequential));
    }

    [Fact]
    public void DeviceInfo_WithoutLedChannels_IsNotProvisioned()
    {
        Assert.True(SimulatedDevice.DefaultInfo.IsProvisioned);
        Assert.False(SimulatedDevice.NotProvisionedInfo.IsProvisioned);
    }

    // ---- failures ----

    [Fact]
    public void DeviceException_KeepsTheRejectCodeOfARejectionOnly()
    {
        var rejected = new DeviceException(DeviceFailure.Rejected, 0xF3, "NAK", null, RejectCode.UnknownCommand);
        var timeout = new DeviceException(DeviceFailure.Timeout, 0xF3, "timeout", null, RejectCode.UnknownCommand);

        Assert.True(rejected.IsRejected(RejectCode.UnknownCommand));
        Assert.False(rejected.IsRejected(RejectCode.Invalid));
        Assert.False(rejected.IsLinkLoss);
        Assert.Equal(RejectCode.None, timeout.RejectCode);
        Assert.True(timeout.IsLinkLoss);
        Assert.True(new DeviceException(DeviceFailure.Link, 0, "closed").IsLinkLoss);
        Assert.False(new DeviceException(DeviceFailure.Response, 0, "bad").IsLinkLoss);
    }

    // ---- link settings ----

    [Fact]
    public void SerialLink_ShowsThePortName()
    {
        var link = new SerialLink("COM10");

        Assert.Equal("COM10", link.DisplayName);
        Assert.Equal(115200, SerialLink.BaudRate);
        Assert.Equal(new SerialLink("COM10"), link);
        Assert.Throws<ArgumentException>(() => new SerialLink(" "));
    }

    [Fact]
    public void EthernetLink_ShowsProtocolAddressAndPort()
    {
        var udp = new EthernetLink(EthernetProtocol.Udp, EthernetLink.DefaultAddress, EthernetLink.DefaultPort);
        var tcp = new EthernetLink(EthernetProtocol.Tcp, IPAddress.Parse("10.1.2.3"), 5000);

        Assert.Equal("UDP 192.168.0.100:1000", udp.DisplayName);
        Assert.Equal("TCP 10.1.2.3:5000", tcp.DisplayName);
        Assert.Equal(new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.100"), 1000), udp);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void EthernetLink_RefusesAPortOutOfRange(int port)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EthernetLink(EthernetProtocol.Udp, EthernetLink.DefaultAddress, port));
    }

    [Fact]
    public void EthernetLink_RefusesAnIpv6Address()
    {
        Assert.Throws<ArgumentException>(() => new EthernetLink(EthernetProtocol.Tcp, IPAddress.IPv6Loopback, 1000));
    }

    // ---- simulated device ----

    [Fact]
    public void SimulatedDevice_HidesTheAdministratorAreaWhileLocked()
    {
        var device = SimulatedDevice.Provisioned();

        var ex = Assert.Throws<DeviceException>(() => device.GetFirmwareName());

        Assert.True(ex.IsRejected(RejectCode.UnknownCommand));
    }

    [Fact]
    public void SimulatedDevice_WrongKey_LocksAnOpenArea()
    {
        var device = SimulatedDevice.Provisioned();
        device.Unlock(device.MasterKey);
        Assert.True(device.IsUnlocked());

        var ex = Assert.Throws<DeviceException>(() => device.Unlock("NOT-THE-KEY"u8.ToArray()));

        Assert.True(ex.IsRejected(RejectCode.Invalid));
        Assert.False(device.IsUnlocked());
    }

    [Fact]
    public void SimulatedDevice_Bootloader_KnowsNeitherDeviceInformationNorOperationMode()
    {
        var device = SimulatedDevice.Bootloader();

        Assert.True(Assert.Throws<DeviceException>(() => device.GetDeviceInfo()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetOperationMode()).IsRejected(RejectCode.UnknownCommand));
        Assert.Equal(new Version(0, 3, 6), device.GetVersion());
    }

    [Fact]
    public void SimulatedDevice_BrokenLink_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        var traces = new List<DeviceTraceKind>();
        device.Trace += (_, e) => traces.Add(e.Kind);
        device.LinkBroken = true;

        var ex = Assert.Throws<DeviceException>(() => device.GetVersion());

        Assert.Equal(DeviceFailure.Link, ex.Failure);
        Assert.Empty(traces);
    }

    [Fact]
    public void SimulatedDevice_TracesRequestAndResponseWithoutTheKey()
    {
        var device = SimulatedDevice.Provisioned();
        var traces = new List<DeviceTraceEventArgs>();
        device.Trace += (_, e) => traces.Add(e);

        device.Unlock(device.MasterKey);

        Assert.Equal([DeviceTraceKind.Sent, DeviceTraceKind.Received], traces.Select(t => t.Kind));
        Assert.All(traces, t => Assert.Equal([SimulatedDevice.CommandAdmin], t.Data));
    }

    [Fact]
    public void SimulatedDevice_AfterDispose_RefusesRequests()
    {
        var device = SimulatedDevice.Provisioned();
        device.Dispose();

        Assert.True(device.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => device.GetVersion());
    }
}
