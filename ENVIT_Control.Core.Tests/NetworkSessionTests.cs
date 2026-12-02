using System.Net;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>Network settings through the session and the reconnect after changed settings were applied
/// (Plan sections 4.3, 6.2, 7.3; Instruction v00.03.02).</summary>
public class NetworkSessionTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly SerialLink Serial = new("COM10");
    private static readonly EthernetLink Udp = new(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.100"), 1000);

    private static readonly SessionOptions Quick = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(10),
        ReconnectTimeout = TimeSpan.FromMilliseconds(400),
        ReconnectRetryDelay = TimeSpan.FromMilliseconds(5),
    };

    private static NetworkSettings Settings(
        EthernetProtocol mode = EthernetProtocol.Udp, int port = 1000, string address = "192.168.0.100",
        string mask = "255.255.255.0", string gateway = "0.0.0.0") =>
        new(mode, port, IPAddress.Parse(address), IPAddress.Parse(mask), IPAddress.Parse(gateway));

    /// <summary>A connector that opens links to one simulated board, as often as it is asked.</summary>
    private static FakeConnector Board(SimulatedDevice device) => new(device.Open);

    private static DeviceSession Connect(
        SimulatedDevice device, LinkSettings link, out FakeConnector connector, AccessMode mode = AccessMode.User, SessionOptions? options = null)
    {
        connector = Board(device);
        return new SessionConnector(connector, options ?? Quick)
            .Connect(link, mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;
    }

    private static async Task Until(Func<bool> reached)
    {
        DateTime end = DateTime.UtcNow + Wait;
        while (!reached())
        {
            Assert.True(DateTime.UtcNow < end, "The state was not reached in time.");
            await Task.Delay(10);
        }
    }

    // ---- read and set ----

    [Fact]
    public async Task ReadNetwork_GivesTheSettingsInRamAndTheState()
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = Settings(port: 2000);
        using DeviceSession session = Connect(device, Serial, out _);

        NetworkState state = await session.ReadNetworkAsync().WaitAsync(Wait);

        Assert.Equal(Settings(port: 2000), state.InRam);
        Assert.Equal(Settings(), state.Status.InUse);
        Assert.True(state.Status.Pending);
    }

    [Fact]
    public async Task SetNetworkSettings_ChangesTheRamOnly()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector);

        NetworkSettings set = await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);

        Assert.Equal(Settings(address: "192.168.0.101"), set);
        Assert.Equal(Settings(), device.NetworkInUse);
        Assert.Equal(Udp, session.Link);
        Assert.Single(connector.Opened);
        Assert.Equal(new Version(0, 9, 15), await session.RunAsync(d => d.GetVersion()).WaitAsync(Wait));     // the link goes on

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetNetworkSettingsAsync(Settings(port: 0)).WaitAsync(Wait));
        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal(Settings(address: "192.168.0.101"), device.NetworkInRam);
    }

    // ---- apply without a broken link ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_OverSerial_KeepsTheLink(bool save)
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Serial, out FakeConnector connector);
        int changed = 0;
        session.LinkChanged += (_, _) => changed++;
        await session.SetNetworkSettingsAsync(Settings(EthernetProtocol.Tcp, 2000, "10.0.0.5", "255.0.0.0")).WaitAsync(Wait);

        NetworkApplyResult result = await session.ApplyNetworkAsync(save).WaitAsync(Wait);

        Assert.Equal(NetworkApplyOutcome.LinkKept, result.Outcome);
        Assert.Equal(Serial, result.Link);
        Assert.Equal(Serial, session.Link);
        Assert.Equal(Settings(EthernetProtocol.Tcp, 2000, "10.0.0.5", "255.0.0.0"), result.State.Status.InUse);
        Assert.False(result.State.Status.Pending);
        Assert.Equal(save ? 1 : 0, device.SaveCount);
        Assert.Single(connector.Opened);
        Assert.Equal(0, changed);
        Assert.False(session.IsLinkLost);
    }

    [Fact]
    public async Task Apply_OverEthernetWithoutAChange_KeepsTheLinkAndTheUnlock()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector, AccessMode.Admin);

        NetworkApplyResult applied = await session.ApplyNetworkAsync(save: false).WaitAsync(Wait);
        NetworkApplyResult saved = await session.ApplyNetworkAsync(save: true).WaitAsync(Wait);

        Assert.Equal(NetworkApplyOutcome.LinkKept, applied.Outcome);
        Assert.Equal(NetworkApplyOutcome.LinkKept, saved.Outcome);
        Assert.Single(connector.Opened);
        Assert.True(device.Unlocked);
        Assert.Equal(1, device.SaveCount);
        Assert.Equal(1, device.Calls.Count(c => c == "Unlock"));
    }

    [Fact]
    public async Task Apply_TheDeviceRejects_ChangesNothingForTheLink()
    {
        var device = SimulatedDevice.Provisioned();
        device.SaveFails = true;
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector);
        await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.ApplyNetworkAsync(save: true).WaitAsync(Wait));

        Assert.True(ex.IsRejected(RejectCode.Fail));
        Assert.Equal(Udp, session.Link);
        Assert.Single(connector.Opened);
        Assert.False(session.IsLinkLost);
        Assert.Equal(Settings(), device.NetworkInUse);
        Assert.Equal(new Version(0, 9, 15), await session.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
    }

    // ---- apply with a broken link: the program reaches the device again ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_ANewAddressOverUdp_GoesOnWithTheNewLink(bool save)
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector);
        var events = new List<LinkSettings>();
        int lost = 0;
        session.LinkChanged += (_, _) => events.Add(session.Link);
        session.LinkLost += (_, _) => lost++;
        session.Start();
        NetworkSettings wanted = Settings(address: "192.168.0.101", port: 1001);
        await session.SetNetworkSettingsAsync(wanted).WaitAsync(Wait);

        NetworkApplyResult result = await session.ApplyNetworkAsync(save).WaitAsync(Wait);

        var newLink = new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.101"), 1001);
        Assert.Equal(NetworkApplyOutcome.Reconnected, result.Outcome);
        Assert.Equal(newLink, result.Link);
        Assert.Equal(newLink, session.Link);
        Assert.Equal(wanted, result.State.Status.InUse);
        Assert.False(result.State.Status.Pending);
        Assert.Equal([newLink], events);
        Assert.Equal([Udp, newLink], connector.Opened);
        Assert.Equal(save ? wanted : Settings(), device.NetworkSaved);

        // The session goes on: requests and the status read work over the new link.
        Assert.Equal(700, await session.SetBrightnessAsync(0, 700).WaitAsync(Wait));
        int reads = device.Calls.Count(c => c == "GetOperationMode");
        await Until(() => device.Calls.Count(c => c == "GetOperationMode") >= reads + 3);
        Assert.False(session.IsLinkLost);
        Assert.Equal(0, lost);
    }

    [Fact]
    public async Task Apply_FromUdpToTcp_OpensATcpLink()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector);
        await session.SetNetworkSettingsAsync(Settings(EthernetProtocol.Tcp)).WaitAsync(Wait);

        NetworkApplyResult result = await session.ApplyNetworkAsync(save: false).WaitAsync(Wait);

        var tcp = new EthernetLink(EthernetProtocol.Tcp, IPAddress.Parse("192.168.0.100"), 1000);
        Assert.Equal(NetworkApplyOutcome.Reconnected, result.Outcome);
        Assert.Equal(tcp, session.Link);
        Assert.Equal("TCP 192.168.0.100:1000", session.Link.DisplayName);
        Assert.Equal([Udp, tcp], connector.Opened);
    }

    [Fact]
    public async Task Apply_OnlyTheGatewayChanged_ReconnectsToTheSameAddress()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector);
        await session.SetNetworkSettingsAsync(Settings(gateway: "192.168.0.1")).WaitAsync(Wait);

        NetworkApplyResult result = await session.ApplyNetworkAsync(save: false).WaitAsync(Wait);

        // The device breaks the Ethernet stream for every changed setting, also when the address stays.
        Assert.Equal(NetworkApplyOutcome.Reconnected, result.Outcome);
        Assert.Equal(Udp, session.Link);
        Assert.Equal([Udp, Udp], connector.Opened);
        Assert.Equal(Settings(gateway: "192.168.0.1"), result.State.Status.InUse);
    }

    [Fact]
    public async Task Apply_AdminMode_UnlocksAgainWithTheKeyOfTheSession()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out _, AccessMode.Admin);
        int logged = session.ProtocolLog.Count;
        await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);

        NetworkApplyResult result = await session.ApplyNetworkAsync(save: false).WaitAsync(Wait);

        Assert.Equal(NetworkApplyOutcome.Reconnected, result.Outcome);
        Assert.True(device.Unlocked);                                   // locked by the new Ethernet link, opened again
        Assert.Equal(2, device.Calls.Count(c => c == "Unlock"));
        Assert.Equal("PSU_MAIN_APP", await session.RunAsync(d => d.GetFirmwareName()).WaitAsync(Wait));     // an administrator command
        Assert.True(session.ProtocolLog.Count > logged + 6);            // the new link is written to the Protocol Log too
    }

    [Fact]
    public async Task Apply_TheDeviceNeedsAMoment_IsAskedAgainUntilItAnswers()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector);
        await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);

        // After the apply the device stays silent for the first three version reads.
        int silent = 0;
        device.Fault = method =>
            method == "GetVersion" && device.NetworkApplyCount > 0 && silent++ < 3
                ? new DeviceException(DeviceFailure.Timeout, 0xF0, "not up yet") : null;

        NetworkApplyResult result = await session.ApplyNetworkAsync(save: false).WaitAsync(Wait);

        Assert.Equal(NetworkApplyOutcome.Reconnected, result.Outcome);
        Assert.Equal(5, connector.Opened.Count);        // the first link, three tries without an answer, the one that worked
        Assert.False(session.IsLinkLost);
    }

    [Fact]
    public async Task Apply_RequestsThatWaitMeanwhile_AreServedOverTheNewLink()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out _);
        await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);

        Task<NetworkApplyResult> apply = session.ApplyNetworkAsync(save: false);
        Task<int> brightness = session.SetBrightnessAsync(1, 321);

        Assert.Equal(NetworkApplyOutcome.Reconnected, (await apply.WaitAsync(Wait)).Outcome);
        Assert.Equal(321, await brightness.WaitAsync(Wait));
        Assert.Equal(321, device.Brightness[1]);
    }

    // ---- the device cannot be reached again ----

    [Fact]
    public async Task Apply_TheDeviceDoesNotAnswerAtTheNewAddress_EndsTheConnection()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out FakeConnector connector, AccessMode.Admin);
        int lost = 0;
        int changed = 0;
        session.LinkLost += (_, _) => lost++;
        session.LinkChanged += (_, _) => changed++;
        session.Start();
        await session.SetNetworkSettingsAsync(Settings(address: "10.9.8.7", mask: "255.0.0.0")).WaitAsync(Wait);
        device.Fault = method => device.NetworkApplyCount > 0 ? new DeviceException(DeviceFailure.Timeout, 0, "unreachable from this PC") : null;

        var ex = await Assert.ThrowsAsync<NetworkReconnectException>(() => session.ApplyNetworkAsync(save: false).WaitAsync(Wait));

        Assert.Equal(new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("10.9.8.7"), 1000), ex.NewLink);
        Assert.Contains("UDP 10.9.8.7:1000", ex.Message);
        Assert.IsType<DeviceException>(ex.InnerException);
        Assert.True(connector.Opened.Count > 2);            // tried more than once
        Assert.True(session.IsLinkLost);
        Assert.Equal(Udp, session.Link);                    // no new link was taken
        Assert.Equal(0, changed);

        // The connection is over: requests fail at once and the status read has stopped. The failure is told by
        // the caller of the apply, so the link loss event stays quiet.
        var later = await Assert.ThrowsAsync<DeviceException>(() => session.SetBrightnessAsync(0, 1).WaitAsync(Wait));
        Assert.Equal(DeviceFailure.Link, later.Failure);
        int calls = device.Calls.Count;
        await Task.Delay(60);
        Assert.Equal(calls, device.Calls.Count);
        Assert.Equal(0, lost);
    }

    [Fact]
    public async Task Apply_AnotherDeviceAnswersAtTheNewAddress_IsNotTaken()
    {
        var device = SimulatedDevice.Provisioned();
        var other = SimulatedDevice.Provisioned();
        other.Info = other.Info with { SerialNumber = "SIM999999" };
        other.NetworkInRam = other.NetworkInUse = Settings(address: "192.168.0.101");
        var newLink = new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.101"), 1000);
        var connector = new FakeConnector(link => link == newLink ? other.Open(link) : device.Open(link));
        using DeviceSession session = new SessionConnector(connector, Quick).Connect(Udp, AccessMode.User).Session!;
        await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);

        var ex = await Assert.ThrowsAsync<NetworkReconnectException>(() => session.ApplyNetworkAsync(save: false).WaitAsync(Wait));

        Assert.Contains("Another device answers", ex.InnerException!.Message);
        Assert.Contains("SIM999999", ex.InnerException.Message);
        Assert.True(session.IsLinkLost);
        Assert.DoesNotContain("SetBrightness", other.Calls);
    }

    [Fact]
    public async Task Apply_TheKeyIsRefusedAfterTheReconnect_EndsTheConnection()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, Udp, out _, AccessMode.Admin);
        await session.SetNetworkSettingsAsync(Settings(address: "192.168.0.101")).WaitAsync(Wait);
        device.MasterKey = "ANOTHER-KEY"u8.ToArray();          // the key of the device changed meanwhile
        device.AdminKey = null;

        var ex = await Assert.ThrowsAsync<NetworkReconnectException>(() => session.ApplyNetworkAsync(save: false).WaitAsync(Wait));

        Assert.True(((DeviceException)ex.InnerException!).IsRejected(RejectCode.Invalid));
        Assert.True(session.IsLinkLost);
        Assert.False(device.Unlocked);
    }

    // ---- the worker ----

    [Fact]
    public async Task Worker_ReplaceDevice_IsDoneFromARequest()
    {
        var first = SimulatedDevice.Provisioned();
        var second = SimulatedDevice.Provisioned();
        second.FirmwareVersion = new Version(0, 9, 16);
        using var worker = new DeviceWorker(first);

        Assert.Throws<InvalidOperationException>(() => worker.ReplaceDevice(second));       // not from another thread

        await worker.RunAsync(_ => worker.ReplaceDevice(second)).WaitAsync(Wait);
        Assert.Equal(new Version(0, 9, 16), await worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
        Assert.DoesNotContain("GetVersion", first.Calls);
    }

    [Fact]
    public async Task Worker_GiveUp_FailsRequestsAndRaisesNoLinkLoss()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        int lost = 0;
        worker.LinkLost += (_, _) => lost++;
        worker.StartPolling(TimeSpan.FromMilliseconds(5), d => d.GetVersion());

        worker.GiveUp();

        Assert.True(worker.IsLinkLost);
        var ex = await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
        Assert.Equal(DeviceFailure.Link, ex.Failure);
        await Task.Delay(40);
        int calls = device.Calls.Count;
        await Task.Delay(40);
        Assert.Equal(calls, device.Calls.Count);        // polling has stopped
        Assert.Equal(0, lost);
    }
}
