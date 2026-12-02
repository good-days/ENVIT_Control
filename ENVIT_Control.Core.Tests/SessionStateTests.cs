using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>Brightness, on / off, PSU state and save through the session (Plan D20, D25, D28, section 5.3;
/// Instruction v00.01.01).</summary>
public class SessionStateTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly LinkSettings Link = new SerialLink("COM10");
    private static readonly SessionOptions Fast = new() { PollInterval = TimeSpan.FromMilliseconds(10) };

    private static DeviceSession Connect(SimulatedDevice device, AccessMode mode = AccessMode.User, SessionOptions? options = null) =>
        new SessionConnector(new FakeConnector(device), options)
            .Connect(Link, mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;

    // ---- what the session starts with ----

    [Fact]
    public void Connect_ReadsBrightnessOutputsAndPsuState()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(1, 512);
        device.Preset(3, 1023);
        device.OutputsRequested = 0b0010;
        device.LostChannels = 0b1000;

        using DeviceSession session = Connect(device);

        Assert.Equal([0, 512, 0, 1023], session.Brightness);
        Assert.Equal(new OutputMask(0b0010, 0b0010), session.Status!.Outputs);
        Assert.Equal(0u, session.Status.Output.Warning);
        Assert.Equal(OperationMode.Continuous, session.Status.Mode);
        Assert.True(session.Status.Psu.IsLost(3));
        Assert.True(session.Status.Psu.IsUsable(0));
        Assert.Equal(PsuAbnormal.None, session.Status.Psu.Abnormal);
        Assert.Equal(
            ["GetVersion", "IsUnlocked", "GetDeviceInfo", "GetOperationMode", "GetBrightnessAll", "GetOutputState", "GetPsuState",
             "GetTriggerOutput", "GetTriggerOutput", "GetInternalTriggerFrequency", "GetTriggerCounters", "GetTriggerCounters"],
            device.Calls);
    }

    [Fact]
    public void Connect_Bootloader_HasNoStatus()
    {
        var device = SimulatedDevice.Bootloader();

        using DeviceSession session = Connect(device, AccessMode.Admin);

        Assert.Null(session.Status);
        Assert.Empty(session.Brightness);
        Assert.DoesNotContain("GetBrightnessAll", device.Calls);
    }

    [Theory]
    [InlineData("GetBrightnessAll")]
    [InlineData("GetOutputState")]
    [InlineData("GetPsuState")]
    public void Connect_FailureOfTheFirstRead_FailsTheConnection(string failing)
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == failing ? new DeviceException(DeviceFailure.Timeout, 0, "timeout") : null;

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey);

        Assert.Null(outcome.Session);
        Assert.Equal(ConnectStatus.Failed, outcome.Result!.Status);
        Assert.Equal(failing, outcome.Result.FailedStep);
        Assert.Equal("Lock", device.Calls[^1]);     // Admin Mode: the area is closed before the link is given up
        Assert.True(device.IsDisposed);
    }

    // ---- brightness ----

    [Fact]
    public async Task SetBrightness_KeepsTheValueTheDeviceAnswered()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.BrightnessChanged += (_, _) => raised++;

        int applied = await session.SetBrightnessAsync(2, 700).WaitAsync(Wait);

        Assert.Equal(700, applied);
        Assert.Equal([0, 0, 700, 0], session.Brightness);
        Assert.Equal([0, 0, 700, 0], device.Brightness);
        Assert.Equal(1, raised);

        await session.SetBrightnessAsync(2, 700).WaitAsync(Wait);
        Assert.Equal(1, raised);        // the same value again is no change
    }

    [Theory]
    [InlineData(2, 1024)]
    [InlineData(2, -1)]
    [InlineData(4, 100)]
    [InlineData(-1, 100)]
    public async Task SetBrightness_OutOfRange_IsRejectedAndChangesNothing(int channel, int value)
    {
        var device = SimulatedDevice.Provisioned();
        device.OperationMode = OperationMode.Sequential;
        using DeviceSession session = Connect(device);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetBrightnessAsync(channel, value).WaitAsync(Wait));

        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal([0, 0, 0, 0], session.Brightness);
        Assert.Equal(OperationMode.Sequential, device.OperationMode);       // a range rejection leaves the mode
    }

    [Fact]
    public async Task SetBrightness_EntersTheContinuousModeAndTellsAtOnce()
    {
        var device = SimulatedDevice.Provisioned();
        device.OperationMode = OperationMode.Sequential;
        using DeviceSession session = Connect(device);
        int modeChanged = 0;
        session.OperationModeChanged += (_, _) => modeChanged++;

        await session.SetBrightnessAsync(0, 10).WaitAsync(Wait);

        // Without the periodic read running: the state is read right after the set command.
        Assert.Equal(OperationMode.Continuous, session.OperationMode);
        Assert.Equal(1, modeChanged);
    }

    [Fact]
    public async Task SetBrightness_WhileTheDeviceIsAbnormal_IsRejectedAsState()
    {
        var device = SimulatedDevice.Provisioned();
        device.Abnormal = PsuAbnormal.EmergencyStop;
        using DeviceSession session = Connect(device);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetBrightnessAsync(0, 10).WaitAsync(Wait));

        Assert.True(ex.IsRejected(RejectCode.State));
        Assert.Equal(PsuAbnormal.EmergencyStop, session.Status!.Psu.Abnormal);
    }

    [Fact]
    public async Task SetBrightnessAll_SetsEveryUsableChannelOrNothing()
    {
        var device = SimulatedDevice.Provisioned();
        device.LostChannels = 0b0100;
        using DeviceSession session = Connect(device);

        IReadOnlyList<int> applied = await session.SetBrightnessAllAsync(300).WaitAsync(Wait);

        Assert.Equal([300, 300, 0, 300], applied);
        Assert.Equal([300, 300, 0, 300], session.Brightness);

        device.UsableChannels = 0;
        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetBrightnessAllAsync(500).WaitAsync(Wait));
        Assert.True(ex.IsRejected(RejectCode.State));
        Assert.Equal([300, 300, 0, 300], session.Brightness);
    }

    // ---- on / off ----

    [Fact]
    public async Task SetOutput_ShowsRequestAndActualState()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(1, 100);
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.StatusChanged += (_, _) => raised++;

        OutputSwitch on = await session.SetOutputAsync(1, true).WaitAsync(Wait);

        Assert.Equal(new OutputSwitch(1, true, true), on);
        Assert.True(session.Status!.Outputs.IsRequested(1));
        Assert.True(session.Status.Outputs.IsOn(1));
        Assert.False(session.Status.Outputs.IsRequested(0));
        Assert.Equal(1, raised);

        OutputSwitch off = await session.SetOutputAsync(1, false).WaitAsync(Wait);
        Assert.Equal(new OutputSwitch(1, false, false), off);
        Assert.Equal(OutputMask.None, session.Status.Outputs);
    }

    [Fact]
    public async Task SetOutput_DarkChannel_StaysOffWhileRequestedOn()
    {
        // Firmware v00.09.15: brightness 0 keeps the request and switches the output off (Plan D25).
        var device = SimulatedDevice.Provisioned();
        device.SwitchesOffDarkChannels = true;
        using DeviceSession session = Connect(device);

        OutputSwitch state = await session.SetOutputAsync(0, true).WaitAsync(Wait);
        Assert.Equal(new OutputSwitch(0, true, false), state);

        await session.SetBrightnessAsync(0, 200).WaitAsync(Wait);
        Assert.True(session.Status!.Outputs.IsOn(0));       // read back right after the brightness

        await session.SetBrightnessAsync(0, 0).WaitAsync(Wait);
        Assert.True(session.Status.Outputs.IsRequested(0));
        Assert.False(session.Status.Outputs.IsOn(0));
    }

    [Fact]
    public async Task SetOutput_OnAChannelThatCannotSwitchOn_IsRejectedAndOffIsStillAccepted()
    {
        var device = SimulatedDevice.Provisioned();
        device.OutputsRequested = 0b0001;
        device.LostChannels = 0b0001;
        using DeviceSession session = Connect(device);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetOutputAsync(0, true).WaitAsync(Wait));
        Assert.True(ex.IsRejected(RejectCode.State));

        OutputSwitch off = await session.SetOutputAsync(0, false).WaitAsync(Wait);
        Assert.False(off.Requested);
        Assert.False(session.Status!.Outputs.IsRequested(0));
    }

    // ---- periodic read ----

    [Fact]
    public async Task Polling_BringsWhatChangedOnTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, options: Fast);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StatusChanged += (_, _) =>
        {
            if (session.Status!.Psu.IsLost(2))
            {
                changed.TrySetResult();
            }
        };
        session.Start();

        device.LostChannels = 0b0100;       // a module stops answering
        await changed.Task.WaitAsync(Wait);

        Assert.True(session.Status!.Psu.IsLost(2));
        Assert.False(session.IsLinkLost);
    }

    [Fact]
    public async Task Polling_OnADeadLink_SendsOneRequestPerPeriod()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device, options: Fast);
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.LinkLost += (_, _) => lost.TrySetResult();
        await session.RunAsync(_ => { }).WaitAsync(Wait);
        device.Responding = false;
        int before = device.Calls.Count;
        session.Start();

        await lost.Task.WaitAsync(Wait);
        await Task.Delay(40);

        // Three periods, and each stopped at its first request.
        Assert.Equal(["GetOutputState", "GetOutputState", "GetOutputState"], device.Calls.Skip(before));
    }

    // ---- save ----

    [Fact]
    public async Task SaveUserData_SavesOnce()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device);

        await session.SaveUserDataAsync().WaitAsync(Wait);

        Assert.Equal(1, device.SaveCount);
        Assert.Equal("SaveUserData", device.Calls[^1]);
    }

    [Fact]
    public async Task SaveUserData_ThatFails_IsRejectedAsFail()
    {
        var device = SimulatedDevice.Provisioned();
        device.SaveFails = true;
        using DeviceSession session = Connect(device);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SaveUserDataAsync().WaitAsync(Wait));

        Assert.True(ex.IsRejected(RejectCode.Fail));
        Assert.Equal(0, device.SaveCount);
    }

    // ---- models ----

    [Fact]
    public void OutputMask_With_ReplacesOneChannel()
    {
        var mask = new OutputMask(0b0101, 0b0001);

        Assert.Equal(new OutputMask(0b0111, 0b0011), mask.With(new OutputSwitch(1, true, true)));
        Assert.Equal(new OutputMask(0b0100, 0b0000), mask.With(new OutputSwitch(0, false, false)));
        Assert.Equal(new OutputMask(0x80000005, 0b0001), mask.With(new OutputSwitch(31, true, false)));
        Assert.False(mask.IsOn(32));
        Assert.Throws<ArgumentOutOfRangeException>(() => mask.With(new OutputSwitch(32, true, true)));
    }

    [Fact]
    public void SimulatedDevice_Bootloader_KnowsNoneOfTheStateCommands()
    {
        var device = SimulatedDevice.Bootloader();

        Assert.True(Assert.Throws<DeviceException>(() => device.GetBrightnessAll()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetBrightness(0, 1)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetOutput(0, true)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetOutputMask()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetPsuState()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SaveUserData()).IsRejected(RejectCode.UnknownCommand));
    }
}
