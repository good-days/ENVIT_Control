using System.Net;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>Network settings: the rules of the device, the values and the simulated device (Plan section 7.3;
/// Instruction v00.03.01).</summary>
public class NetworkTests
{
    private static IPAddress Ip(string text) => IPAddress.Parse(text);

    private static NetworkSettings Settings(
        EthernetProtocol mode = EthernetProtocol.Udp, int port = 1000, string address = "192.168.0.100",
        string mask = "255.255.255.0", string gateway = "0.0.0.0") =>
        new(mode, port, Ip(address), Ip(mask), Ip(gateway));

    // ---- rules ----

    [Theory]
    [InlineData("192.168.0.100", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("223.255.255.255", true)]
    [InlineData("0.0.0.1", true)]           // only 0.0.0.0 itself is refused
    [InlineData("0.0.0.0", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.255.255.255", false)]
    [InlineData("224.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    public void IsHostAddress_FollowsTheDevice(string address, bool expected)
    {
        Assert.Equal(expected, NetworkRules.IsHostAddress(Ip(address)));
    }

    [Fact]
    public void IsHostAddress_RefusesWhatIsNoIpv4Address()
    {
        Assert.False(NetworkRules.IsHostAddress(null));
        Assert.False(NetworkRules.IsHostAddress(IPAddress.IPv6Loopback));
        Assert.False(NetworkRules.IsSubnetMask(IPAddress.IPv6Loopback));
        Assert.False(NetworkRules.IsGateway(null));
    }

    [Theory]
    [InlineData("255.255.255.0", 24)]
    [InlineData("255.255.255.252", 30)]
    [InlineData("128.0.0.0", 1)]
    [InlineData("255.255.0.0", 16)]
    [InlineData("255.255.255.255", 32)]
    [InlineData("0.0.0.0", 0)]
    [InlineData("255.0.255.0", -1)]         // a gap
    [InlineData("0.255.255.255", -1)]
    [InlineData("255.255.255.253", -1)]
    public void PrefixLength_CountsTheOnesFromTheLeft(string mask, int expected)
    {
        Assert.Equal(expected, NetworkRules.PrefixLength(Ip(mask)));
        Assert.Equal(expected is >= 1 and <= 30, NetworkRules.IsSubnetMask(Ip(mask)));
    }

    [Theory]
    [InlineData("0.0.0.0", true)]           // no gateway
    [InlineData("192.168.0.1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("224.0.0.1", false)]
    public void IsGateway_IsNoneOrAHostAddress(string gateway, bool expected)
    {
        Assert.Equal(expected, NetworkRules.IsGateway(Ip(gateway)));
    }

    [Fact]
    public void SameSubnet_ComparesTheNetworkPart()
    {
        Assert.True(NetworkRules.SameSubnet(Ip("192.168.0.10"), Ip("192.168.0.100"), Ip("255.255.255.0")));
        Assert.False(NetworkRules.SameSubnet(Ip("192.168.0.10"), Ip("192.168.1.100"), Ip("255.255.255.0")));
        Assert.True(NetworkRules.SameSubnet(Ip("192.168.0.10"), Ip("192.168.1.100"), Ip("255.255.0.0")));
    }

    // ---- settings ----

    [Fact]
    public void Check_NamesTheFirstFieldTheDeviceWouldReject()
    {
        Assert.Equal(NetworkIssue.None, Settings().Check());
        Assert.True(Settings(gateway: "192.168.0.1").IsValid);
        Assert.Equal(NetworkIssue.Port, Settings(port: 0, address: "0.0.0.0").Check());
        Assert.Equal(NetworkIssue.Port, Settings(port: 65536).Check());
        Assert.Equal(NetworkIssue.None, Settings(port: 65535).Check());
        Assert.Equal(NetworkIssue.Address, Settings(address: "127.0.0.1", mask: "0.0.0.0").Check());
        Assert.Equal(NetworkIssue.SubnetMask, Settings(mask: "255.0.255.0", gateway: "224.0.0.1").Check());
        Assert.Equal(NetworkIssue.SubnetMask, Settings(mask: "255.255.255.255").Check());
        Assert.Equal(NetworkIssue.Gateway, Settings(gateway: "224.0.0.1").Check());
    }

    [Fact]
    public void Settings_CompareByValueAndGiveTheLinkOfAHost()
    {
        Assert.Equal(Settings(), Settings());
        Assert.NotEqual(Settings(), Settings(port: 1001));
        Assert.NotEqual(Settings(), Settings(mode: EthernetProtocol.Tcp));
        Assert.NotEqual(Settings(), Settings(gateway: "192.168.0.1"));

        Assert.Equal(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.100"), 1000), Settings().ToLink());
        Assert.Equal(
            new EthernetLink(EthernetProtocol.Tcp, Ip("10.1.2.3"), 5000),
            Settings(EthernetProtocol.Tcp, 5000, "10.1.2.3", "255.0.0.0").ToLink());
    }

    [Theory]
    [InlineData("192.168.0.10", "255.255.255.0", "192.168.0.100", "255.255.255.0", true)]
    [InlineData("192.168.0.10", "255.255.255.0", "192.168.1.100", "255.255.255.0", false)]
    [InlineData("192.168.0.10", "255.255.0.0", "192.168.1.100", "255.255.255.0", false)]    // the device would answer through its gateway
    [InlineData("192.168.0.10", "255.255.0.0", "192.168.1.100", "255.255.0.0", true)]
    public void IsReachableFrom_NeedsTheSameSubnetOnBothSides(string host, string hostMask, string device, string deviceMask, bool expected)
    {
        Assert.Equal(expected, Settings(address: device, mask: deviceMask).IsReachableFrom(Ip(host), Ip(hostMask)));
    }

    // ---- simulated device ----

    [Fact]
    public void Simulated_StartsWithTheDefaultSettingsInUse()
    {
        var device = SimulatedDevice.Provisioned();

        Assert.Equal(Settings(), device.GetNetworkSettings());
        NetworkStatus status = device.GetNetworkStatus();
        Assert.Equal(Settings(), status.InUse);
        Assert.False(status.Pending);
        Assert.True(status.LinkUp);
        Assert.True(status.Ready);
        Assert.False(status.MacIsSet);
        Assert.Equal("02-00-00-51-4D-01", status.MacAddress);
    }

    [Fact]
    public void Simulated_Set_ChangesTheRamOnlyUntilApply()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkSettings wanted = Settings(EthernetProtocol.Tcp, 2000, "192.168.0.101");

        Assert.Equal(wanted, device.SetNetworkSettings(wanted));

        Assert.Equal(wanted, device.GetNetworkSettings());
        Assert.Equal(Settings(), device.GetNetworkStatus().InUse);
        Assert.True(device.GetNetworkStatus().Pending);
        Assert.Equal(0, device.NetworkApplyCount);

        device.ApplyNetworkSettings();

        Assert.Equal(wanted, device.GetNetworkStatus().InUse);
        Assert.False(device.GetNetworkStatus().Pending);
        Assert.Equal(1, device.NetworkApplyCount);
        Assert.Equal(Settings(), device.NetworkSaved);      // an apply saves nothing
        Assert.Equal(0, device.SaveCount);
    }

    [Theory]
    [InlineData(0, "192.168.0.100", "255.255.255.0", "0.0.0.0")]
    [InlineData(1000, "0.0.0.0", "255.255.255.0", "0.0.0.0")]
    [InlineData(1000, "192.168.0.100", "255.0.255.0", "0.0.0.0")]
    [InlineData(1000, "192.168.0.100", "255.255.255.0", "127.0.0.1")]
    public void Simulated_Set_WithAValueThatIsNotValid_IsRejectedAndChangesNothing(int port, string address, string mask, string gateway)
    {
        var device = SimulatedDevice.Provisioned();

        var ex = Assert.Throws<DeviceException>(() => device.SetNetworkSettings(Settings(port: port, address: address, mask: mask, gateway: gateway)));

        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal(Settings(), device.NetworkInRam);
    }

    [Fact]
    public void Simulated_Apply_WithoutAChange_KeepsTheLink()
    {
        var device = SimulatedDevice.Provisioned().Open(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.100"), 1000));
        device.Unlock(device.MasterKey);

        device.ApplyNetworkSettings();
        device.SaveNetworkSettings();

        Assert.True(device.Responding);
        Assert.True(device.Unlocked);
        Assert.Equal(0, device.NetworkApplyCount);
        Assert.Equal(1, device.SaveCount);
    }

    [Fact]
    public void Simulated_Apply_OverEthernet_BreaksTheLinkAfterTheResponse()
    {
        var device = SimulatedDevice.Provisioned().Open(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.100"), 1000));
        device.Unlock(device.MasterKey);
        device.SetNetworkSettings(Settings(address: "192.168.0.101"));

        device.ApplyNetworkSettings();              // answered: the link breaks after the response

        var ex = Assert.Throws<DeviceException>(() => device.GetVersion());
        Assert.Equal(DeviceFailure.Timeout, ex.Failure);
        Assert.False(device.Unlocked);

        // The old address stays silent; the new one answers, with the administrator area locked.
        device.Open(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.100"), 1000));
        Assert.Throws<DeviceException>(() => device.GetVersion());
        device.Open(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.101"), 1000));
        Assert.Equal(new Version(0, 9, 15), device.GetVersion());
        Assert.False(device.IsUnlocked());
    }

    [Fact]
    public void Simulated_Apply_OverSerial_KeepsTheLinkAndTheUnlock()
    {
        var device = SimulatedDevice.Provisioned().Open(new SerialLink("COM10"));
        device.Unlock(device.MasterKey);
        device.SetNetworkSettings(Settings(EthernetProtocol.Tcp));

        device.ApplyNetworkSettings();

        Assert.Equal(new Version(0, 9, 15), device.GetVersion());
        Assert.True(device.IsUnlocked());
        Assert.Equal(EthernetProtocol.Tcp, device.GetNetworkStatus().InUse.Mode);
    }

    [Fact]
    public void Simulated_Save_SavesAndApplies()
    {
        var device = SimulatedDevice.Provisioned().Open(new SerialLink("COM10"));
        NetworkSettings wanted = Settings(port: 2000);
        device.SetNetworkSettings(wanted);

        device.SaveNetworkSettings();

        Assert.Equal(wanted, device.NetworkSaved);
        Assert.Equal(wanted, device.NetworkInUse);
        Assert.Equal(1, device.SaveCount);

        device.SaveFails = true;
        device.SetNetworkSettings(Settings(port: 3000));
        Assert.True(Assert.Throws<DeviceException>(() => device.SaveNetworkSettings()).IsRejected(RejectCode.Fail));
        Assert.Equal(wanted, device.NetworkSaved);
        Assert.Equal(wanted, device.NetworkInUse);          // a failed save applies nothing
    }

    [Fact]
    public void Simulated_TheUserDataSave_SavesTheNetworkSettingsWithoutApplyingThem()
    {
        var device = SimulatedDevice.Provisioned();
        device.SetNetworkSettings(Settings(port: 2000));

        device.SaveUserData();

        Assert.Equal(Settings(port: 2000), device.NetworkSaved);
        Assert.Equal(Settings(), device.NetworkInUse);
        Assert.True(device.GetNetworkStatus().Pending);
    }

    [Fact]
    public void Simulated_Open_FollowsTheLinkRulesOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();

        // UDP opens in any case; a wrong port gets no answer.
        device.Open(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.100"), 1001));
        Assert.Equal(DeviceFailure.Timeout, Assert.Throws<DeviceException>(() => device.GetVersion()).Failure);

        // TCP to a device in UDP mode is refused (measured on the device, Plan section 7.1).
        var ex = Assert.Throws<LinkOpenException>(() => device.Open(new EthernetLink(EthernetProtocol.Tcp, Ip("192.168.0.100"), 1000)));
        Assert.Equal(LinkOpenFailure.Refused, ex.Failure);

        device.NetworkInRam = device.NetworkInUse = Settings(EthernetProtocol.Tcp);
        device.Open(new EthernetLink(EthernetProtocol.Tcp, Ip("192.168.0.100"), 1000));
        Assert.Equal(new Version(0, 9, 15), device.GetVersion());

        // A device in TCP mode does not answer UDP.
        device.Open(new EthernetLink(EthernetProtocol.Udp, Ip("192.168.0.100"), 1000));
        Assert.Throws<DeviceException>(() => device.GetVersion());

        // The object can be opened again after it was closed.
        device.Dispose();
        device.Open(new SerialLink("COM10"));
        Assert.False(device.IsDisposed);
        Assert.Equal(new Version(0, 9, 15), device.GetVersion());
    }

    [Fact]
    public void Simulated_Bootloader_KnowsNoNetworkCommand()
    {
        var device = SimulatedDevice.Bootloader();

        Assert.True(Assert.Throws<DeviceException>(() => device.GetNetworkSettings()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetNetworkSettings(Settings())).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetNetworkStatus()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.ApplyNetworkSettings()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SaveNetworkSettings()).IsRejected(RejectCode.UnknownCommand));
    }
}
