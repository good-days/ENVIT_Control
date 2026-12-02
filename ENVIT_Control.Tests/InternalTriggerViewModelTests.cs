using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Internal trigger of the Trigger header (Plan D10, D31; Instruction v00.02.04).</summary>
[Collection(ScreenCollection.Name)]
public sealed class InternalTriggerViewModelTests : IDisposable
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

    private InternalTriggerViewModel Create(SimulatedDevice device, out DeviceSession session)
    {
        session = new SessionConnector(new FakeConnector(device)).Connect(new SerialLink("COM10"), AccessMode.User).Session!;
        var viewModel = new InternalTriggerViewModel(session, action => action(), (level, text) =>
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

    private MainViewModel Main(SimulatedDevice device, AccessMode mode)
    {
        DeviceSession session = new SessionConnector(new FakeConnector(device))
            .Connect(new SerialLink("COM10"), mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;
        var viewModel = new MainViewModel(session, new FakeDialogs(), action => action());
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

    private static Task Apply(InternalTriggerViewModel vm) => vm.ApplyCommand.ExecuteAsync(null).WaitAsync(Wait);

    [Fact]
    public void Start_ShowsTheFrequencyOfTheDeviceAndWhatTheTimerMakes()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 70_000;

        InternalTriggerViewModel vm = Create(device, out _);

        Assert.Equal("70000", vm.FrequencyText);
        Assert.Equal("actual 69991.251 Hz", vm.ActualText);
        Assert.Equal(EditState.Same, vm.State);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Empty(Messages());
    }

    [Theory]
    [InlineData("1", "actual 1 Hz")]
    [InlineData("1000", "actual 1000 Hz")]
    [InlineData("100000", "actual 100000 Hz")]
    [InlineData("3", "actual 3 Hz")]
    public void ActualText_LeavesOutDecimalsThatAreZero(string hz, string expected)
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = int.Parse(hz, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, Create(device, out _).ActualText);
    }

    [Theory]
    [InlineData("2", EditState.Edited)]
    [InlineData("100000", EditState.Edited)]
    [InlineData("1", EditState.Same)]
    [InlineData(" 1 ", EditState.Same)]
    [InlineData("0", EditState.Invalid)]
    [InlineData("100001", EditState.Invalid)]
    [InlineData("", EditState.Invalid)]
    [InlineData("1.5", EditState.Invalid)]
    [InlineData("-5", EditState.Invalid)]
    [InlineData("1k", EditState.Invalid)]
    public void Frequency_IsOneTo100000Hz(string text, EditState expected)
    {
        var device = SimulatedDevice.Provisioned();
        InternalTriggerViewModel vm = Create(device, out _);
        int calls = device.Calls.Count;

        vm.FrequencyText = text;

        Assert.Equal(expected, vm.State);
        Assert.Equal(expected == EditState.Edited, vm.ApplyCommand.CanExecute(null));
        Assert.Equal(calls, device.Calls.Count);        // typing sends nothing (Plan D31)
    }

    [Fact]
    public async Task Apply_SendsTheFrequencyAndShowsWhatTheDeviceAnswered()
    {
        var device = SimulatedDevice.Provisioned();
        InternalTriggerViewModel vm = Create(device, out DeviceSession session);
        int calls = device.Calls.Count;

        vm.FrequencyText = "70000";
        await Apply(vm);

        Assert.Equal(70_000, device.InternalTriggerHz);
        Assert.Equal(["SetInternalTriggerFrequency"], device.Calls.Skip(calls));
        Assert.Equal(new InternalTriggerFrequency(70_000, 69_991_251), vm.Applied);
        Assert.Equal(vm.Applied, session.InternalTrigger);
        Assert.Equal("actual 69991.251 Hz", vm.ActualText);
        Assert.Equal(EditState.Same, vm.State);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.False(vm.IsBusy);
        Assert.Equal(["Internal Trigger: 70000 Hz (actual 69991.251 Hz)."], Messages());
        Assert.Equal(MessageLevel.Info, _log[0].Level);
    }

    [Fact]
    public async Task Apply_WithoutAChangeOrWithAValueThatIsNotValid_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 50;
        InternalTriggerViewModel vm = Create(device, out _);
        int calls = device.Calls.Count;

        await Apply(vm);
        vm.FrequencyText = "050";
        await Apply(vm);
        vm.FrequencyText = "0";
        await Apply(vm);

        Assert.Equal(calls, device.Calls.Count);
        Assert.Empty(Messages());
    }

    [Fact]
    public async Task Apply_Rejected_KeepsTheTextAndWritesTheCause()
    {
        var device = SimulatedDevice.Provisioned();
        InternalTriggerViewModel vm = Create(device, out DeviceSession session);
        device.Fault = method => method == "SetInternalTriggerFrequency"
            ? new DeviceException(DeviceFailure.Rejected, 0xA8, "nak", null, RejectCode.Range) : null;

        vm.FrequencyText = "500";
        await Apply(vm);

        Assert.Equal("500", vm.FrequencyText);
        Assert.Equal(EditState.Edited, vm.State);
        Assert.Equal(new InternalTriggerFrequency(1, 1000), vm.Applied);
        Assert.Equal(vm.Applied, session.InternalTrigger);
        Assert.Equal("actual 1 Hz", vm.ActualText);
        Assert.Equal(["Internal Trigger: the frequency was not accepted (value or channel out of range)."], Messages());
        Assert.Equal(MessageLevel.Warning, _log[0].Level);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task DeviceChange_ShowsTheNewFrequencyAndKeepsWhatTheUserIsTyping()
    {
        var device = SimulatedDevice.Provisioned();
        InternalTriggerViewModel vm = Create(device, out DeviceSession session);

        await session.SetInternalTriggerFrequencyAsync(250).WaitAsync(Wait);
        Assert.Equal(("250", EditState.Same), (vm.FrequencyText, vm.State));
        Assert.Equal("actual 250 Hz", vm.ActualText);

        vm.FrequencyText = "9";
        await session.SetInternalTriggerFrequencyAsync(300).WaitAsync(Wait);
        Assert.Equal(("9", EditState.Edited), (vm.FrequencyText, vm.State));
        Assert.Equal("actual 300 Hz", vm.ActualText);
        Assert.Equal(2, Messages().Length);
    }

    [Fact]
    public void Language_ChangesTheActualText()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 70_000;
        InternalTriggerViewModel vm = Create(device, out _);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Loc.Instance.SetLanguage(Loc.Korean);

        Assert.Equal("실제 69991.251 Hz", vm.ActualText);
        Assert.Contains(nameof(InternalTriggerViewModel.ActualText), changed);
    }

    // ---- Main Window ----

    [Theory]
    [InlineData(AccessMode.User)]
    [InlineData(AccessMode.Admin)]
    public void MainViewModel_HasTheInternalTriggerInBothModes(AccessMode mode)
    {
        MainViewModel vm = Main(SimulatedDevice.Provisioned(), mode);

        Assert.True(vm.Features.InternalTrigger);
        Assert.Equal("1", vm.InternalTrigger!.FrequencyText);
    }

    [Fact]
    public void MainViewModel_WithoutTriggerOutputOrInTheBootloader_HasNone()
    {
        var without = SimulatedDevice.Provisioned();
        without.Info = without.Info with { TriggerOutputs = 0 };

        MainViewModel none = Main(without, AccessMode.Admin);
        MainViewModel bootloader = Main(SimulatedDevice.Bootloader(), AccessMode.Admin);

        Assert.False(none.Features.InternalTrigger);
        Assert.Null(none.InternalTrigger);
        Assert.False(bootloader.Features.InternalTrigger);
        Assert.Null(bootloader.InternalTrigger);
    }

    [Fact]
    public async Task MainViewModel_ANewFrequency_IsWrittenBeforeWhatFollowsForTheTriggerOutputs()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(new TriggerOutputSettings(0, true, 0, RetriggerMode.Restart, Delay: 1000, Pulse: 1000, Burst: 5));    // 1000 us
        MainViewModel vm = Main(device, AccessMode.User);
        int before = vm.Messages.Count;
        Assert.False(vm.TriggerOutput!.Outputs[0].HasNotice);

        vm.InternalTrigger!.FrequencyText = "2000";         // a trigger every 500 us
        await Apply(vm.InternalTrigger);

        Assert.Equal(
            [
                "Internal Trigger: 2000 Hz (actual 2000 Hz).",
                "OUT 1: A burst takes 1000.0 µs and the internal trigger comes every 500.0 µs: the burst starts again before it ends and never completes.",
            ],
            vm.Messages.Skip(before).Select(m => m.Text));
        Assert.True(vm.TriggerOutput.Outputs[0].HasNotice);
    }
}
