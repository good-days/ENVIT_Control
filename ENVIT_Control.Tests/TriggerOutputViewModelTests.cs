using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Trigger Output area (Plan section 7.2, D30, D31; Instruction v00.02.02).</summary>
[Collection(ScreenCollection.Name)]
public sealed class TriggerOutputViewModelTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly List<IDisposable> _cleanup = [];
    private readonly List<(MessageLevel Level, string Text)> _log = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
        {
            item.Dispose();
        }

        Loc.Instance.SetLanguage(Loc.English);
    }

    private TriggerOutputViewModel Create(SimulatedDevice device, out DeviceSession session, AccessMode mode = AccessMode.User)
    {
        session = new SessionConnector(new FakeConnector(device))
            .Connect(new SerialLink("COM10"), mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;
        var viewModel = new TriggerOutputViewModel(session, action => action(), (level, text) =>
        {
            lock (_log)
            {
                _log.Add((level, text));
            }
        });
        _cleanup.Add(viewModel);
        _cleanup.Add(session);
        return viewModel;
    }

    private string[] Messages()
    {
        lock (_log)
        {
            return [.. _log.Select(m => m.Text)];
        }
    }

    private static TriggerOutputSettings Settings(
        int output = 0, bool on = false, int source = 0, RetriggerMode retrigger = RetriggerMode.Restart, int delay = 10, int pulse = 10, int burst = 1) =>
        new(output, on, source, retrigger, delay, pulse, burst);

    private static Task Apply(TriggerOutputChannelViewModel output) => output.ApplyCommand.ExecuteAsync(null).WaitAsync(Wait);

    private static Task Toggle(TriggerOutputChannelViewModel output) => output.ToggleOutputCommand.ExecuteAsync(null).WaitAsync(Wait);

    // ---- what the area starts with ----

    [Fact]
    public void Start_ShowsOneColumnPerOutputWithTheSettingsOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 1, on: true, retrigger: RetriggerMode.Ignore, delay: 255, pulse: 65535, burst: 100));

        TriggerOutputViewModel vm = Create(device, out _);

        Assert.Equal(["OUT 1", "OUT 2"], vm.Outputs.Select(o => o.Label));
        Assert.Equal([false, true], vm.Outputs.Select(o => o.IsRequested));
        Assert.Equal(("1.0", "1.0", "1"), (vm.Outputs[0].DelayText, vm.Outputs[0].PulseText, vm.Outputs[0].BurstText));
        Assert.Equal(("25.5", "6553.5", "100"), (vm.Outputs[1].DelayText, vm.Outputs[1].PulseText, vm.Outputs[1].BurstText));
        Assert.Equal(("Internal", "Restart"), (vm.Outputs[0].Source.Label, vm.Outputs[0].Retrigger.Label));
        Assert.Equal("Ignore", vm.Outputs[1].Retrigger.Label);
        Assert.All(vm.Outputs, o =>
        {
            Assert.False(o.HasEdits);
            Assert.False(o.ApplyCommand.CanExecute(null));
            Assert.False(o.RevertCommand.CanExecute(null));
            Assert.True(o.ToggleOutputCommand.CanExecute(null));
            Assert.False(o.HasNotice);
        });
        Assert.Empty(Messages());
    }

    [Fact]
    public void Sources_AreInternalAndTheTriggerInputsOfTheDevice()
    {
        // Firmware v00.09.15: no trigger input.
        TriggerOutputViewModel none = Create(SimulatedDevice.Provisioned(), out _);
        Assert.Equal(["Internal"], none.Outputs[0].Sources.Select(s => s.Label));
        Assert.Equal(["Restart", "Ignore"], none.Outputs[0].Retriggers.Select(r => r.Label));

        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerInputs = 3 };
        device.PresetTrigger(Settings(output: 1, source: 2));
        TriggerOutputViewModel some = Create(device, out _);
        Assert.Equal(["Internal", "IN 1", "IN 2", "IN 3"], some.Outputs[0].Sources.Select(s => s.Label));
        Assert.Equal("IN 2", some.Outputs[1].Source.Label);
        Assert.Same(some.Outputs[0].Sources, some.Outputs[1].Sources);
    }

    [Fact]
    public void Sources_ASourceTheDeviceUsesAlready_IsListed()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 0, source: 5));       // saved before, the inputs are gone

        TriggerOutputViewModel vm = Create(device, out _);

        Assert.Equal(["Internal", "IN 5"], vm.Outputs[0].Sources.Select(s => s.Label));
        Assert.Equal("IN 5", vm.Outputs[0].Source.Label);
        Assert.False(vm.Outputs[0].HasEdits);
    }

    // ---- editing: nothing is sent before Apply (Plan D31) ----

    [Fact]
    public void Edit_MarksTheSettingAndSendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        int calls = device.Calls.Count;

        output.DelayText = "25.5";
        output.Retrigger = output.Retriggers[1];

        Assert.Equal(EditState.Edited, output.DelayState);
        Assert.Equal(EditState.Edited, output.RetriggerState);
        Assert.Equal(EditState.Same, output.PulseState);
        Assert.Equal(EditState.Same, output.BurstState);
        Assert.Equal(EditState.Same, output.SourceState);
        Assert.True(output.HasEdits);
        Assert.True(output.ApplyCommand.CanExecute(null));
        Assert.True(output.RevertCommand.CanExecute(null));
        Assert.False(vm.Outputs[1].HasEdits);
        Assert.Equal(calls, device.Calls.Count);
        Assert.Equal(Settings(), output.Applied);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1.")]
    [InlineData("1.0")]
    [InlineData(" 1.0 ")]
    [InlineData("01.0")]
    public void Edit_TheSameValueWrittenAnotherWay_IsNoEdit(string text)
    {
        TriggerOutputViewModel vm = Create(SimulatedDevice.Provisioned(), out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];

        output.DelayText = text;
        output.PulseText = text;

        Assert.Equal(EditState.Same, output.DelayState);
        Assert.Equal(EditState.Same, output.PulseState);
        Assert.False(output.HasEdits);
        Assert.False(output.ApplyCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("0", EditState.Edited)]
    [InlineData("0.0", EditState.Edited)]
    [InlineData("1000", EditState.Edited)]          // 1 ms: the largest value the program sets (Plan D32)
    [InlineData("1000.0", EditState.Edited)]
    [InlineData("1000.1", EditState.Invalid)]
    [InlineData("6553.5", EditState.Invalid)]       // the device would take it; the program does not send it
    [InlineData("6553.6", EditState.Invalid)]
    [InlineData("1.25", EditState.Invalid)]         // the device counts in 0.1 us
    [InlineData("", EditState.Invalid)]
    [InlineData(".", EditState.Invalid)]
    [InlineData("1.2.3", EditState.Invalid)]
    [InlineData("-1", EditState.Invalid)]
    [InlineData("1e2", EditState.Invalid)]
    [InlineData("1,5", EditState.Invalid)]
    public void Delay_IsZeroToOneMillisecondWithOneDecimal(string text, EditState expected)
    {
        TriggerOutputViewModel vm = Create(SimulatedDevice.Provisioned(), out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];

        output.DelayText = text;

        Assert.Equal(expected, output.DelayState);
        Assert.True(output.HasEdits);
        Assert.Equal(expected == EditState.Edited, output.ApplyCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("0.1", EditState.Edited)]
    [InlineData("1000", EditState.Edited)]          // 1 ms (Plan D32)
    [InlineData("1000.1", EditState.Invalid)]
    [InlineData("6553.5", EditState.Invalid)]
    [InlineData("0", EditState.Invalid)]            // a pulse of 0 is rejected by the device
    [InlineData("0.0", EditState.Invalid)]
    [InlineData("6553.6", EditState.Invalid)]
    public void Pulse_IsOneTickToOneMillisecond(string text, EditState expected)
    {
        TriggerOutputViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.Outputs[0].PulseText = text;

        Assert.Equal(expected, vm.Outputs[0].PulseState);
    }

    [Theory]
    [InlineData("2", EditState.Edited)]
    [InlineData("65535", EditState.Edited)]
    [InlineData("0", EditState.Invalid)]
    [InlineData("65536", EditState.Invalid)]
    [InlineData("1.5", EditState.Invalid)]
    [InlineData("", EditState.Invalid)]
    public void Burst_IsOneTo65535(string text, EditState expected)
    {
        TriggerOutputViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.Outputs[0].BurstText = text;

        Assert.Equal(expected, vm.Outputs[0].BurstState);
    }

    // ---- Apply ----

    [Fact]
    public async Task Apply_SendsEverySettingInOneRequest()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 1, on: true));
        TriggerOutputViewModel vm = Create(device, out DeviceSession session, AccessMode.Admin);
        TriggerOutputChannelViewModel output = vm.Outputs[1];
        int calls = device.Calls.Count;

        output.DelayText = "25.5";
        output.PulseText = "100";
        output.BurstText = "7";
        output.Retrigger = output.Retriggers[1];
        await Apply(output);

        var wanted = new TriggerOutputSettings(1, true, 0, RetriggerMode.Ignore, 255, 1000, 7);
        Assert.Equal([wanted], device.TriggerSets);                                // one request, the output stays on
        Assert.Equal(["SetTriggerOutput", "GetTriggerCounters"], device.Calls.Skip(calls));     // then the counters of that output
        Assert.Equal(wanted, output.Applied);
        Assert.Equal(wanted, session.TriggerOutputs[1]);
        Assert.Equal(("25.5", "100.0", "7"), (output.DelayText, output.PulseText, output.BurstText));
        Assert.False(output.HasEdits);
        Assert.False(output.ApplyCommand.CanExecute(null));
        Assert.False(output.IsBusy);
        Assert.Equal(["OUT 2: the settings were applied."], Messages());
        Assert.Equal(SimulatedDevice.DefaultTriggerOutput(0), vm.Outputs[0].Applied);
    }

    [Fact]
    public async Task Apply_WithoutAChange_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];

        await Apply(output);                    // nothing edited
        output.DelayText = "2";
        output.DelayText = "1";                 // typed back
        await Apply(output);

        Assert.Empty(device.TriggerSets);       // a set would stop a running burst (Plan D31)
        Assert.Empty(Messages());
    }

    [Fact]
    public async Task Apply_WithAValueThatIsNotValid_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];

        output.DelayText = "50";
        output.BurstText = "0";
        await Apply(output);

        Assert.False(output.ApplyCommand.CanExecute(null));
        Assert.Empty(device.TriggerSets);
        Assert.Equal(EditState.Edited, output.DelayState);
        Assert.Equal(EditState.Invalid, output.BurstState);
    }

    [Fact]
    public async Task Apply_Rejected_KeepsTheEditsAndWritesTheCause()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerInputs = 2 };
        TriggerOutputViewModel vm = Create(device, out DeviceSession session);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        device.Info = device.Info with { TriggerInputs = 0 };       // the device stops taking the inputs

        output.Source = output.Sources[2];
        output.PulseText = "3";
        await Apply(output);

        Assert.Equal(EditState.Edited, output.SourceState);
        Assert.Equal("3", output.PulseText);
        Assert.True(output.ApplyCommand.CanExecute(null));
        Assert.Equal(Settings(), output.Applied);
        Assert.Equal(Settings(), session.TriggerOutputs[0]);
        Assert.Equal(["OUT 1: the settings were not accepted (not supported by the device)."], Messages());
        Assert.Equal(MessageLevel.Warning, _log[0].Level);
        Assert.False(output.IsBusy);
    }

    [Fact]
    public void Revert_PutsTheValuesOfTheDeviceBackAndSendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        int calls = device.Calls.Count;
        output.DelayText = "abc";
        output.PulseText = "9";
        output.BurstText = "20";
        output.Retrigger = output.Retriggers[1];

        output.RevertCommand.Execute(null);

        Assert.Equal(("1.0", "1.0", "1"), (output.DelayText, output.PulseText, output.BurstText));
        Assert.Equal("Restart", output.Retrigger.Label);
        Assert.False(output.HasEdits);
        Assert.False(output.RevertCommand.CanExecute(null));
        Assert.Equal(calls, device.Calls.Count);
    }

    // ---- Read: the present settings of the device (Plan D33, Instruction v00.02.06) ----

    private static Task Read(TriggerOutputChannelViewModel output) => output.ReadCommand.ExecuteAsync(null).WaitAsync(Wait);

    [Fact]
    public async Task Read_AsksTheDeviceAndShowsWhatItAnswers()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out DeviceSession session);
        TriggerOutputChannelViewModel output = vm.Outputs[1];
        Assert.True(output.ReadCommand.CanExecute(null));       // always, also with nothing edited

        // The device was changed from elsewhere after the connection.
        device.PresetTrigger(Settings(output: 1, on: true, delay: 70, pulse: 80, burst: 5));
        int calls = device.Calls.Count;
        await Read(output);

        Assert.Equal(["GetTriggerOutput"], device.Calls.Skip(calls));          // one request; User Mode reads no counters
        Assert.Equal(Settings(output: 1, on: true, delay: 70, pulse: 80, burst: 5), output.Applied);
        Assert.Equal(output.Applied, session.TriggerOutputs[1]);
        Assert.True(output.IsRequested);
        Assert.Equal(("7.0", "8.0", "5"), (output.DelayText, output.PulseText, output.BurstText));
        Assert.False(output.HasEdits);
        Assert.False(output.IsBusy);
        Assert.Empty(device.TriggerSets);                                      // nothing was set
        Assert.Equal(["OUT 2: the settings were read from the device."], Messages());
        Assert.Equal(SimulatedDevice.DefaultTriggerOutput(0), vm.Outputs[0].Applied);
    }

    [Fact]
    public async Task Read_ReplacesWhatWaitsForApply()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        output.DelayText = "abc";
        output.PulseText = "9";
        output.BurstText = "20";

        await Read(output);

        Assert.Equal(("1.0", "1.0", "1"), (output.DelayText, output.PulseText, output.BurstText));
        Assert.False(output.HasEdits);
        Assert.False(output.ApplyCommand.CanExecute(null));
        Assert.False(output.RevertCommand.CanExecute(null));
        Assert.Empty(device.TriggerSets);
    }

    [Fact]
    public async Task Read_Failed_KeepsTheScreenAndWritesTheCause()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        output.PulseText = "9";
        device.Fault = method => method == "GetTriggerOutput" ? new DeviceException(DeviceFailure.Timeout, 0xA3, "timeout") : null;

        await Read(output);

        Assert.Equal(("9", EditState.Edited), (output.PulseText, output.PulseState));      // the edit stays
        Assert.Equal(Settings(), output.Applied);
        Assert.Equal(["OUT 1: the settings could not be read (no answer from the device)."], Messages());
        Assert.Equal(MessageLevel.Warning, _log[0].Level);
        Assert.False(output.IsBusy);
    }

    [Fact]
    public async Task Read_AdminMode_ReadsTheCountersToo()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _, AccessMode.Admin);
        TriggerOutputChannelViewModel output = vm.Outputs[0];       // off: its counters are not polled
        device.PresetCounters(new TriggerOutputCounters(0, 12, 0, 0, 12, 0, 0, Busy: false));
        int calls = device.Calls.Count;

        await Read(output);

        Assert.Equal(["GetTriggerOutput", "GetTriggerCounters"], device.Calls.Skip(calls));
        Assert.Equal(12u, output.Counters.Fire);
    }

    [Fact]
    public async Task Read_TellsWhatTheSettingsOfTheDeviceLeadTo()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 1000;
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        device.PresetTrigger(Settings(on: true, delay: 1000, pulse: 1000, burst: 5));      // 1000 us at 1 kHz, set from elsewhere

        await Read(output);

        Assert.True(output.HasNotice);
        Assert.Equal(2, Messages().Length);
        Assert.Equal("OUT 1: the settings were read from the device.", Messages()[0]);
        Assert.StartsWith("OUT 1: A burst takes 1000.0 µs", Messages()[1]);
    }

    [Fact]
    public async Task Revert_AfterARead_GoesBackToWhatWasRead()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        device.PresetTrigger(Settings(delay: 300, pulse: 400, burst: 2));
        await Read(output);
        int calls = device.Calls.Count;

        output.DelayText = "5";
        output.RevertCommand.Execute(null);

        Assert.Equal(("30.0", "40.0", "2"), (output.DelayText, output.PulseText, output.BurstText));
        Assert.Equal(calls, device.Calls.Count);        // Revert asks nothing
    }

    // ---- On button: at once ----

    [Fact]
    public async Task OnButton_SwitchesAtOnceAndLeavesTheEdits()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out DeviceSession session);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        int calls = device.Calls.Count;
        output.DelayText = "50";

        await Toggle(output);

        Assert.True(output.IsRequested);
        Assert.True(device.TriggerOutputs[0].On);
        Assert.True(session.TriggerOutputs[0].On);
        Assert.Equal(["SetTriggerOutputOn"], device.Calls.Skip(calls));         // User Mode: no counters (Plan D33)
        Assert.Equal(10, device.TriggerOutputs[0].Delay);          // the edit was not sent
        Assert.Equal(("50", EditState.Edited), (output.DelayText, output.DelayState));

        // Apply keeps the output on.
        await Apply(output);
        Assert.Equal([Settings(on: true, delay: 500)], device.TriggerSets);

        await Toggle(output);
        Assert.False(output.IsRequested);
        Assert.False(device.TriggerOutputs[0].On);
        Assert.Equal(500, device.TriggerOutputs[0].Delay);
    }

    [Theory]
    [InlineData(false, "OUT 2: the output could not be switched on (no answer from the device).")]
    [InlineData(true, "OUT 2: the output could not be switched off (no answer from the device).")]
    public async Task OnButton_Failed_KeepsTheStateOfTheDeviceAndWritesTheCause(bool on, string message)
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 1, on: on));
        TriggerOutputViewModel vm = Create(device, out _);
        device.Fault = method => method == "SetTriggerOutputOn" ? new DeviceException(DeviceFailure.Timeout, 0xA4, "timeout") : null;

        await Toggle(vm.Outputs[1]);

        Assert.Equal(on, vm.Outputs[1].IsRequested);
        Assert.Equal([message], Messages());
        Assert.False(vm.Outputs[1].IsBusy);
    }

    // ---- values that change on the device ----

    [Fact]
    public async Task DeviceChange_ShowsTheNewValuesAndKeepsWhatTheUserIsEditing()
    {
        var device = SimulatedDevice.Provisioned();
        TriggerOutputViewModel vm = Create(device, out DeviceSession session);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        output.BurstText = "9";

        await session.SetTriggerOutputAsync(Settings(on: true, delay: 70, pulse: 80, burst: 5)).WaitAsync(Wait);

        Assert.True(output.IsRequested);
        Assert.Equal(("7.0", "8.0"), (output.DelayText, output.PulseText));
        Assert.Equal(("9", EditState.Edited), (output.BurstText, output.BurstState));      // 9 against the new 5
        Assert.Equal(5, output.Applied.Burst);
    }

    // ---- a burst that does not fit the trigger period ----

    [Fact]
    public async Task Notice_ABurstThatOutlastsTheTriggerPeriod_IsMarkedAndToldOnce()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 1000;                // a trigger every 1000 us
        device.PresetTrigger(Settings(on: true));
        TriggerOutputViewModel vm = Create(device, out DeviceSession session);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        Assert.False(output.HasNotice);

        output.DelayText = "100";
        output.PulseText = "100";
        output.BurstText = "5";                         // 5 x 200 us = 1000 us
        await Apply(output);

        const string restart = "A burst takes 1000.0 µs and the internal trigger comes every 1000.0 µs: the burst starts again before it ends and never completes.";
        Assert.Equal(restart, output.Notice);
        Assert.Equal(["OUT 1: the settings were applied.", "OUT 1: " + restart], Messages());
        Assert.Equal(MessageLevel.Warning, _log[1].Level);

        // With Ignore the triggers are dropped instead; the line is not written again while the mark stays.
        output.Retrigger = output.Retriggers[1];
        await Apply(output);
        Assert.EndsWith("triggers are dropped while the burst runs.", output.Notice);
        Assert.Equal(3, Messages().Length);

        // A slower trigger gives the burst room.
        await session.SetInternalTriggerFrequencyAsync(500).WaitAsync(Wait);
        Assert.False(output.HasNotice);

        // A faster one takes it away again: told again.
        await session.SetInternalTriggerFrequencyAsync(2000).WaitAsync(Wait);
        Assert.True(output.HasNotice);
        Assert.Contains("every 500.0 µs", output.Notice);
        Assert.Equal(4, Messages().Length);
    }

    [Fact]
    public void Notice_AnOutputThatIsOffOrUsesATriggerInput_HasNone()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerInputs = 1 };
        device.InternalTriggerHz = 100_000;
        device.PresetTrigger(Settings(output: 0, on: false, delay: 1000, pulse: 1000, burst: 100));
        device.PresetTrigger(Settings(output: 1, on: true, source: 1, delay: 1000, pulse: 1000, burst: 100));

        TriggerOutputViewModel vm = Create(device, out _);

        Assert.All(vm.Outputs, o => Assert.False(o.HasNotice));
        Assert.Empty(Messages());
    }

    [Fact]
    public void Notice_AtConnection_IsToldOnce()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 100_000;             // every 10 us
        device.PresetTrigger(Settings(output: 1, on: true, delay: 50, pulse: 50, burst: 2));

        TriggerOutputViewModel vm = Create(device, out _);

        Assert.True(vm.Outputs[1].HasNotice);
        Assert.StartsWith("OUT 2: A burst takes 20.0 µs and the internal trigger comes every 10.0 µs", Assert.Single(Messages()));
    }

    // ---- what a mode shows (Plan D33) and the limit of 1 ms (Plan D32); Instruction v00.02.05 ----

    [Theory]
    [InlineData(AccessMode.User, false)]
    [InlineData(AccessMode.Admin, true)]
    public void Mode_RetriggerAndTriggerStateBelongToAdminMode(AccessMode mode, bool shown)
    {
        TriggerOutputViewModel vm = Create(SimulatedDevice.Provisioned(), out _, mode);

        Assert.Equal(shown, vm.ShowsRetrigger);
        Assert.Equal(shown, vm.ShowsState);
        Assert.All(vm.Outputs, o => Assert.Equal((shown, shown), (o.ShowsRetrigger, o.ShowsState)));
    }

    [Fact]
    public async Task UserMode_ApplyKeepsTheRetriggerPolicyOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(retrigger: RetriggerMode.Ignore));
        device.PresetCounters(new TriggerOutputCounters(0, 3, 0, 0, 2, Late: 4, 0, Busy: true));
        TriggerOutputViewModel vm = Create(device, out DeviceSession session);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        int calls = device.Calls.Count;

        output.PulseText = "20";
        await Apply(output);

        Assert.Equal([Settings(retrigger: RetriggerMode.Ignore, pulse: 200)], device.TriggerSets);
        Assert.Equal(["SetTriggerOutput"], device.Calls.Skip(calls));          // no counters in User Mode
        Assert.Empty(session.TriggerCounters);
        Assert.Equal(TriggerOutputCounters.Zero(0), output.Counters);
        Assert.False(output.HasLate);
        Assert.Equal(["OUT 1: the settings were applied."], Messages());        // nothing about the Late counter
    }

    [Fact]
    public async Task Limit_AValueOfTheDeviceAboveOneMillisecond_IsShownAndDoesNotBlockApply()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(delay: 20_000, pulse: 65_535));       // 2 ms and 6.5535 ms, set by another program
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];

        Assert.Equal(("2000.0", "6553.5"), (output.DelayText, output.PulseText));
        Assert.Equal((EditState.Same, EditState.Same), (output.DelayState, output.PulseState));
        Assert.False(output.HasEdits);

        // Another setting can be applied; the large values go back to the device as they are.
        output.BurstText = "3";
        Assert.True(output.ApplyCommand.CanExecute(null));
        await Apply(output);
        Assert.Equal([Settings(delay: 20_000, pulse: 65_535, burst: 3)], device.TriggerSets);

        // A new value has to be within 1 ms; the old large one cannot be typed back in after that.
        output.DelayText = "1500";
        Assert.Equal(EditState.Invalid, output.DelayState);
        Assert.False(output.ApplyCommand.CanExecute(null));
        output.DelayText = "1000";
        Assert.Equal(EditState.Edited, output.DelayState);
        await Apply(output);
        Assert.Equal(10_000, device.TriggerOutputs[0].Delay);
        output.DelayText = "2000";
        Assert.Equal(EditState.Invalid, output.DelayState);
    }

    // ---- counters (Instruction v00.02.03): Admin Mode ----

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
    public void Counters_StartWithWhatTheDeviceAnswered()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(1, Fire: 9, Drop: 1, Restart: 2, Done: 6, Late: 0, Abort: 1, Busy: true));

        TriggerOutputViewModel vm = Create(device, out _, AccessMode.Admin);

        Assert.Equal(TriggerOutputCounters.Zero(0), vm.Outputs[0].Counters);
        Assert.Equal(new TriggerOutputCounters(1, 9, 1, 2, 6, 0, 1, true), vm.Outputs[1].Counters);
        Assert.All(vm.Outputs, o => Assert.False(o.HasLate));
        Assert.All(vm.Outputs, o => Assert.True(o.ClearCountersCommand.CanExecute(null)));
        Assert.Empty(Messages());
    }

    [Fact]
    public async Task Counters_OfAnOutputThatIsOn_FollowTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(output: 1, on: true));
        var session = new SessionConnector(new FakeConnector(device), Fast).Connect(new SerialLink("COM10"), AccessMode.Admin, device.MasterKey).Session!;
        var vm = new TriggerOutputViewModel(session, action => action(), (_, _) => { });
        _cleanup.Add(vm);
        _cleanup.Add(session);
        session.Start();

        device.PresetCounters(new TriggerOutputCounters(1, 40, 0, 0, 39, 0, 0, true));
        device.PresetCounters(new TriggerOutputCounters(0, 7, 0, 0, 7, 0, 0, false));      // OUT 1 is off: not read
        await Until(() => vm.Outputs[1].Counters.Fire == 40);

        Assert.True(vm.Outputs[1].Counters.Busy);
        Assert.Equal(TriggerOutputCounters.Zero(0), vm.Outputs[0].Counters);
        Assert.Contains("GetTriggerCounters", device.Calls);
    }

    [Fact]
    public async Task Counters_AfterASet_ShowTheBurstTheSetStopped()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(on: true));
        device.PresetCounters(new TriggerOutputCounters(0, 5, 0, 0, 4, 0, 0, Busy: true));
        TriggerOutputViewModel vm = Create(device, out _, AccessMode.Admin);
        TriggerOutputChannelViewModel output = vm.Outputs[0];

        output.BurstText = "2";
        await Apply(output);

        // Not polled here: the read right after the set brings the counters.
        Assert.Equal(new TriggerOutputCounters(0, 5, 0, 0, 4, 0, Abort: 1, Busy: false), output.Counters);

        // Switching off: read once more, the last value of an output that is off.
        device.PresetCounters(new TriggerOutputCounters(0, 6, 0, 0, 4, 0, 1, Busy: true));
        await Toggle(output);
        Assert.Equal(new TriggerOutputCounters(0, 6, 0, 0, 4, 0, Abort: 2, Busy: false), output.Counters);
    }

    [Fact]
    public async Task Clear_SetsTheCountersOfThatOutputToZero()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(0, 9, 8, 7, 6, 0, 4, Busy: true));
        device.PresetCounters(new TriggerOutputCounters(1, 3, 0, 0, 3, 0, 0, Busy: false));
        TriggerOutputViewModel vm = Create(device, out DeviceSession session, AccessMode.Admin);
        int calls = device.Calls.Count;
        vm.Outputs[0].DelayText = "50";

        await vm.Outputs[0].ClearCountersCommand.ExecuteAsync(null).WaitAsync(Wait);

        Assert.Equal(TriggerOutputCounters.Zero(0) with { Busy = true }, vm.Outputs[0].Counters);      // the burst goes on
        Assert.Equal(3u, vm.Outputs[1].Counters.Fire);
        Assert.Equal(vm.Outputs[0].Counters, session.TriggerCounters[0]);
        Assert.Equal(["ClearTriggerCounters"], device.Calls.Skip(calls));
        Assert.Equal(EditState.Edited, vm.Outputs[0].DelayState);       // the edits stay
        Assert.Empty(device.TriggerSets);
        Assert.Empty(Messages());
    }

    [Fact]
    public async Task Clear_Failed_KeepsTheCountersAndWritesTheCause()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(0, 9, 0, 0, 9, 0, 0, Busy: false));
        TriggerOutputViewModel vm = Create(device, out _, AccessMode.Admin);
        device.Fault = method => method == "ClearTriggerCounters" ? new DeviceException(DeviceFailure.Timeout, 0xA9, "timeout") : null;

        await vm.Outputs[0].ClearCountersCommand.ExecuteAsync(null).WaitAsync(Wait);

        Assert.Equal(9u, vm.Outputs[0].Counters.Fire);
        Assert.Equal(["OUT 1: the counters could not be cleared (no answer from the device)."], Messages());
        Assert.False(vm.Outputs[0].IsBusy);
    }

    [Fact]
    public async Task Late_IsMarkedAndToldWhenItLeavesZero()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(Settings(on: true));
        TriggerOutputViewModel vm = Create(device, out DeviceSession session, AccessMode.Admin);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        Assert.False(output.HasLate);

        device.PresetCounters(new TriggerOutputCounters(0, 10, 0, 0, 10, Late: 1, 0, false));
        await session.SetTriggerOutputOnAsync(0, true).WaitAsync(Wait);         // brings the counters
        await Until(() => output.HasLate);

        const string line = "OUT 1: the device reports late timer handling (Late 1). The pulses may be off their time.";
        Assert.Equal([line], Messages());
        Assert.Equal(MessageLevel.Warning, _log[0].Level);

        // More of it is not told again; after a clear it is.
        device.PresetCounters(new TriggerOutputCounters(0, 20, 0, 0, 20, Late: 5, 0, false));
        await session.SetTriggerOutputOnAsync(0, true).WaitAsync(Wait);
        await Until(() => output.Counters.Late == 5);
        Assert.Single(Messages());

        await output.ClearCountersCommand.ExecuteAsync(null).WaitAsync(Wait);
        Assert.False(output.HasLate);
        device.PresetCounters(new TriggerOutputCounters(0, 1, 0, 0, 1, Late: 1, 0, false));
        await session.SetTriggerOutputOnAsync(0, true).WaitAsync(Wait);
        await Until(() => output.HasLate);
        Assert.Equal(2, Messages().Length);
    }

    [Fact]
    public void Late_AtConnection_IsToldOnce()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetCounters(new TriggerOutputCounters(1, 10, 0, 0, 10, Late: 3, 0, false));

        TriggerOutputViewModel vm = Create(device, out _, AccessMode.Admin);

        Assert.True(vm.Outputs[1].HasLate);
        Assert.Equal(["OUT 2: the device reports late timer handling (Late 3). The pulses may be off their time."], Messages());
    }

    // ---- language ----

    [Fact]
    public void Language_ChangesTheChoicesAndTheNotice()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = device.Info with { TriggerInputs = 1 };
        device.InternalTriggerHz = 100_000;
        device.PresetTrigger(Settings(on: true, delay: 50, pulse: 50, burst: 2));
        TriggerOutputViewModel vm = Create(device, out _);
        TriggerOutputChannelViewModel output = vm.Outputs[0];
        var changed = new List<string?>();
        output.Retriggers[0].PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Loc.Instance.SetLanguage(Loc.Korean);

        Assert.Equal(["다시 시작", "무시"], output.Retriggers.Select(r => r.Label));
        Assert.Equal(["Internal", "IN 1"], output.Sources.Select(s => s.Label));
        Assert.Contains("Label", changed);
        Assert.StartsWith("Burst 하나가 20.0 µs인데", output.Notice);
        Assert.Single(Messages());              // the line in the log stays as it was written
    }

    // ---- Main Window ----

    [Fact]
    public void MainViewModel_HasTheAreaForAnApplicationWithTriggerOutputs()
    {
        var withOutputs = SimulatedDevice.Provisioned();
        var without = SimulatedDevice.Provisioned();
        without.Info = without.Info with { TriggerOutputs = 0 };
        var bootloader = SimulatedDevice.Bootloader();

        Assert.Equal(2, Main(withOutputs, AccessMode.User).TriggerOutput!.Outputs.Count);
        Assert.Null(Main(without, AccessMode.User).TriggerOutput);
        Assert.Null(Main(bootloader, AccessMode.Admin).TriggerOutput);
    }

    private MainViewModel Main(SimulatedDevice device, AccessMode mode)
    {
        DeviceSession session = new SessionConnector(new FakeConnector(device))
            .Connect(new SerialLink("COM10"), mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;
        var viewModel = new MainViewModel(session, new FakeDialogs(), action => action());
        _cleanup.Add(viewModel);
        _cleanup.Add(session);
        return viewModel;
    }
}
