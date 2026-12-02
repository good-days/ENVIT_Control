using System.Net;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Transport.Tests.Simulation;

namespace ENVIT_Control.Transport.Tests;

/// <summary>Network settings through the DLL (Instruction v00.03.01 section 5).</summary>
public class ProtocolNetworkCommandTests
{
    private static (ProtocolControlDevice Device, VirtualDevice Board) Create()
    {
        var board = new VirtualDevice();
        return (new ProtocolControlDevice(board, "VIRTUAL"), board);
    }

    private static NetworkSettings Settings(
        EthernetProtocol mode = EthernetProtocol.Udp, int port = 1000, string address = "192.168.0.100",
        string mask = "255.255.255.0", string gateway = "0.0.0.0") =>
        new(mode, port, IPAddress.Parse(address), IPAddress.Parse(mask), IPAddress.Parse(gateway));

    [Fact]
    public void GetNetworkSettings_ReadsTheSettingsInRam()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.NetworkInRam = [1, 0x88, 0x13, 10, 1, 2, 3, 255, 255, 0, 0, 10, 1, 0, 1];

        Assert.Equal(Settings(EthernetProtocol.Tcp, 5000, "10.1.2.3", "255.255.0.0", "10.1.0.1"), device.GetNetworkSettings());
        Assert.Equal((VirtualDevice.Enq, (byte)0xE0, 0), (board.Requests[0].Lead, board.Requests[0].Command, board.Requests[0].Payload.Length));
    }

    [Fact]
    public void SetNetworkSettings_SendsEveryValueAndReturnsTheAnswer()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        NetworkSettings wanted = Settings(EthernetProtocol.Tcp, 5000, "192.168.0.101", "255.255.255.0", "192.168.0.1");

        Assert.Equal(wanted, device.SetNetworkSettings(wanted));

        Assert.Equal((VirtualDevice.Soh, (byte)0xE0), (board.Requests[0].Lead, board.Requests[0].Command));

        // mode TCP, port 5000 little endian, then address, mask and gateway in network order
        Assert.Equal([0x01, 0x88, 0x13, 192, 168, 0, 101, 255, 255, 255, 0, 192, 168, 0, 1], board.Requests[0].Payload);
        Assert.Equal(board.Requests[0].Payload, board.NetworkInRam);
        Assert.Equal((byte)0, board.NetworkInUse[0]);       // in RAM only
    }

    [Theory]
    [InlineData(0, "192.168.0.100", "255.255.255.0", "0.0.0.0")]
    [InlineData(1000, "127.0.0.1", "255.255.255.0", "0.0.0.0")]
    [InlineData(1000, "192.168.0.100", "255.255.255.255", "0.0.0.0")]
    [InlineData(1000, "192.168.0.100", "255.255.255.0", "224.0.0.1")]
    public void SetNetworkSettings_TheDeviceRejects_IsARangeRejection(int port, string address, string mask, string gateway)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        var ex = Assert.Throws<DeviceException>(() => device.SetNetworkSettings(Settings(port: port, address: address, mask: mask, gateway: gateway)));

        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal(0xE0, ex.Command);
        Assert.Equal((byte)100, board.NetworkInRam[6]);
    }

    [Fact]
    public void SetNetworkSettings_WhatTheProtocolCannotCarry_IsNotSent()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetNetworkSettings(Settings(port: 65536)));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetNetworkSettings(Settings(port: -1)));
        Assert.Throws<ArgumentException>(() => device.SetNetworkSettings(Settings() with { Address = IPAddress.IPv6Loopback }));
        Assert.Empty(board.Requests);
    }

    [Fact]
    public void GetNetworkStatus_ReadsWhatIsInUse()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.NetworkInUse = [1, 0x88, 0x13, 10, 1, 2, 3, 255, 255, 0, 0, 10, 1, 0, 1];
        board.Mac = [0x00, 0x08, 0xDC, 0xAB, 0xCD, 0xEF];
        board.MacSource = 1;

        NetworkStatus status = device.GetNetworkStatus();

        Assert.Equal(Settings(EthernetProtocol.Tcp, 5000, "10.1.2.3", "255.255.0.0", "10.1.0.1"), status.InUse);
        Assert.Equal("00-08-DC-AB-CD-EF", status.MacAddress);
        Assert.True(status.MacIsSet);
        Assert.True(status.Pending);            // the settings in RAM are still the default ones
        Assert.True(status.LinkUp);
        Assert.True(status.Ready);
        Assert.Equal((VirtualDevice.Enq, (byte)0xE9), (board.Requests[0].Lead, board.Requests[0].Command));
    }

    [Fact]
    public void GetNetworkStatus_TellsACableThatIsOutAndAControllerThatIsNotReady()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.EthernetLink = false;
        board.EthernetReady = false;

        NetworkStatus status = device.GetNetworkStatus();

        Assert.False(status.LinkUp);
        Assert.False(status.Ready);
        Assert.False(status.Pending);
        Assert.False(status.MacIsSet);
    }

    [Fact]
    public void Apply_SendsTheApplyCommandAndTheDeviceUsesTheSettings()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        device.SetNetworkSettings(Settings(port: 2000));

        device.ApplyNetworkSettings();

        Assert.Equal((VirtualDevice.Soh, (byte)0xEF, 0), (board.Requests[1].Lead, board.Requests[1].Command, board.Requests[1].Payload.Length));
        Assert.Equal(board.NetworkInRam, board.NetworkInUse);
        Assert.Equal(1, board.NetworkApplyCount);
        Assert.Equal(0, board.SaveCount);
        Assert.False(device.GetNetworkStatus().Pending);
    }

    [Fact]
    public void Save_SendsTheSaveCommandOfTheNetworkGroup()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        device.SetNetworkSettings(Settings(EthernetProtocol.Tcp));

        device.SaveNetworkSettings();

        Assert.Equal((VirtualDevice.Soh, (byte)0xE7, 0), (board.Requests[1].Lead, board.Requests[1].Command, board.Requests[1].Payload.Length));
        Assert.Equal(1, board.SaveCount);
        Assert.Equal((byte)1, board.NetworkInUse[0]);
    }

    [Fact]
    public void Save_Failed_IsAFailRejectionAndAppliesNothing()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        device.SetNetworkSettings(Settings(port: 2000));
        board.SaveFault = 0x03;

        var ex = Assert.Throws<DeviceException>(() => device.SaveNetworkSettings());

        Assert.True(ex.IsRejected(RejectCode.Fail));
        Assert.Equal(0xE7, ex.Command);
        Assert.Equal(0, board.NetworkApplyCount);
    }

    [Fact]
    public void Bootloader_KnowsNoNetworkCommand()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.FirmwareName = "PSU_MAIN_BL";

        Assert.True(Assert.Throws<DeviceException>(() => device.GetNetworkSettings()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetNetworkStatus()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.ApplyNetworkSettings()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SaveNetworkSettings()).IsRejected(RejectCode.UnknownCommand));
    }
}
