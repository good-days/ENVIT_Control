using System.Net;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Configuration Window and its Network tab (Plan section 7.3, D12, D34 to D36; Instruction v00.03.03).</summary>
[Collection(ScreenCollection.Name)]
public sealed class NetworkTabViewModelTests : IDisposable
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

    private static NetworkSettings Settings(
        EthernetProtocol mode = EthernetProtocol.Udp, int port = 1000, string address = "192.168.0.100",
        string mask = "255.255.255.0", string gateway = "0.0.0.0") =>
        new(mode, port, IPAddress.Parse(address), IPAddress.Parse(mask), IPAddress.Parse(gateway));

    private DeviceSession Connect(SimulatedDevice device, AccessMode mode = AccessMode.User)
    {
        DeviceSession session = new SessionConnector(new FakeConnector(device.Open))
            .Connect(new SerialLink("COM10"), mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;
        _cleanup.Add(session);
        return session;
    }

    private void Log(MessageLevel level, string text)
    {
        lock (_log)
        {
            _log.Add((level, text));
        }
    }

    private string[] Messages()
    {
        lock (_log)
        {
            return [.. _log.Select(m => m.Text)];
        }
    }

    private NetworkTabViewModel Create(SimulatedDevice device, out DeviceSession session, bool load = true)
    {
        session = Connect(device);
        var vm = new NetworkTabViewModel(session, action => action(), Log);
        _cleanup.Add(vm);
        if (load)
        {
            vm.LoadAsync().Wait(Wait);
        }

        return vm;
    }

    // ---- what the tab starts with ----

    [Fact]
    public void BeforeTheFirstRead_TheFieldsTakeNoInput()
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _, load: false);

        Assert.False(vm.IsLoaded);
        Assert.False(vm.CanEdit);
        Assert.False(vm.HasEdits);
        Assert.Null(vm.InRam);
        Assert.Equal(string.Empty, vm.MacText);
        Assert.True(vm.ReadCommand.CanExecute(null));
        Assert.False(vm.RevertCommand.CanExecute(null));
    }

    [Fact]
    public async Task Load_ShowsTheSettingsOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = device.NetworkInUse = Settings(EthernetProtocol.Tcp, 5000, "10.1.2.3", "255.255.0.0", "10.1.0.1");
        NetworkTabViewModel vm = Create(device, out _, load: false);
        int calls = device.Calls.Count;

        await vm.LoadAsync().WaitAsync(Wait);
        await vm.LoadAsync().WaitAsync(Wait);       // shown again: not read again

        Assert.Equal(["GetNetworkSettings", "GetNetworkStatus"], device.Calls.Skip(calls));
        Assert.True(vm.IsLoaded);
        Assert.True(vm.CanEdit);
        Assert.Equal("TCP", vm.Mode.Label);
        Assert.Equal(("10.1.2.3", "255.255.0.0", "10.1.0.1", "5000"), (vm.AddressText, vm.SubnetMaskText, vm.GatewayText, vm.PortText));
        Assert.Equal("02-00-00-51-4D-01 (from the device ID)", vm.MacText);
        Assert.Equal("In use now: TCP 10.1.2.3:5000, subnet mask 255.255.0.0, gateway 10.1.0.1", vm.InUseText);
        Assert.Equal("Ethernet cable: connected", vm.CableText);
        Assert.False(vm.IsPending);
        Assert.False(vm.HasEdits);
        Assert.False(vm.HasLoadError);
        Assert.Empty(Messages());                   // the first read is not told
        Assert.Equal(["UDP", "TCP"], vm.Modes.Select(m => m.Label));
    }

    [Fact]
    public void Load_ShowsWhatWaitsOnTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = Settings(port: 2000);     // set before, not applied
        device.MacIsSet = true;
        device.EthernetLinkUp = false;

        NetworkTabViewModel vm = Create(device, out _);

        Assert.Equal("2000", vm.PortText);
        Assert.True(vm.IsPending);
        Assert.Equal("In use now: UDP 192.168.0.100:1000, subnet mask 255.255.255.0, gateway none", vm.InUseText);
        Assert.Equal("02-00-00-51-4D-01 (set)", vm.MacText);
        Assert.Equal("Ethernet cable: not connected", vm.CableText);
        Assert.False(vm.HasEdits);                      // the fields show the settings of the device
    }

    [Fact]
    public void Load_AControllerThatIsNotReady_IsTold()
    {
        var device = SimulatedDevice.Provisioned();
        device.EthernetReady = false;

        Assert.Equal("The Ethernet controller of the device is not ready.", Create(device, out _).CableText);
    }

    [Fact]
    public async Task Load_Failed_StaysOnTheTabAndCanBeTriedAgain()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "GetNetworkStatus" ? new DeviceException(DeviceFailure.Timeout, 0xE9, "timeout") : null;

        NetworkTabViewModel vm = Create(device, out _);

        Assert.False(vm.IsLoaded);
        Assert.False(vm.CanEdit);
        Assert.Equal("The network settings could not be read. Press Read to try again.", vm.LoadError);
        Assert.Equal(["Network: the settings could not be read (no answer from the device)."], Messages());
        Assert.False(vm.IsBusy);

        device.Fault = null;
        await vm.ReadCommand.ExecuteAsync(null).WaitAsync(Wait);

        Assert.True(vm.IsLoaded);
        Assert.False(vm.HasLoadError);
        Assert.Equal("192.168.0.100", vm.AddressText);
    }

    // ---- editing: nothing is sent ----

    [Fact]
    public void Edit_MarksTheFieldAndSendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);
        int calls = device.Calls.Count;

        vm.AddressText = "192.168.0.101";
        vm.Mode = vm.Modes[1];

        Assert.Equal(EditState.Edited, vm.AddressState);
        Assert.Equal(EditState.Edited, vm.ModeState);
        Assert.Equal((EditState.Same, EditState.Same, EditState.Same), (vm.SubnetMaskState, vm.GatewayState, vm.PortState));
        Assert.True(vm.HasEdits);
        Assert.True(vm.RevertCommand.CanExecute(null));
        Assert.Equal(calls, device.Calls.Count);
        Assert.Equal(Settings(), device.NetworkInRam);
        Assert.True(vm.TryRead(out NetworkSettings wanted));
        Assert.Equal(Settings(EthernetProtocol.Tcp, address: "192.168.0.101"), wanted);
    }

    [Theory]
    [InlineData("192.168.0.101", EditState.Edited)]
    [InlineData("192.168.0.100", EditState.Same)]
    [InlineData(" 192.168.0.100 ", EditState.Same)]
    [InlineData("0.0.0.0", EditState.Invalid)]
    [InlineData("127.0.0.1", EditState.Invalid)]
    [InlineData("224.0.0.1", EditState.Invalid)]
    [InlineData("192.168.0", EditState.Invalid)]
    [InlineData("192.168.0.256", EditState.Invalid)]
    [InlineData("192.168.0.1.2", EditState.Invalid)]
    [InlineData("", EditState.Invalid)]
    [InlineData("device", EditState.Invalid)]
    public void Address_FollowsTheRuleOfTheDevice(string text, EditState expected)
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.AddressText = text;

        Assert.Equal(expected, vm.AddressState);
        Assert.Equal(expected != EditState.Invalid, vm.TryRead(out _));
    }

    [Theory]
    [InlineData("255.255.0.0", EditState.Edited)]
    [InlineData("255.255.255.252", EditState.Edited)]
    [InlineData("255.255.255.0", EditState.Same)]
    [InlineData("255.255.255.255", EditState.Invalid)]
    [InlineData("0.0.0.0", EditState.Invalid)]
    [InlineData("255.0.255.0", EditState.Invalid)]
    public void SubnetMask_IsOneToThirtyOnesFromTheLeft(string text, EditState expected)
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.SubnetMaskText = text;

        Assert.Equal(expected, vm.SubnetMaskState);
    }

    [Theory]
    [InlineData("192.168.0.1", EditState.Edited)]
    [InlineData("0.0.0.0", EditState.Same)]             // none, as the device has it
    [InlineData("127.0.0.1", EditState.Invalid)]
    [InlineData("224.0.0.1", EditState.Invalid)]
    public void Gateway_IsNoneOrAnAddress(string text, EditState expected)
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.GatewayText = text;

        Assert.Equal(expected, vm.GatewayState);
    }

    [Theory]
    [InlineData("1", EditState.Edited)]
    [InlineData("65535", EditState.Edited)]
    [InlineData("1000", EditState.Same)]
    [InlineData("0", EditState.Invalid)]
    [InlineData("65536", EditState.Invalid)]
    [InlineData("", EditState.Invalid)]
    [InlineData("80a", EditState.Invalid)]
    public void Port_IsOneTo65535(string text, EditState expected)
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.PortText = text;

        Assert.Equal(expected, vm.PortState);
    }

    // ---- Revert and Read ----

    [Fact]
    public void Revert_PutsTheSettingsOfTheDeviceBackAndSendsNothing()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);
        int calls = device.Calls.Count;
        vm.AddressText = "nonsense";
        vm.PortText = "2000";
        vm.Mode = vm.Modes[1];

        vm.RevertCommand.Execute(null);

        Assert.Equal(("192.168.0.100", "1000", "UDP"), (vm.AddressText, vm.PortText, vm.Mode.Label));
        Assert.False(vm.HasEdits);
        Assert.False(vm.RevertCommand.CanExecute(null));
        Assert.Equal(calls, device.Calls.Count);
    }

    [Fact]
    public async Task Read_AsksTheDeviceAndReplacesWhatWaitsForApply()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);
        vm.AddressText = "192.168.0.55";
        device.NetworkInRam = Settings(port: 3000, gateway: "192.168.0.1");     // changed from elsewhere, not applied
        int calls = device.Calls.Count;

        await vm.ReadCommand.ExecuteAsync(null).WaitAsync(Wait);

        Assert.Equal(["GetNetworkSettings", "GetNetworkStatus"], device.Calls.Skip(calls));
        Assert.Equal(("192.168.0.100", "3000", "192.168.0.1"), (vm.AddressText, vm.PortText, vm.GatewayText));
        Assert.False(vm.HasEdits);
        Assert.True(vm.IsPending);
        Assert.Equal(["Network: the settings were read from the device."], Messages());
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Read_Failed_KeepsTheScreenAndWritesTheCause()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);
        vm.PortText = "2000";
        device.Fault = method => method == "GetNetworkSettings" ? new DeviceException(DeviceFailure.Timeout, 0xE0, "timeout") : null;

        await vm.ReadCommand.ExecuteAsync(null).WaitAsync(Wait);

        Assert.Equal(("2000", EditState.Edited), (vm.PortText, vm.PortState));
        Assert.True(vm.IsLoaded);
        Assert.False(vm.HasLoadError);              // the values of before are still there
        Assert.Equal(["Network: the settings could not be read (no answer from the device)."], Messages());
        Assert.Equal(MessageLevel.Warning, _log[0].Level);
    }

    [Fact]
    public void Language_ChangesTheTextsMadeInCode()
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        Loc.Instance.SetLanguage(Loc.Korean);

        Assert.Equal("02-00-00-51-4D-01 (Device ID에서 계산)", vm.MacText);
        Assert.Equal("지금 쓰는 설정: UDP 192.168.0.100:1000, Subnet Mask 255.255.255.0, Gateway 없음", vm.InUseText);
        Assert.Equal("Ethernet Cable: 연결됨", vm.CableText);
        Assert.Equal(["UDP", "TCP"], vm.Modes.Select(m => m.Label));       // names of the protocol
    }

    // ---- Configuration Window ----

    [Fact]
    public void Configuration_UserMode_HasTheNetworkTabOnly()
    {
        var vm = new ConfigurationViewModel(Connect(SimulatedDevice.Provisioned()), action => action(), Log);
        _cleanup.Add(vm);

        Assert.Equal(["Network"], vm.Tabs.Select(t => t.Header));
        Assert.All(vm.Tabs, t => Assert.True(t.IsAvailable));
        Assert.Same(vm.Network, vm.Tabs[0].Content);
        Assert.Same(vm.Tabs[0], vm.SelectedTab);
        Assert.True(vm.HasAvailableTab);
    }

    [Fact]
    public void Configuration_AdminMode_NamesEveryTabAndOpensTheOnesThatAreBuilt()
    {
        var vm = new ConfigurationViewModel(Connect(SimulatedDevice.Provisioned(), AccessMode.Admin), action => action(), Log);
        _cleanup.Add(vm);

        Assert.Equal(["Network", "Calibration", "Update", "Factory", "PSU", "System"], vm.Tabs.Select(t => t.Header));
        Assert.Equal([true, false, false, false, false, false], vm.Tabs.Select(t => t.IsAvailable));       // Plan D35
        Assert.Equal(ConfigurationTab.Network, vm.SelectedTab!.Tab);
    }

    [Fact]
    public async Task Configuration_Opened_ReadsTheTabInFrontOnce()
    {
        var device = SimulatedDevice.Provisioned();
        var vm = new ConfigurationViewModel(Connect(device), action => action(), Log);
        _cleanup.Add(vm);
        int closed = 0;
        vm.CloseRequested += (_, _) => closed++;

        await vm.OpenedAsync().WaitAsync(Wait);
        await vm.OpenedAsync().WaitAsync(Wait);         // the window is opened a second time

        Assert.True(vm.Network!.IsLoaded);
        Assert.Equal(1, device.Calls.Count(c => c == "GetNetworkSettings"));

        vm.CloseCommand.Execute(null);
        Assert.Equal(1, closed);
    }
}
