using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>Trigger Outputs and the internal trigger source: the values, the simulated device and the session
/// (Plan D30, D31, section 7.2; Instruction v00.02.01).</summary>
public class TriggerOutputTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly LinkSettings Link = new SerialLink("COM10");

    private static DeviceSession Connect(SimulatedDevice device, AccessMode mode = AccessMode.User) =>
        new SessionConnector(new FakeConnector(device))
            .Connect(Link, mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;

    private static TriggerOutputSettings Settings(int output = 0, bool on = true, int source = 0, int delay = 100, int pulse = 200, int burst = 3) =>
        new(output, on, source, RetriggerMode.Restart, delay, pulse, burst);

    // ---- values ----

    [Fact]
    public void BurstLength_IsBurstTimesDelayPlusPulse()
    {
        Assert.Equal(900, Settings(delay: 100, pulse: 200, burst: 3).BurstLength);
        Assert.Equal(65535L * (65535 + 65535), Settings(delay: 65535, pulse: 65535, burst: 65535).BurstLength);
    }

    [Theory]
    [InlineData(0, 0, 1, 1, true)]
    [InlineData(32, 65535, 65535, 65535, true)]
    [InlineData(33, 0, 1, 1, false)]
    [InlineData(-1, 0, 1, 1, false)]
    [InlineData(0, -1, 1, 1, false)]
    [InlineData(0, 65536, 1, 1, false)]
    [InlineData(0, 0, 0, 1, false)]         // a pulse of 0
    [InlineData(0, 0, 65536, 1, false)]
    [InlineData(0, 0, 1, 0, false)]         // a burst of 0
    [InlineData(0, 0, 1, 65536, false)]
    public void IsInRange_FollowsTheLimitsOfTheDevice(int source, int delay, int pulse, int burst, bool expected)
    {
        Assert.Equal(expected, Settings(source: source, delay: delay, pulse: pulse, burst: burst).IsInRange);
    }

    [Fact]
    public void IsInRange_RefusesAnUndefinedRetriggerMode()
    {
        Assert.False((Settings() with { Retrigger = (RetriggerMode)2 }).IsInRange);
    }

    [Theory]
    [InlineData(1000, 0, 9_999, 1, false)]      // 1 kHz = 10000 ticks: a burst of 9999 ticks ends before the next trigger
    [InlineData(1000, 0, 10_000, 1, true)]
    [InlineData(1000, 500, 500, 20, true)]
    [InlineData(1000, 500, 500, 9, false)]
    [InlineData(1, 0, 9_999, 1000, false)]      // 1 Hz = 10 000 000 ticks
    [InlineData(1, 0, 10_000, 1000, true)]
    [InlineData(100_000, 10, 10, 1, false)]     // the defaults of the firmware at the highest frequency: 20 of 100 ticks
    public void OutlastsPeriodOf_ComparesTheBurstWithTheTriggerPeriod(int hz, int delay, int pulse, int burst, bool expected)
    {
        TriggerOutputSettings settings = Settings(delay: delay, pulse: pulse, burst: burst);

        Assert.Equal(expected, settings.OutlastsPeriodOf(new InternalTriggerFrequency(hz, hz * 1000L)));
    }

    [Fact]
    public void OutlastsPeriodOf_UsesTheFrequencyTheTimerMakes()
    {
        // Set 1000 Hz, but the timer makes 999.5 Hz: the period is a little longer than 10000 ticks.
        var settings = new TriggerOutputSettings(0, true, 0, RetriggerMode.Restart, 0, 10_000, 1);

        Assert.True(settings.OutlastsPeriodOf(new InternalTriggerFrequency(1000, 1_000_000)));
        Assert.False(settings.OutlastsPeriodOf(new InternalTriggerFrequency(1000, 999_500)));
    }

    [Fact]
    public void InternalTriggerFrequency_TellsWhenTheTimerMakesAnotherFrequency()
    {
        Assert.False(new InternalTriggerFrequency(1000, 1_000_000).DiffersFromSet);
        Assert.True(new InternalTriggerFrequency(70_000, 69_991_251).DiffersFromSet);
        Assert.Equal(69_991.251, new InternalTriggerFrequency(70_000, 69_991_251).ActualHz, 3);
    }

    // ---- simulated device ----

    [Fact]
    public void Simulated_StartsWithTheDefaultsOfTheFirmware()
    {
        var device = SimulatedDevice.Provisioned();

        Assert.Equal(new TriggerOutputSettings(0, false, 0, RetriggerMode.Restart, 10, 10, 1), device.GetTriggerOutput(0));
        Assert.Equal(new TriggerOutputSettings(1, false, 0, RetriggerMode.Restart, 10, 10, 1), device.GetTriggerOutput(1));
        Assert.Equal(new InternalTriggerFrequency(1, 1000), device.GetInternalTriggerFrequency());
        Assert.Equal(TriggerOutputCounters.Zero(1), device.GetTriggerCounters(1));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void Simulated_AnOutputTheProtocolDoesNotHave_IsRejectedAsRange(int output)
    {
        var device = SimulatedDevice.Provisioned();

        Assert.True(Assert.Throws<DeviceException>(() => device.GetTriggerOutput(output)).IsRejected(RejectCode.Range));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutputOn(output, true)).IsRejected(RejectCode.Range));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetTriggerCounters(output)).IsRejected(RejectCode.Range));
        Assert.True(Assert.Throws<DeviceException>(() => device.ClearTriggerCounters(output)).IsRejected(RejectCode.Range));
    }

    [Fact]
    public void Simulated_Set_ChecksTheRangeBeforeTheSource()
    {
        var device = SimulatedDevice.Provisioned();

        // No trigger input on the device: every input source is unsupported (firmware v00.09.15).
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(source: 1))).IsRejected(RejectCode.Unsupported));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(source: 33))).IsRejected(RejectCode.Range));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(source: 1, pulse: 0))).IsRejected(RejectCode.Range));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(burst: 0))).IsRejected(RejectCode.Range));
        Assert.Empty(device.TriggerSets);
        Assert.Equal(SimulatedDevice.DefaultTriggerOutput(0), device.TriggerOutputs[0]);
    }

    [Fact]
    public void Simulated_ADeviceWithTriggerInputs_TakesThemAsSource()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerInputs = 4 };

        Assert.Equal(4, device.SetTriggerOutput(Settings(source: 4)).Source);
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(source: 5))).IsRejected(RejectCode.Unsupported));
    }

    [Fact]
    public void Simulated_EveryAcceptedSet_StopsARunningBurst()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings());
        device.PresetCounters(new TriggerOutputCounters(0, Fire: 5, Drop: 0, Restart: 0, Done: 4, Late: 0, Abort: 0, Busy: true));

        device.SetTriggerOutput(Settings());        // the same values again

        Assert.Equal(new TriggerOutputCounters(0, 5, 0, 0, 4, 0, Abort: 1, Busy: false), device.GetTriggerCounters(0));

        // A rejected set leaves the burst alone.
        device.PresetCounters(new TriggerOutputCounters(0, 6, 0, 0, 4, 0, 1, Busy: true));
        Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(pulse: 0)));
        Assert.True(device.GetTriggerCounters(0).Busy);

        // Switching off stops it too.
        Assert.False(device.SetTriggerOutputOn(0, false));
        Assert.Equal(2u, device.GetTriggerCounters(0).Abort);
        Assert.False(device.TriggerOutputs[0].On);
        Assert.Equal(200, device.TriggerOutputs[0].Pulse);     // the other settings stay
    }

    [Fact]
    public void Simulated_Clear_SetsTheNumbersToZeroAndLetsTheBurstRun()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(1, 9, 8, 7, 6, 5, 4, Busy: true));

        TriggerOutputCounters cleared = device.ClearTriggerCounters(1);

        Assert.Equal(TriggerOutputCounters.Zero(1) with { Busy = true }, cleared);
        Assert.Equal(cleared, device.GetTriggerCounters(1));
        Assert.Equal(TriggerOutputCounters.Zero(0), device.GetTriggerCounters(0));
    }

    [Theory]
    [InlineData(1, 1_000)]
    [InlineData(1000, 1_000_000)]
    [InlineData(100_000, 100_000_000)]
    [InlineData(70_000, 69_991_251)]        // 240 MHz / 3429
    [InlineData(999, 999_001)]              // 999000.999 mHz, rounded as the device answers it
    public void Simulated_Frequency_AnswersWhatTheTimerMakes(int hz, long actual)
    {
        var device = SimulatedDevice.Provisioned();

        Assert.Equal(new InternalTriggerFrequency(hz, actual), device.SetInternalTriggerFrequency(hz));
        Assert.Equal(new InternalTriggerFrequency(hz, actual), device.GetInternalTriggerFrequency());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    [InlineData(-5)]
    public void Simulated_Frequency_OutOfRange_IsRejected(int hz)
    {
        var device = SimulatedDevice.Provisioned();

        Assert.True(Assert.Throws<DeviceException>(() => device.SetInternalTriggerFrequency(hz)).IsRejected(RejectCode.Range));
        Assert.Equal(1, device.InternalTriggerHz);
    }

    [Fact]
    public void Simulated_Bootloader_KnowsNoTriggerCommand()
    {
        var device = SimulatedDevice.Bootloader();

        Assert.True(Assert.Throws<DeviceException>(() => device.GetTriggerOutput(0)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings())).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetTriggerOutputOn(0, true)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetTriggerCounters(0)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetInternalTriggerFrequency()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SetInternalTriggerFrequency(10)).IsRejected(RejectCode.UnknownCommand));
    }

    [Fact]
    public void Simulated_TriggerCommands_DoNotDependOnThePsuState()
    {
        var device = SimulatedDevice.Provisioned();
        device.VerifyRunning = true;
        device.Abnormal = PsuAbnormal.Bus;

        Assert.True(device.SetTriggerOutput(Settings()).On);
        Assert.Equal(50, device.SetInternalTriggerFrequency(50).Hz);
        Assert.Equal(OperationMode.Continuous, device.OperationMode);
    }

    // ---- session ----

    [Fact]
    public void Connect_ReadsTheTriggerOutputsAndTheFrequency()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 1, delay: 5, pulse: 6, burst: 7));
        device.InternalTriggerHz = 250;

        using DeviceSession session = Connect(device);

        Assert.Equal([SimulatedDevice.DefaultTriggerOutput(0), Settings(output: 1, delay: 5, pulse: 6, burst: 7)], session.TriggerOutputs);
        Assert.Equal(new InternalTriggerFrequency(250, 250_000), session.InternalTrigger);
    }

    [Fact]
    public void Connect_ADeviceWithoutTriggerOutput_IsNotAsked()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerOutputs = 0 };

        using DeviceSession session = Connect(device);

        Assert.Empty(session.TriggerOutputs);
        Assert.Null(session.InternalTrigger);
        Assert.DoesNotContain("GetTriggerOutput", device.Calls);
        Assert.DoesNotContain("GetInternalTriggerFrequency", device.Calls);
    }

    [Fact]
    public void Connect_ADeviceThatReportsMoreOutputsThanTheProtocolHas_ReadsTwo()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerOutputs = 5 };

        using DeviceSession session = Connect(device);

        Assert.Equal(2, session.TriggerOutputs.Count);
        Assert.Equal(2, device.Calls.Count(c => c == "GetTriggerOutput"));
    }

    [Fact]
    public void Connect_Bootloader_HasNoTriggerState()
    {
        var device = SimulatedDevice.Bootloader();

        using DeviceSession session = Connect(device, AccessMode.Admin);

        Assert.Empty(session.TriggerOutputs);
        Assert.Null(session.InternalTrigger);
        Assert.DoesNotContain("GetTriggerOutput", device.Calls);
    }

    [Theory]
    [InlineData("GetTriggerOutput")]
    [InlineData("GetInternalTriggerFrequency")]
    public void Connect_FailureOfATriggerRead_FailsTheConnection(string failing)
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == failing ? new DeviceException(DeviceFailure.Timeout, 0, "timeout") : null;

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey);

        Assert.Null(outcome.Session);
        Assert.Equal(ConnectStatus.Failed, outcome.Result!.Status);
        Assert.Equal(failing, outcome.Result.FailedStep);
        Assert.Equal("Lock", device.Calls[^1]);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public async Task SetTriggerOutput_KeepsWhatTheDeviceAnswered()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.TriggerOutputsChanged += (_, _) => raised++;

        TriggerOutputSettings applied = await session.SetTriggerOutputAsync(Settings(output: 1)).WaitAsync(Wait);

        Assert.Equal(Settings(output: 1), applied);
        Assert.Equal(Settings(output: 1), session.TriggerOutputs[1]);
        Assert.Equal(SimulatedDevice.DefaultTriggerOutput(0), session.TriggerOutputs[0]);
        Assert.Equal([Settings(output: 1)], device.TriggerSets);
        Assert.Equal(1, raised);

        // The session sends what it is asked to send: holding back an unchanged set is the caller's part (D31).
        await session.SetTriggerOutputAsync(Settings(output: 1)).WaitAsync(Wait);
        Assert.Equal(2, device.TriggerSets.Count);
        Assert.Equal(1, raised);
    }

    [Theory]
    [InlineData(0, 1, RejectCode.Range)]            // a pulse of 0
    [InlineData(1, 10, RejectCode.Unsupported)]     // a trigger input the device does not have
    public async Task SetTriggerOutput_Rejected_LeavesTheSettings(int source, int pulseOrZero, RejectCode code)
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.TriggerOutputsChanged += (_, _) => raised++;
        TriggerOutputSettings wanted = code == RejectCode.Range ? Settings(source: source, pulse: 0) : Settings(source: source, pulse: pulseOrZero);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetTriggerOutputAsync(wanted).WaitAsync(Wait));

        Assert.True(ex.IsRejected(code));
        Assert.Equal(SimulatedDevice.DefaultTriggerOutput(0), session.TriggerOutputs[0]);
        Assert.Equal(0, raised);
        Assert.False(session.IsLinkLost);
    }

    [Fact]
    public async Task ReadTriggerOutput_ReadsOneOutputAgain()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.TriggerOutputsChanged += (_, _) => raised++;
        device.PresetTrigger(Settings(output: 1, delay: 7, pulse: 8, burst: 9));
        device.PresetTrigger(Settings(output: 0, delay: 1, pulse: 2, burst: 3));
        int before = device.Calls.Count;

        TriggerOutputSettings read = await session.ReadTriggerOutputAsync(1).WaitAsync(Wait);

        Assert.Equal(Settings(output: 1, delay: 7, pulse: 8, burst: 9), read);
        Assert.Equal(read, session.TriggerOutputs[1]);
        Assert.Equal(SimulatedDevice.DefaultTriggerOutput(0), session.TriggerOutputs[0]);      // the other output is not asked
        Assert.Equal(["GetTriggerOutput"], device.Calls.Skip(before));
        Assert.Empty(device.TriggerSets);
        Assert.Equal(1, raised);

        await session.ReadTriggerOutputAsync(1).WaitAsync(Wait);
        Assert.Equal(1, raised);        // the same settings again are no change

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.ReadTriggerOutputAsync(2).WaitAsync(Wait));
        Assert.True(ex.IsRejected(RejectCode.Range));
    }

    [Fact]
    public async Task SetTriggerOutputOn_ChangesOnlyTheSwitch()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(on: false));
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.TriggerOutputsChanged += (_, _) => raised++;

        Assert.True(await session.SetTriggerOutputOnAsync(0, true).WaitAsync(Wait));

        Assert.Equal(Settings(on: true), session.TriggerOutputs[0]);
        Assert.Equal(1, raised);
        Assert.Empty(device.TriggerSets);       // 0xA4, not the set of all values

        Assert.False(await session.SetTriggerOutputOnAsync(0, false).WaitAsync(Wait));
        Assert.False(session.TriggerOutputs[0].On);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task SetInternalTriggerFrequency_KeepsTheSetAndTheActualFrequency()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = Connect(device);
        int raised = 0;
        session.InternalTriggerChanged += (_, _) => raised++;

        InternalTriggerFrequency applied = await session.SetInternalTriggerFrequencyAsync(70_000).WaitAsync(Wait);

        Assert.Equal(new InternalTriggerFrequency(70_000, 69_991_251), applied);
        Assert.Equal(applied, session.InternalTrigger);
        Assert.Equal(1, raised);

        await session.SetInternalTriggerFrequencyAsync(70_000).WaitAsync(Wait);
        Assert.Equal(1, raised);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.SetInternalTriggerFrequencyAsync(0).WaitAsync(Wait));
        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal(applied, session.InternalTrigger);
    }

    // ---- counters (Instruction v00.02.03): read where the Trigger State is shown, Admin Mode (Plan D33) ----

    [Fact]
    public async Task UserMode_ReadsNoCountersAtAll()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 0, on: true));
        device.PresetCounters(new TriggerOutputCounters(0, 9, 0, 0, 9, 0, 0, Busy: true));
        using DeviceSession session = new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.User).Session!;
        int raised = 0;
        session.TriggerCountersChanged += (_, _) => Interlocked.Increment(ref raised);
        session.Start();

        await session.SetTriggerOutputAsync(Settings(on: true, burst: 4)).WaitAsync(Wait);
        await session.SetTriggerOutputOnAsync(0, false).WaitAsync(Wait);
        await session.SetTriggerOutputOnAsync(0, true).WaitAsync(Wait);
        await Until(() => device.Calls.Count(c => c == "GetOperationMode") >= 6);

        Assert.False(session.Features.TriggerOutputState);
        Assert.Empty(session.TriggerCounters);
        Assert.DoesNotContain("GetTriggerCounters", device.Calls);
        Assert.Equal(0, Volatile.Read(ref raised));
        Assert.Equal(Settings(on: true, burst: 4), session.TriggerOutputs[0]);     // the settings are read and set as before
    }

    private static readonly SessionOptions Fast = new() { PollInterval = TimeSpan.FromMilliseconds(10) };

    private static async Task Until(Func<bool> reached)
    {
        DateTime end = DateTime.UtcNow + Wait;
        while (!reached())
        {
            Assert.True(DateTime.UtcNow < end, "The state was not reached in time.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public void Connect_ReadsTheCountersOfEveryOutput()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(1, 9, 8, 7, 6, 5, 4, Busy: true));

        using DeviceSession session = Connect(device, AccessMode.Admin);

        Assert.Equal([TriggerOutputCounters.Zero(0), new TriggerOutputCounters(1, 9, 8, 7, 6, 5, 4, true)], session.TriggerCounters);
        Assert.Equal(2, device.Calls.Count(c => c == "GetTriggerCounters"));
    }

    [Fact]
    public void Connect_FailureOfTheCounterRead_FailsTheConnection()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "GetTriggerCounters" ? new DeviceException(DeviceFailure.Timeout, 0, "timeout") : null;

        ConnectOutcome outcome = new SessionConnector(new FakeConnector(device)).Connect(Link, AccessMode.Admin, device.MasterKey);

        Assert.Null(outcome.Session);
        Assert.Equal("GetTriggerCounters", outcome.Result!.FailedStep);
    }

    [Fact]
    public async Task Polling_ReadsTheCountersOfTheOutputsThatAreOn()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 1, on: true));
        using DeviceSession session = new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.Admin, device.MasterKey).Session!;
        int raised = 0;
        session.TriggerCountersChanged += (_, _) => Interlocked.Increment(ref raised);
        int before = device.Calls.Count;
        session.Start();

        device.PresetCounters(new TriggerOutputCounters(0, 99, 0, 0, 99, 0, 0, false));        // OUT 1 is off
        device.PresetCounters(new TriggerOutputCounters(1, 12, 0, 0, 11, 0, 0, true));
        await Until(() => session.TriggerCounters[1].Fire == 12);
        await Until(() => device.Calls.Skip(before).Count(c => c == "GetOutputState") >= 5);

        Assert.Equal(TriggerOutputCounters.Zero(0), session.TriggerCounters[0]);                // not read while it is off
        Assert.Equal(1, Volatile.Read(ref raised));                                            // the same counters again are no change

        // One counter read for every status read: OUT 2 only.
        IReadOnlyList<string> calls = [.. device.Calls.Skip(before)];
        int statusReads = calls.Count(c => c == "GetOperationMode");
        Assert.InRange(calls.Count(c => c == "GetTriggerCounters"), statusReads - 1, statusReads);
    }

    [Fact]
    public async Task Polling_WithEveryOutputOff_ReadsNoCounters()
    {
        var device = SimulatedDevice.Provisioned();
        using DeviceSession session = new SessionConnector(new FakeConnector(device), Fast).Connect(Link, AccessMode.Admin, device.MasterKey).Session!;
        int before = device.Calls.Count;
        session.Start();

        await Until(() => device.Calls.Skip(before).Count(c => c == "GetOperationMode") >= 5);

        Assert.DoesNotContain("GetTriggerCounters", device.Calls.Skip(before));
    }

    [Fact]
    public async Task ASet_ReadsTheCountersOfItsOutputRightAway()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(on: true));
        device.PresetCounters(new TriggerOutputCounters(0, 5, 0, 0, 4, 0, 0, Busy: true));
        using DeviceSession session = Connect(device, AccessMode.Admin);
        int raised = 0;
        session.TriggerCountersChanged += (_, _) => raised++;

        await session.SetTriggerOutputAsync(Settings(on: true, burst: 9)).WaitAsync(Wait);

        Assert.Equal(new TriggerOutputCounters(0, 5, 0, 0, 4, 0, Abort: 1, Busy: false), session.TriggerCounters[0]);
        Assert.Equal(1, raised);

        // A failed counter read does not fail the set.
        device.Fault = method => method == "GetTriggerCounters" ? new DeviceException(DeviceFailure.Rejected, 0xA9, "nak", null, RejectCode.Fail) : null;
        Assert.False(await session.SetTriggerOutputOnAsync(0, false).WaitAsync(Wait));
        Assert.False(session.TriggerOutputs[0].On);
    }

    [Fact]
    public async Task ClearTriggerCounters_KeepsWhatTheDeviceReadAfterTheClear()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(1, 9, 8, 7, 6, 5, 4, Busy: true));
        using DeviceSession session = Connect(device, AccessMode.Admin);
        int raised = 0;
        session.TriggerCountersChanged += (_, _) => raised++;

        TriggerOutputCounters cleared = await session.ClearTriggerCountersAsync(1).WaitAsync(Wait);

        Assert.Equal(TriggerOutputCounters.Zero(1) with { Busy = true }, cleared);
        Assert.Equal(cleared, session.TriggerCounters[1]);
        Assert.Equal(1, raised);

        await session.ClearTriggerCountersAsync(1).WaitAsync(Wait);
        Assert.Equal(1, raised);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => session.ClearTriggerCountersAsync(2).WaitAsync(Wait));
        Assert.True(ex.IsRejected(RejectCode.Range));
    }

    [Fact]
    public async Task TriggerRequests_DoNotChangeTheOperationMode()
    {
        var device = SimulatedDevice.Provisioned();
        device.OperationMode = OperationMode.Strobe;
        using DeviceSession session = Connect(device);
        int before = device.Calls.Count;

        await session.SetTriggerOutputAsync(Settings()).WaitAsync(Wait);
        await session.SetInternalTriggerFrequencyAsync(10).WaitAsync(Wait);

        Assert.Equal(OperationMode.Strobe, device.OperationMode);
        Assert.Equal(["SetTriggerOutput", "SetInternalTriggerFrequency"], device.Calls.Skip(before));   // User Mode: no status read, no counters
    }
}
