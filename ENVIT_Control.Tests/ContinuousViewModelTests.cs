using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Continuous area (Plan section 7.2, D20, D25 to D27; Instruction v00.01.02).</summary>
[Collection(ScreenCollection.Name)]
public sealed class ContinuousViewModelTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly SessionOptions Fast = new() { PollInterval = TimeSpan.FromMilliseconds(10) };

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

    private ContinuousViewModel Create(SimulatedDevice device, out DeviceSession session, SessionOptions? options = null)
    {
        session = new SessionConnector(new FakeConnector(device), options).Connect(new SerialLink("COM10"), AccessMode.User).Session!;
        var viewModel = new ContinuousViewModel(session, action => action(), (level, text) =>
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

    // ---- what the area starts with ----

    [Fact]
    public void Start_ShowsOneRowPerLedChannelWithTheValuesOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(1, 512);
        device.OutputsRequested = 0b0010;

        ContinuousViewModel vm = Create(device, out _);

        Assert.Equal(["CH 1", "CH 2", "CH 3", "CH 4"], vm.Channels.Select(c => c.Label));
        Assert.Equal([0, 512, 0, 0], vm.Channels.Select(c => c.Brightness));
        Assert.Equal("512", vm.Channels[1].BrightnessText);
        Assert.Equal([false, true, false, false], vm.Channels.Select(c => c.IsRequested));
        Assert.Equal([false, true, false, false], vm.Channels.Select(c => c.IsOn));
        Assert.Equal(1023, vm.Maximum);
        Assert.All(vm.Channels, c => Assert.Equal(1023, c.Maximum));
    }

    // ---- brightness of one channel ----

    [Fact]
    public async Task Slider_SendsTheValueAndShowsWhatTheDeviceUses()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out _);

        vm.Channels[2].Brightness = 700;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal([(2, 700)], device.BrightnessRequests);
        Assert.Equal(700, vm.Channels[2].Brightness);
        Assert.Equal("700", vm.Channels[2].BrightnessText);
        Assert.Empty(Messages());
    }

    [Fact]
    public async Task Slider_WhileARequestIsOnItsWay_SendsOnlyTheNewestValue()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out _);
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        device.Fault = method =>
        {
            if (method == "SetBrightness" && !release.IsSet)
            {
                entered.Set();
                release.Wait(Wait);     // the device is slow with the first value
            }

            return null;
        };

        vm.Channels[0].Brightness = 100;
        Assert.True(entered.Wait(Wait));
        for (int value = 200; value <= 900; value += 100)
        {
            vm.Channels[0].Brightness = value;      // the slider keeps moving
        }

        release.Set();
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal([(0, 100), (0, 900)], device.BrightnessRequests);
        Assert.Equal(900, vm.Channels[0].Brightness);
        Assert.Equal([900, 0, 0, 0], device.Brightness);
    }

    [Fact]
    public async Task Slider_ClampsToTheRangeOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out _);

        vm.Channels[0].Brightness = 5000;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal([(0, 1023)], device.BrightnessRequests);
        Assert.Equal(1023, vm.Channels[0].Brightness);
    }

    [Fact]
    public async Task Brightness_Rejected_GoesBackToTheValueOfTheDeviceAndTellsWhy()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(0, 300);
        ContinuousViewModel vm = Create(device, out _);
        device.Abnormal = PsuAbnormal.EmergencyStop;

        vm.Channels[0].Brightness = 800;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal(300, vm.Channels[0].Brightness);
        Assert.Equal("300", vm.Channels[0].BrightnessText);
        Assert.Equal(
            ["CH 1: the brightness was not accepted (not possible in the present state of the device)."], Messages());
    }

    [Theory]
    [InlineData("512", 512)]
    [InlineData(" 7 ", 7)]
    [InlineData("0", 0)]
    [InlineData("1023", 1023)]
    public async Task NumberBox_SendsAValidNumber(string text, int expected)
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(3, 5);
        ContinuousViewModel vm = Create(device, out _);

        vm.Channels[3].BrightnessText = text;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal(expected, vm.Channels[3].Brightness);
        Assert.Equal(expected, device.Brightness[3]);
        Assert.Equal(expected.ToString(), vm.Channels[3].BrightnessText);
    }

    [Theory]
    [InlineData("1024")]
    [InlineData("")]
    [InlineData("12a")]
    [InlineData("-5")]
    [InlineData("999999")]
    public async Task NumberBox_WithSomethingElse_GoesBackAndSendsNothing(string text)
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(1, 40);
        ContinuousViewModel vm = Create(device, out _);

        vm.Channels[1].BrightnessText = text;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Empty(device.BrightnessRequests);
        Assert.Equal("40", vm.Channels[1].BrightnessText);
        Assert.Equal(["CH 2: enter a brightness of 0 to 1023."], Messages());
    }

    // ---- on / off of one channel ----

    [Fact]
    public async Task OnButton_SwitchesAndShowsRequestAndLamp()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(1, 100);
        ContinuousViewModel vm = Create(device, out _);

        await vm.Channels[1].ToggleOutputCommand.ExecuteAsync(null);
        Assert.True(vm.Channels[1].IsRequested);
        Assert.True(vm.Channels[1].IsOn);
        Assert.Equal(0b0010u, device.OutputsRequested);

        await vm.Channels[1].ToggleOutputCommand.ExecuteAsync(null);
        Assert.False(vm.Channels[1].IsRequested);
        Assert.False(vm.Channels[1].IsOn);
        Assert.Equal(0u, device.OutputsRequested);
    }

    [Fact]
    public async Task OnButton_DarkChannel_IsRequestedWithTheLampOff()
    {
        // Firmware v00.09.15 (Plan D25): not an error, and no message.
        var device = SimulatedDevice.Provisioned();
        device.SwitchesOffDarkChannels = true;
        ContinuousViewModel vm = Create(device, out _);

        await vm.Channels[0].ToggleOutputCommand.ExecuteAsync(null);
        Assert.True(vm.Channels[0].IsRequested);
        Assert.False(vm.Channels[0].IsOn);
        Assert.Empty(Messages());

        vm.Channels[0].Brightness = 250;
        await vm.WhenIdle.WaitAsync(Wait);
        Assert.True(vm.Channels[0].IsOn);       // the state is read right after the brightness
    }

    [Fact]
    public async Task OnButton_Rejected_StaysOffAndTellsWhy()
    {
        var device = SimulatedDevice.Provisioned();
        device.LostChannels = 0b0100;
        ContinuousViewModel vm = Create(device, out _);

        await vm.Channels[2].ToggleOutputCommand.ExecuteAsync(null);

        Assert.False(vm.Channels[2].IsRequested);
        Assert.Equal(
            ["CH 3: the output could not be switched on (not possible in the present state of the device)."], Messages());
    }

    [Fact]
    public async Task Lamp_FollowsTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out DeviceSession session, Fast);
        await vm.Channels[0].ToggleOutputCommand.ExecuteAsync(null);
        Assert.True(vm.Channels[0].IsOn);
        session.Start();

        device.LostChannels = 0b0001;       // the module stops answering: the device switches the output off

        await WaitFor(() => !vm.Channels[0].IsOn);
        Assert.True(vm.Channels[0].IsRequested);
    }

    // ---- all channels ----

    [Fact]
    public async Task AllBrightness_SetsEveryChannelWithOneRequest()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out _);

        vm.AllBrightness = 300;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal([(-1, 300)], device.BrightnessRequests);
        Assert.Equal([300, 300, 300, 300], vm.Channels.Select(c => c.Brightness));
        Assert.Equal("300", vm.AllBrightnessText);
    }

    [Fact]
    public async Task AllBrightness_Rejected_LeavesTheChannelsAndTellsWhy()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(0, 10);
        ContinuousViewModel vm = Create(device, out _);
        device.UsableChannels = 0;

        vm.AllBrightnessText = "600";
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.Equal([10, 0, 0, 0], vm.Channels.Select(c => c.Brightness));
        Assert.Equal(["All: the brightness was not accepted (not possible in the present state of the device)."], Messages());
    }

    [Fact]
    public async Task AllOn_SwitchesEveryChannelAndNamesTheOnesThatCouldNot()
    {
        var device = SimulatedDevice.Provisioned();
        device.LostChannels = 0b1010;
        ContinuousViewModel vm = Create(device, out _);

        await vm.AllOnCommand.ExecuteAsync(null);

        Assert.Equal([true, false, true, false], vm.Channels.Select(c => c.IsRequested));
        Assert.Equal(0b0101u, device.OutputsRequested);
        Assert.Equal(["All On: not switched on: CH 2, CH 4."], Messages());
        Assert.False(vm.IsSwitchingAll);
        Assert.True(vm.AllOnCommand.CanExecute(null));
    }

    [Fact]
    public async Task AllOff_SwitchesEveryChannelOff()
    {
        var device = SimulatedDevice.Provisioned();
        device.OutputsRequested = 0b1111;
        ContinuousViewModel vm = Create(device, out _);

        await vm.AllOffCommand.ExecuteAsync(null);

        Assert.Equal(0u, device.OutputsRequested);
        Assert.All(vm.Channels, c => Assert.False(c.IsRequested));
        Assert.Empty(Messages());
    }

    // ---- other ----

    [Fact]
    public async Task LostLink_WritesNoMessageOfItsOwn()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out DeviceSession session, new SessionOptions { LinkLossThreshold = 1 });
        device.Responding = false;

        vm.Channels[0].Brightness = 100;
        await vm.WhenIdle.WaitAsync(Wait);

        Assert.True(session.IsLinkLost);
        Assert.Empty(Messages());       // the Main Window tells the lost link once
    }

    [Fact]
    public async Task Dispose_StopsFollowingTheSession()
    {
        var device = SimulatedDevice.Provisioned();
        ContinuousViewModel vm = Create(device, out DeviceSession session);

        vm.Dispose();
        await session.SetOutputAsync(0, true).WaitAsync(Wait);

        Assert.False(vm.Channels[0].IsRequested);
    }

    [Fact]
    public void MainWindow_HasTheAreaForAnApplicationOnly()
    {
        var dialogs = new FakeDialogs();
        var app = SimulatedDevice.Provisioned();
        var boot = SimulatedDevice.Bootloader();
        DeviceSession appSession = new SessionConnector(new FakeConnector(app)).Connect(new SerialLink("COM10"), AccessMode.User).Session!;
        DeviceSession bootSession =
            new SessionConnector(new FakeConnector(boot)).Connect(new SerialLink("COM10"), AccessMode.Admin, boot.MasterKey).Session!;
        using var appMain = new MainViewModel(appSession, dialogs, a => a());
        using var bootMain = new MainViewModel(bootSession, dialogs, a => a());
        _cleanup.Add(appSession);
        _cleanup.Add(bootSession);

        Assert.Equal(4, appMain.Continuous?.Channels.Count);
        Assert.Null(bootMain.Continuous);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        DateTime end = DateTime.UtcNow + Wait;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "The condition was not met in time.");
            await Task.Delay(10);
        }
    }
}
