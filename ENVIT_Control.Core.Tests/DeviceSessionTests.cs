using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>A connector that hands out a prepared device, or fails to open.</summary>
internal sealed class FakeConnector(Func<LinkSettings, IControlDevice> open) : IDeviceConnector
{
    public FakeConnector(IControlDevice device)
        : this(_ => device)
    {
    }

    public List<LinkSettings> Opened { get; } = [];

    public IReadOnlyList<string> PortNames { get; set; } = ["COM3", "COM10"];

    public IReadOnlyList<string> GetSerialPortNames() => PortNames;

    public IControlDevice Open(LinkSettings link)
    {
        Opened.Add(link);
        return open(link);
    }
}

/// <summary>Connecting and the session (Plan sections 5.3, 6.1 to 6.3, D22; Instruction v00.00.04 section 3).</summary>
public class DeviceSessionTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly LinkSettings Link = new SerialLink("COM10");
    private static readonly SessionOptions Fast = new() { PollInterval = TimeSpan.FromMilliseconds(10) };

    [Fact]
    public void Connect_LinkThatDoesNotOpen_ReturnsTheLinkError()
    {
        var connector = new FakeConnector(_ => throw new LinkOpenException(LinkOpenFailure.PortInUse, "COM10: in use"));

        ConnectOutcome outcome = new SessionConnector(connector).Connect(Link, AccessMode.User);

        Assert.Equal(LinkOpenFailure.PortInUse, outcome.LinkError?.Failure);
        Assert.Null(outcome.Result);
        Assert.Null(outcome.Session);
    }

    [Fact]
    public void Connect_RefusedDevice_IsClosedAgain()
    {
        var device = SimulatedDevice.NotProvisioned();

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.User);

        Assert.Equal(RefusalReason.NotProvisioned, outcome.Result?.Refusal);
        Assert.Null(outcome.Session);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public void Connect_DeviceWithoutAnswer_IsClosedAgain()
    {
        var device = SimulatedDevice.Provisioned();
        device.Responding = false;

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.User);

        Assert.Equal(ConnectStatus.Failed, outcome.Result?.Status);
        Assert.Null(outcome.Session);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public void Connect_UserMode_MakesASessionWithoutProtocolLog()
    {
        var device = SimulatedDevice.Provisioned();
        var connector = new FakeConnector(device);

        ConnectOutcome outcome = new SessionConnector(connector).Connect(Link, AccessMode.User);
        using DeviceSession session = outcome.Session!;

        Assert.Equal([Link], connector.Opened);
        Assert.Equal(AccessMode.User, session.Mode);
        Assert.Equal(DeviceState.Application, session.State);
        Assert.Equal(new Version(0, 9, 15), session.FirmwareVersion);
        Assert.Equal(SimulatedDevice.DefaultInfo, session.Info);
        Assert.Equal(OperationMode.Continuous, session.OperationMode);
        Assert.Null(session.FirmwareName);
        Assert.Equal(0, session.ProtocolLog.Count);
        Assert.False(session.Features.ProtocolLog);
        Assert.False(device.IsDisposed);
    }

    [Fact]
    public void Connect_AdminMode_LogsTheBytesFromTheFirstRequest()
    {
        var device = SimulatedDevice.Provisioned();

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey);
        using DeviceSession session = outcome.Session!;

        Assert.Equal(AccessMode.Admin, session.Mode);
        Assert.Equal(FirmwareNames.Application, session.FirmwareName);
        Assert.True(session.Features.ProtocolLog);
        Assert.Equal(26, session.ProtocolLog.Count);    // thirteen requests, each sent and received
        Assert.Equal("TX", session.ProtocolLog.Snapshot()[0].Direction);
        Assert.Equal("F0", session.ProtocolLog.Snapshot()[0].HexText);
    }

    [Fact]
    public void Connect_AdminMode_Bootloader_OffersTheUpdateOnly()
    {
        var device = SimulatedDevice.Bootloader();

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey);
        using DeviceSession session = outcome.Session!;

        Assert.Equal(DeviceState.Bootloader, session.State);
        Assert.Null(session.Info);
        Assert.Null(session.OperationMode);
        Assert.Equal([ConfigurationTab.Update], session.Features.ConfigurationTabs);
    }

    [Fact]
    public async Task Polling_FollowsTheOperationModeOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.User).Session!;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.OperationModeChanged += (_, _) => changed.TrySetResult();
        session.Start();

        device.OperationMode = OperationMode.Sequential;
        await changed.Task.WaitAsync(Wait);

        Assert.Equal(OperationMode.Sequential, session.OperationMode);
        Assert.False(session.IsLinkLost);
    }

    [Fact]
    public async Task Polling_InTheBootloader_WatchesTheLinkWithTheVersionRead()
    {
        var device = SimulatedDevice.Bootloader();
        using DeviceSession session =
            new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.Admin, device.MasterKey).Session!;
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.LinkLost += (_, _) => lost.TrySetResult();
        session.Start();

        await Task.Delay(60);
        Assert.False(session.IsLinkLost);       // the bootloader answers the version read
        Assert.DoesNotContain("GetOperationMode", device.Calls);

        device.Responding = false;
        await lost.Task.WaitAsync(Wait);
        Assert.True(session.IsLinkLost);
    }

    [Fact]
    public async Task LinkLoss_IsReportedOnceAndRequestsFailAtOnce()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.User).Session!;
        int raised = 0;
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.LinkLost += (_, _) =>
        {
            Interlocked.Increment(ref raised);
            lost.TrySetResult();
        };
        session.Start();

        device.Responding = false;
        await lost.Task.WaitAsync(Wait);
        await Task.Delay(50);

        Assert.Equal(1, raised);
        int calls = device.Calls.Count;
        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
        Assert.Equal(DeviceFailure.Link, ex.Failure);
        Assert.Equal(calls, device.Calls.Count);
    }

    [Fact]
    public async Task CloseAsync_AdminMode_LocksAndClosesTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        DeviceSession session = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey).Session!;
        Assert.True(device.Unlocked);

        await session.CloseAsync().WaitAsync(Wait);
        await session.CloseAsync().WaitAsync(Wait);

        Assert.False(device.Unlocked);
        Assert.Equal("Lock", device.Calls[^1]);
        Assert.Single(device.Calls, c => c == "Lock");
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public async Task CloseAsync_UserMode_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        DeviceSession session = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.User).Session!;
        int calls = device.Calls.Count;

        await session.CloseAsync().WaitAsync(Wait);

        Assert.Equal(calls, device.Calls.Count);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public async Task CloseAsync_AfterALinkLoss_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        DeviceSession session =
            new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.Admin, device.MasterKey).Session!;
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.LinkLost += (_, _) => lost.TrySetResult();
        session.Start();
        device.Responding = false;
        await lost.Task.WaitAsync(Wait);

        await session.CloseAsync().WaitAsync(Wait);

        Assert.DoesNotContain("Lock", device.Calls);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public void Dispose_ClosesTheDeviceWithoutSending()
    {
        var device = SimulatedDevice.Provisioned();
        DeviceSession session = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey).Session!;
        int calls = device.Calls.Count;

        session.Dispose();
        session.Dispose();

        Assert.Equal(calls, device.Calls.Count);
        Assert.True(device.IsDisposed);
    }

    // ---- what a connection offers (Plan section 6.1) ----

    [Fact]
    public void Features_UserMode()
    {
        SessionFeatures f = SessionFeatures.For(AccessMode.User, DeviceState.Application, SimulatedDevice.DefaultInfo);

        Assert.True(f.Continuous);
        Assert.True(f.TriggerOutput);
        Assert.True(f.DataSave);
        Assert.True(f.InternalTrigger);         // both modes (Plan D10 as changed 2026-12-02)
        Assert.False(f.TriggerOutputRetrigger); // Admin Mode only (Plan D33)
        Assert.False(f.TriggerOutputState);
        Assert.False(f.ProtocolLog);
        Assert.False(f.LanguageSwitch);
        Assert.False(f.NetworkStatusText);      // Admin Mode only (Plan D38)
        Assert.Equal([ConfigurationTab.Network], f.ConfigurationTabs);
    }

    [Fact]
    public void Features_AdminMode()
    {
        SessionFeatures f = SessionFeatures.For(AccessMode.Admin, DeviceState.Application, SimulatedDevice.DefaultInfo);

        Assert.True(f.Continuous);
        Assert.True(f.InternalTrigger);
        Assert.True(f.TriggerOutputRetrigger);
        Assert.True(f.TriggerOutputState);
        Assert.True(f.ProtocolLog);
        Assert.True(f.LanguageSwitch);
        Assert.True(f.NetworkStatusText);
        Assert.False(SessionFeatures.For(AccessMode.Admin, DeviceState.Bootloader, null).NetworkStatusText);
        Assert.Equal(
            [ConfigurationTab.Network, ConfigurationTab.Calibration, ConfigurationTab.Update, ConfigurationTab.Factory, ConfigurationTab.Psu, ConfigurationTab.System],
            f.ConfigurationTabs);
    }

    [Fact]
    public void Features_InternalTrigger_NeedsATriggerOutput()
    {
        DeviceInfo without = SimulatedDevice.DefaultInfo with { TriggerOutputs = 0 };

        Assert.False(SessionFeatures.For(AccessMode.User, DeviceState.Application, without).InternalTrigger);
        Assert.False(SessionFeatures.For(AccessMode.Admin, DeviceState.Application, without).InternalTrigger);
        Assert.False(SessionFeatures.For(AccessMode.Admin, DeviceState.Application, without).TriggerOutput);
        Assert.False(SessionFeatures.For(AccessMode.Admin, DeviceState.Application, without).TriggerOutputRetrigger);
        Assert.False(SessionFeatures.For(AccessMode.Admin, DeviceState.Application, without).TriggerOutputState);
        Assert.False(SessionFeatures.For(AccessMode.Admin, DeviceState.Bootloader, null).TriggerOutputState);
    }

    [Fact]
    public void Features_AreasFollowTheDeviceInformation()
    {
        SessionFeatures v0914 = SessionFeatures.For(AccessMode.User, DeviceState.Application, SimulatedDevice.DefaultInfo);
        SessionFeatures full = SessionFeatures.For(
            AccessMode.User, DeviceState.Application, SimulatedDevice.DefaultInfo with { TriggerInputs = 4, ModeMask = 0x07 });

        Assert.False(v0914.TriggerInput);
        Assert.False(v0914.Strobe);
        Assert.False(v0914.Sequential);
        Assert.True(full.TriggerInput);
        Assert.True(full.Strobe);
        Assert.True(full.Sequential);
    }

    [Fact]
    public void Features_Bootloader_OffersNoControl()
    {
        SessionFeatures f = SessionFeatures.For(AccessMode.Admin, DeviceState.Bootloader, null);

        Assert.False(f.Continuous);
        Assert.False(f.TriggerOutput);
        Assert.False(f.InternalTrigger);
        Assert.False(f.DataSave);
        Assert.True(f.ProtocolLog);
        Assert.Equal([ConfigurationTab.Update], f.ConfigurationTabs);
    }
}
