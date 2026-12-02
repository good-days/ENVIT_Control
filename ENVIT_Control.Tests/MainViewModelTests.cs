using System.ComponentModel;
using System.Reflection;
using ENVIT_Control.Core;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Main Window view model (Plan sections 6.1, 7.2, D9, D17, D22, D23; Instruction v00.00.06) and the
/// references of the program (Plan section 5.2).</summary>
[Collection(ScreenCollection.Name)]
public sealed class MainViewModelTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly SessionOptions Fast = new() { PollInterval = TimeSpan.FromMilliseconds(10) };

    private readonly FakeDialogs _dialogs = new();
    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
        {
            item.Dispose();
        }

        Loc.Instance.SetLanguage(Loc.English);
    }

    private MainViewModel Create(SimulatedDevice device, AccessMode mode, out DeviceSession session, SessionOptions? options = null)
    {
        byte[]? key = mode == AccessMode.Admin ? device.MasterKey : null;
        session = new SessionConnector(new FakeConnector(device), options).Connect(new SerialLink("COM10"), mode, key).Session!;
        var viewModel = new MainViewModel(session, _dialogs, action => action());
        _cleanup.Add(viewModel);
        _cleanup.Add(session);
        return viewModel;
    }

    // ---- a link that changes (Instruction v00.03.02) ----

    [Fact]
    public async Task LinkChanged_ShowsTheNewLinkAndWritesAMessage()
    {
        var device = SimulatedDevice.Provisioned();
        var udp = new EthernetLink(EthernetProtocol.Udp, System.Net.IPAddress.Parse("192.168.0.100"), 1000);
        var options = new SessionOptions { ReconnectTimeout = TimeSpan.FromSeconds(2), ReconnectRetryDelay = TimeSpan.FromMilliseconds(5) };
        DeviceSession session = new SessionConnector(new FakeConnector(device.Open), options).Connect(udp, AccessMode.User).Session!;
        var vm = new MainViewModel(session, _dialogs, action => action());
        _cleanup.Add(vm);
        _cleanup.Add(session);
        Assert.Equal("UDP 192.168.0.100:1000", vm.LinkText);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await session.SetNetworkSettingsAsync(new NetworkSettings(
            EthernetProtocol.Tcp, 1001, System.Net.IPAddress.Parse("192.168.0.101"), System.Net.IPAddress.Parse("255.255.255.0"), System.Net.IPAddress.Any))
            .WaitAsync(TimeSpan.FromSeconds(5));
        NetworkApplyResult result = await session.ApplyNetworkAsync(save: false).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(NetworkApplyOutcome.Reconnected, result.Outcome);
        Assert.Equal("TCP 192.168.0.101:1001", vm.LinkText);
        Assert.Contains(nameof(MainViewModel.LinkText), changed);
        Assert.Equal("Connected again over TCP 192.168.0.101:1001.", vm.Messages[^1].Text);
        Assert.Empty(_dialogs.Notices);         // not a lost link
    }

    [Fact]
    public async Task ReconnectFailed_TellsOnceAndClosesWithTheNewLinkToStartFrom()
    {
        var device = SimulatedDevice.Provisioned();
        var udp = new EthernetLink(EthernetProtocol.Udp, System.Net.IPAddress.Parse("192.168.0.100"), 1000);
        var options = new SessionOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            ReconnectTimeout = TimeSpan.FromMilliseconds(200),
            ReconnectRetryDelay = TimeSpan.FromMilliseconds(5),
        };
        DeviceSession session = new SessionConnector(new FakeConnector(device.Open), options).Connect(udp, AccessMode.User).Session!;
        var vm = new MainViewModel(session, _dialogs, action => action());
        _cleanup.Add(vm);
        _cleanup.Add(session);
        var reasons = new List<CloseReason>();
        vm.CloseRequested += (_, reason) => reasons.Add(reason);
        vm.Start();
        NetworkTabViewModel network = vm.Configuration!.Network!;
        await network.LoadAsync().WaitAsync(TimeSpan.FromSeconds(5));
        network.HostAddresses = () => [];
        network.AddressText = "10.9.8.7";
        device.Fault = method => device.NetworkApplyCount > 0 ? new DeviceException(DeviceFailure.Timeout, 0, "no answer") : null;

        await network.ApplyCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(80);       // a link loss notice of the status read would come now; it must not

        var newLink = new EthernetLink(EthernetProtocol.Udp, System.Net.IPAddress.Parse("10.9.8.7"), 1000);
        Assert.Equal(newLink, vm.NextLink);
        Assert.Equal([CloseReason.ReconnectFailed], reasons);
        const string text = "The device has new network settings and did not answer at UDP 10.9.8.7:1000. The connection is closed. "
            + "Connect again from the Connection Window; the new address is filled in there.";
        Assert.Equal([("Network", text)], _dialogs.Notices);
        Assert.Equal(text, vm.Messages[^1].Text);
        Assert.Equal(ENVIT_Control.Core.Logging.MessageLevel.Error, vm.Messages[^1].Level);
    }

    // ---- what the frame shows ----

    [Fact]
    public void UserMode_ShowsTheDeviceAndItsChannels()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.User, out _);

        Assert.Equal($"ENVIT Control {ToolInfo.VersionText}", vm.Title);
        Assert.Equal("EVSRC-SIM4 (v00.09.15)", vm.DeviceTitle);
        Assert.Equal("COM10", vm.LinkText);
        Assert.False(vm.IsAdmin);
        Assert.False(vm.IsBootloader);
        Assert.Equal("User Mode", vm.ModeText);
        Assert.Equal("LED Control (Continuous)", vm.LedControlHeader);
        Assert.Equal("Not supported", vm.UnavailableText);

        // One slot per channel of the device (Plan D9).
        Assert.Empty(vm.TriggerInputs);
        Assert.Equal(["OUT 1", "OUT 2"], vm.TriggerOutputs.Select(s => s.Label));
        Assert.Equal(["CH 1", "CH 2", "CH 3", "CH 4"], vm.LedChannels.Select(s => s.Label));
    }

    [Fact]
    public void UserMode_HidesWhatBelongsToAdminMode()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.User, out _);

        Assert.True(vm.Features.InternalTrigger);       // not an Admin Mode part any more (Plan D10 as changed 2026-12-02)
        Assert.False(vm.Features.ProtocolLog);
        Assert.False(vm.Features.LanguageSwitch);
        Assert.Empty(vm.ProtocolLines);
        Assert.True(vm.Features.Continuous);
        Assert.True(vm.Features.TriggerOutput);
        Assert.False(vm.Features.TriggerInput);     // v00.09.15: shown dimmed (Plan D23)
        Assert.False(vm.Features.Strobe);
        Assert.False(vm.Features.Sequential);
    }

    [Fact]
    public void AdminMode_ShowsTheAdminParts()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.Admin, out _);

        Assert.True(vm.IsAdmin);
        Assert.Equal("Admin Mode", vm.ModeText);
        Assert.True(vm.Features.InternalTrigger);
        Assert.True(vm.Features.ProtocolLog);
        Assert.True(vm.Features.LanguageSwitch);
        Assert.Equal(26, vm.ProtocolLines.Count);       // the thirteen requests of the connection
        Assert.Equal(("TX", "F0"), (vm.ProtocolLines[0].Direction, vm.ProtocolLines[0].Hex));
        Assert.Matches(@"^\d{2}:\d{2}:\d{2}\.\d{3}$", vm.ProtocolLines[0].Time);
    }

    [Fact]
    public void DeviceWithEveryArea_GetsSlotsForAll()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = SimulatedDevice.DefaultInfo with { LedChannels = 8, TriggerInputs = 3, ModeMask = 0x07 };

        MainViewModel vm = Create(device, AccessMode.User, out _);

        Assert.Equal(["IN 1", "IN 2", "IN 3"], vm.TriggerInputs.Select(s => s.Label));
        Assert.Equal(8, vm.LedChannels.Count);
        Assert.True(vm.Features.TriggerInput);
        Assert.True(vm.Features.Strobe);
        Assert.True(vm.Features.Sequential);
    }

    [Fact]
    public void Bootloader_ShowsTheRecoveryState()
    {
        MainViewModel vm = Create(SimulatedDevice.Bootloader(), AccessMode.Admin, out _);

        Assert.True(vm.IsBootloader);
        Assert.Equal("Bootloader (v00.03.06)", vm.DeviceTitle);
        Assert.Equal("LED Control (-)", vm.LedControlHeader);
        Assert.Equal("Not available in recovery mode", vm.UnavailableText);
        Assert.Empty(vm.LedChannels);
        Assert.Empty(vm.TriggerOutputs);
        Assert.False(vm.Features.Continuous);
        Assert.False(vm.Features.TriggerOutput);
        Assert.False(vm.Features.InternalTrigger);
        Assert.Contains(vm.Messages, m => m.Text == "The device is in recovery mode (bootloader v00.03.06).");
    }

    // ---- logs ----

    [Fact]
    public void MessageLog_StartsWithTheConnection()
    {
        MainViewModel user = Create(SimulatedDevice.Provisioned(), AccessMode.User, out _);
        MainViewModel admin = Create(SimulatedDevice.Provisioned(), AccessMode.Admin, out _);

        Assert.Equal(
            [
                "Connected to COM10 in User Mode.",
                "Model EVSRC-SIM4, S/N SIM000001, firmware v00.09.15.",
                "LED channels 4, trigger inputs 0, trigger outputs 2, motors 0.",
            ],
            user.Messages.Select(m => m.Text));
        Assert.Equal(user.Messages[^1].Text, user.LastMessage);
        Assert.Equal("Connected to COM10 in Admin Mode.", admin.Messages[0].Text);
        Assert.Equal("Protocol DLL 0.10.2.", admin.Messages[^1].Text);
    }

    [Fact]
    public async Task ProtocolLog_FollowsTheRequests()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.Admin, out DeviceSession session);
        int before = vm.ProtocolLines.Count;

        await session.RunAsync(d => d.GetVersion()).WaitAsync(Wait);

        Assert.Equal(before + 2, vm.ProtocolLines.Count);
        Assert.Equal(["TX", "RX"], vm.ProtocolLines.TakeLast(2).Select(l => l.Direction));
    }

    [Fact]
    public void ProtocolLog_ShowsAResponseThatArrivesInPiecesAsOneLine()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.Admin, out DeviceSession session);
        int before = vm.ProtocolLines.Count;
        DateTime now = DateTime.UtcNow;

        // What a serial link reports for one version read (seen on COM10, 2026-12-02).
        session.ProtocolLog.Add(new Core.Logging.ProtocolLogEntry(now, DeviceTraceKind.Sent, [0x05, 0x02, 0xF0, 0x00, 0x00, 0x03, 0xF4]));
        session.ProtocolLog.Add(new Core.Logging.ProtocolLogEntry(now, DeviceTraceKind.Received, [0x06]));
        session.ProtocolLog.Add(new Core.Logging.ProtocolLogEntry(now, DeviceTraceKind.Received, [0x02, 0xF0, 0x03, 0x00, 0x00]));
        session.ProtocolLog.Add(new Core.Logging.ProtocolLogEntry(now, DeviceTraceKind.Received, [0x09, 0x0E, 0x03, 0xF3]));
        session.ProtocolLog.Add(new Core.Logging.ProtocolLogEntry(now, DeviceTraceKind.Sent, [0x05]));

        Assert.Equal(before + 3, vm.ProtocolLines.Count);
        Assert.Equal(("TX", "05 02 F0 00 00 03 F4"), (vm.ProtocolLines[before].Direction, vm.ProtocolLines[before].Hex));
        Assert.Equal(("RX", "06 02 F0 03 00 00 09 0E 03 F3"), (vm.ProtocolLines[before + 1].Direction, vm.ProtocolLines[before + 1].Hex));
        Assert.Equal("TX", vm.ProtocolLines[before + 2].Direction);
    }

    [Fact]
    public async Task ProtocolLog_NeverShowsTheKey()
    {
        var device = SimulatedDevice.Provisioned();
        MainViewModel vm = Create(device, AccessMode.Admin, out DeviceSession session);
        await session.RunAsync(d => d.Unlock(device.MasterKey)).WaitAsync(Wait);

        string keyHex = string.Join(" ", device.MasterKey.Select(b => b.ToString("X2")));

        Assert.DoesNotContain(vm.ProtocolLines, l => l.Hex.Contains(keyHex, StringComparison.Ordinal));
    }

    [Fact]
    public void ToggleLog_OpensAndClosesTheLog()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.User, out _);

        Assert.False(vm.IsLogExpanded);
        vm.ToggleLogCommand.Execute(null);
        Assert.True(vm.IsLogExpanded);
        vm.ToggleLogCommand.Execute(null);
        Assert.False(vm.IsLogExpanded);
    }

    // ---- what happens while connected ----

    [Fact]
    public async Task OperationMode_ChangeOfTheDevice_ShowsInTheHeaderAndTheLog()
    {
        var device = SimulatedDevice.Provisioned();
        MainViewModel vm = Create(device, AccessMode.User, out _, Fast);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.LedControlHeader))
            {
                changed.TrySetResult();
            }
        };
        vm.Start();

        device.OperationMode = OperationMode.Sequential;
        await changed.Task.WaitAsync(Wait);
        await WaitFor(() => vm.Messages.Any(m => m.Text == "Operation mode: Sequential."));

        Assert.Equal("LED Control (Sequential)", vm.LedControlHeader);
    }

    [Fact]
    public async Task LinkLoss_TellsTheUserOnceAndAsksToClose()
    {
        var device = SimulatedDevice.Provisioned();
        MainViewModel vm = Create(device, AccessMode.User, out _, Fast);
        var reasons = new List<CloseReason>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.CloseRequested += (_, reason) =>
        {
            reasons.Add(reason);
            closed.TrySetResult();
        };
        vm.Start();

        device.Responding = false;
        await closed.Task.WaitAsync(Wait);
        await Task.Delay(50);

        Assert.Equal([CloseReason.LinkLost], reasons);
        Assert.Equal(("Disconnected", "The connection to the device was lost."), Assert.Single(_dialogs.Notices));
        Assert.Equal(Core.Logging.MessageLevel.Error, MessageLevelOf(vm, "The connection to the device was lost."));
    }

    [Fact]
    public void Disconnect_AsksToCloseOnce()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.User, out _);
        var reasons = new List<CloseReason>();
        vm.CloseRequested += (_, reason) => reasons.Add(reason);

        vm.DisconnectCommand.Execute(null);
        vm.DisconnectCommand.Execute(null);

        Assert.Equal([CloseReason.Disconnect], reasons);
        Assert.Empty(_dialogs.Notices);
    }

    [Theory]
    [InlineData(AccessMode.User, 1)]
    [InlineData(AccessMode.Admin, 6)]
    public void Configuration_AsksTheViewToShowTheWindow(AccessMode mode, int tabs)
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), mode, out _);
        int asked = 0;
        vm.ConfigurationRequested += (_, _) => asked++;

        Assert.Equal(tabs, vm.Configuration!.Tabs.Count);
        Assert.True(vm.OpenConfigurationCommand.CanExecute(null));
        vm.OpenConfigurationCommand.Execute(null);
        vm.OpenConfigurationCommand.Execute(null);

        Assert.Equal(2, asked);         // the view keeps one window and brings it to the front (Plan D34)

        // Not while the device saves.
        vm.IsSaving = true;
        Assert.False(vm.OpenConfigurationCommand.CanExecute(null));
    }

    [Fact]
    public void Configuration_InTheBootloader_IsOffUntilItsTabExists()
    {
        MainViewModel vm = Create(SimulatedDevice.Bootloader(), AccessMode.Admin, out _);

        Assert.Null(vm.Configuration);
        Assert.False(vm.OpenConfigurationCommand.CanExecute(null));
    }

    // ---- Data Save (Plan D28, Instruction v00.01.03) ----

    [Theory]
    [InlineData(AccessMode.User)]
    [InlineData(AccessMode.Admin)]
    public async Task DataSave_AfterTheConfirmation_SavesOnceAndTellsTheResult(AccessMode mode)
    {
        var device = SimulatedDevice.Provisioned();
        MainViewModel vm = Create(device, mode, out _);
        Assert.True(vm.DataSaveCommand.CanExecute(null));

        await vm.DataSaveCommand.ExecuteAsync(null);

        Assert.Equal(1, device.SaveCount);
        (string title, string message) = Assert.Single(_dialogs.Confirmations);
        Assert.Equal("Data Save", title);
        Assert.Contains("network settings", message);
        Assert.Contains("brightness", message);
        Assert.Contains("outputs that are on", message);
        Assert.Equal("The settings were saved to the device.", vm.Messages[^1].Text);
        Assert.Equal(Core.Logging.MessageLevel.Info, vm.Messages[^1].Level);
        Assert.False(vm.IsSaving);
        Assert.Empty(_dialogs.Notices);
    }

    [Fact]
    public async Task DataSave_NotConfirmed_SendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        MainViewModel vm = Create(device, AccessMode.User, out _);
        _dialogs.ConfirmAnswer = false;
        int messages = vm.Messages.Count;

        await vm.DataSaveCommand.ExecuteAsync(null);

        Assert.Equal(0, device.SaveCount);
        Assert.DoesNotContain("SaveUserData", device.Calls);
        Assert.Equal(messages, vm.Messages.Count);
    }

    [Fact]
    public async Task DataSave_WhileItRuns_BlocksTheWindow()
    {
        var device = SimulatedDevice.Provisioned();
        MainViewModel vm = Create(device, AccessMode.User, out _);
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        device.Fault = method =>
        {
            if (method == "SaveUserData")
            {
                entered.Set();
                release.Wait(Wait);     // the flash write takes a while
            }

            return null;
        };

        Task save = vm.DataSaveCommand.ExecuteAsync(null);
        Assert.True(entered.Wait(Wait));

        Assert.True(vm.IsSaving);
        Assert.False(vm.IsIdle);
        Assert.False(vm.DataSaveCommand.CanExecute(null));
        Assert.False(vm.DisconnectCommand.CanExecute(null));

        release.Set();
        await save.WaitAsync(Wait);
        Assert.False(vm.IsSaving);
        Assert.True(vm.DataSaveCommand.CanExecute(null));
        Assert.True(vm.DisconnectCommand.CanExecute(null));
        Assert.Equal(1, device.SaveCount);
    }

    [Fact]
    public async Task DataSave_ThatFails_TellsTheUser()
    {
        var device = SimulatedDevice.Provisioned();
        device.SaveFails = true;
        MainViewModel vm = Create(device, AccessMode.User, out _);

        await vm.DataSaveCommand.ExecuteAsync(null);

        Assert.Equal(0, device.SaveCount);
        Assert.Equal("Data Save failed (the device tried and failed).", vm.Messages[^1].Text);
        Assert.Equal(Core.Logging.MessageLevel.Error, vm.Messages[^1].Level);
        Assert.Equal(("Data Save", "Data Save failed (the device tried and failed)."), Assert.Single(_dialogs.Notices));
        Assert.False(vm.IsSaving);
    }

    [Fact]
    public void DataSave_InTheBootloader_IsNotOffered()
    {
        MainViewModel vm = Create(SimulatedDevice.Bootloader(), AccessMode.Admin, out _);

        Assert.False(vm.DataSaveCommand.CanExecute(null));
    }

    // ---- language (Plan D17) ----

    [Fact]
    public void Language_AdminMode_SwitchesToKoreanAndBack()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.Admin, out _);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.IsKorean = true;

        Assert.True(vm.IsKorean);
        Assert.Equal(Loc.Korean, Loc.Instance.Language);
        Assert.Equal("지원하지 않음", vm.UnavailableText);
        Assert.Contains(nameof(MainViewModel.UnavailableText), changed);
        Assert.Contains(nameof(MainViewModel.LedControlHeader), changed);
        Assert.Equal("Connected to COM10 in Admin Mode.", vm.Messages[0].Text);     // written lines stay

        vm.IsKorean = false;
        Assert.Equal(Loc.English, Loc.Instance.Language);
        Assert.Equal("Not supported", vm.UnavailableText);
    }

    [Fact]
    public void Language_UserMode_StaysEnglish()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.User, out _);

        vm.IsKorean = true;

        Assert.False(vm.IsKorean);
        Assert.Equal(Loc.English, Loc.Instance.Language);
    }

    [Fact]
    public void Dispose_StopsFollowingTheLanguageAndTheSession()
    {
        MainViewModel vm = Create(SimulatedDevice.Provisioned(), AccessMode.Admin, out DeviceSession session);
        int lines = vm.ProtocolLines.Count;
        int raised = 0;
        vm.PropertyChanged += (_, _) => raised++;

        vm.Dispose();
        Loc.Instance.SetLanguage(Loc.Korean);
        session.ProtocolLog.Add(new Core.Logging.ProtocolLogEntry(DateTime.UtcNow, DeviceTraceKind.Sent, [0xF0]));

        Assert.Equal(0, raised);
        Assert.Equal(lines, vm.ProtocolLines.Count);
    }

    // ---- references of the program (Plan section 5.2, principle 1) ----

    [Fact]
    public void Program_HasTheSameVersionAsCore()
    {
        Assert.Equal(ToolInfo.Version, typeof(MainViewModel).Assembly.GetName().Version);
    }

    [Fact]
    public void Program_DoesNotReferenceTheProtocolDllDirectly()
    {
        string[] references = typeof(MainViewModel).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "").ToArray();

        Assert.Contains("ENVIT_Control.Transport", references);
        Assert.DoesNotContain(references, name => name.StartsWith("ENVIT_Protocol", StringComparison.Ordinal));
    }

    [Fact]
    public void Core_ReferencesNeitherWpfNorTheProtocolDll()
    {
        string[] references = typeof(ToolInfo).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "").ToArray();

        Assert.DoesNotContain(references, name => name.StartsWith("ENVIT_Protocol", StringComparison.Ordinal));
        Assert.DoesNotContain("PresentationFramework", references);
        Assert.DoesNotContain("PresentationCore", references);
        Assert.DoesNotContain("WindowsBase", references);
    }

    private static Core.Logging.MessageLevel MessageLevelOf(MainViewModel vm, string text) =>
        vm.Messages.Single(m => m.Text == text).Level;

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
