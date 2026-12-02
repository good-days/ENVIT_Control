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

    private static readonly EthernetLink Udp = new(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.100"), 1000);

    private static readonly SessionOptions Quick = new()
    {
        ReconnectTimeout = TimeSpan.FromMilliseconds(300),
        ReconnectRetryDelay = TimeSpan.FromMilliseconds(5),
    };

    private readonly List<IDisposable> _cleanup = [];
    private readonly List<(MessageLevel Level, string Text)> _log = [];
    private readonly FakeDialogs _dialogs = new();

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

    private DeviceSession Connect(SimulatedDevice device, AccessMode mode = AccessMode.User, LinkSettings? link = null)
    {
        DeviceSession session = new SessionConnector(new FakeConnector(device.Open), Quick)
            .Connect(link ?? new SerialLink("COM10"), mode, mode == AccessMode.Admin ? device.MasterKey : null).Session!;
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

    private NetworkTabViewModel Create(SimulatedDevice device, out DeviceSession session, bool load = true, LinkSettings? link = null)
    {
        session = Connect(device, link: link);
        var vm = new NetworkTabViewModel(session, action => action(), Log, _dialogs)
        {
            // A PC in the subnet of the default device address, unless a test says otherwise.
            HostAddresses = () => [(IPAddress.Parse("192.168.0.10"), IPAddress.Parse("255.255.255.0"))],
        };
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
    [InlineData("192..0.100", EditState.Invalid)]           // a box left empty
    [InlineData("192.168.0.1000", EditState.Invalid)]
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

    // ---- addresses in four boxes (Plan D37; Instruction v00.03.05) ----

    private static string[] Parts(AddressFieldViewModel field) => [field.Part1, field.Part2, field.Part3, field.Part4];

    private static EditState[] States(AddressFieldViewModel field) => [field.State1, field.State2, field.State3, field.State4];

    [Fact]
    public void Load_PutsEveryAddressIntoFourBoxes()
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = device.NetworkInUse = Settings(address: "10.1.2.3", mask: "255.255.0.0", gateway: "10.1.0.1");

        NetworkTabViewModel vm = Create(device, out _);

        Assert.Equal(["10", "1", "2", "3"], Parts(vm.Address));
        Assert.Equal(["255", "255", "0", "0"], Parts(vm.SubnetMask));
        Assert.Equal(["10", "1", "0", "1"], Parts(vm.Gateway));
        Assert.All(new[] { vm.Address, vm.SubnetMask, vm.Gateway }, f => Assert.All(States(f), s => Assert.Equal(EditState.Same, s)));
    }

    [Fact]
    public void Box_ThatWasChanged_IsTheOnlyOneMarked()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);
        int calls = device.Calls.Count;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Address.Part4 = "101";

        Assert.Equal([EditState.Same, EditState.Same, EditState.Same, EditState.Edited], States(vm.Address));
        Assert.Equal(("192.168.0.101", EditState.Edited), (vm.AddressText, vm.AddressState));
        Assert.Contains(nameof(NetworkTabViewModel.AddressText), raised);
        Assert.Contains(nameof(NetworkTabViewModel.AddressState), raised);
        Assert.True(vm.HasEdits);
        Assert.True(vm.ApplyCommand.CanExecute(null));
        Assert.True(vm.TryRead(out NetworkSettings wanted));
        Assert.Equal(Settings(address: "192.168.0.101"), wanted);
        Assert.Equal(calls, device.Calls.Count);            // nothing is sent

        vm.Address.Part4 = "100";                           // typed back: nothing waits

        Assert.All(States(vm.Address), s => Assert.Equal(EditState.Same, s));
        Assert.False(vm.HasEdits);
    }

    [Theory]
    [InlineData("")]
    [InlineData("256")]
    [InlineData("1a")]
    public void Box_ThatHoldsNoNumber_IsNotValidAndTheOthersStay(string text)
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.Address.Part3 = text;

        Assert.Equal([EditState.Same, EditState.Same, EditState.Invalid, EditState.Same], States(vm.Address));
        Assert.Equal(EditState.Invalid, vm.AddressState);
        Assert.False(vm.TryRead(out _));
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.True(vm.RevertCommand.CanExecute(null));
    }

    [Fact]
    public void Address_TheDeviceWouldNotTake_MarksAllFourBoxes()
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.SubnetMask.Part2 = "0";                          // 255.0.255.0: ones after a zero

        Assert.All(States(vm.SubnetMask), s => Assert.Equal(EditState.Invalid, s));
        Assert.Equal(EditState.Invalid, vm.SubnetMaskState);
        Assert.False(vm.SaveCommand.CanExecute(null));

        vm.SubnetMask.Part3 = "0";                          // 255.0.0.0

        Assert.Equal([EditState.Same, EditState.Edited, EditState.Edited, EditState.Same], States(vm.SubnetMask));
        Assert.Equal(("255.0.0.0", EditState.Edited), (vm.SubnetMaskText, vm.SubnetMaskState));
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void AddressText_FillsTheBoxes()
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.GatewayText = " 192.168.0.1 ";

        Assert.Equal(["192", "168", "0", "1"], Parts(vm.Gateway));
        Assert.Equal("192.168.0.1", vm.GatewayText);
        Assert.Equal(EditState.Edited, vm.GatewayState);

        vm.GatewayText = "192.168";                         // the boxes without a number are empty

        Assert.Equal(["192", "168", "", ""], Parts(vm.Gateway));
        Assert.Equal([EditState.Edited, EditState.Edited, EditState.Invalid, EditState.Invalid], States(vm.Gateway));
    }

    // ---- what a mode shows (Plan D38) ----

    [Theory]
    [InlineData(AccessMode.User, false)]
    [InlineData(AccessMode.Admin, true)]
    public async Task StatusLines_AreForAdminModeOnly(AccessMode mode, bool expected)
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = Settings(port: 2000);         // set before, not applied
        var vm = new NetworkTabViewModel(Connect(device, mode), action => action(), Log, _dialogs);
        _cleanup.Add(vm);
        await vm.LoadAsync().WaitAsync(Wait);

        Assert.Equal(expected, vm.ShowsStatus);
        Assert.True(vm.IsPending);                          // the note about settings that wait is for both modes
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
        Assert.Equal(["192", "168", "0", "100"], Parts(vm.Address));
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

    // ---- Apply and Save (Plan section 7.3, D36; Instruction v00.03.04) ----

    private static Task Apply(NetworkTabViewModel vm) => vm.ApplyCommand.ExecuteAsync(null).WaitAsync(Wait);

    private static Task Save(NetworkTabViewModel vm) => vm.SaveCommand.ExecuteAsync(null).WaitAsync(Wait);

    [Fact]
    public void Apply_NeedsSomethingThatWaits_AndSaveDoesNot()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);

        Assert.False(vm.ApplyCommand.CanExecute(null));         // nothing edited, nothing pending
        Assert.True(vm.SaveCommand.CanExecute(null));           // a save keeps what is in use

        vm.PortText = "2000";
        Assert.True(vm.ApplyCommand.CanExecute(null));

        vm.PortText = "0";                                      // not a port
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Apply_OverSerial_SendsTheChangedSettingsWithoutAsking()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out DeviceSession session);
        int calls = device.Calls.Count;
        vm.Mode = vm.Modes[1];
        vm.AddressText = "192.168.0.101";

        await Apply(vm);

        NetworkSettings wanted = Settings(EthernetProtocol.Tcp, address: "192.168.0.101");
        Assert.Empty(_dialogs.Confirmations);                   // the serial link stays: nothing to ask
        Assert.Equal(
            ["SetNetworkSettings", "GetNetworkSettings", "GetNetworkStatus", "ApplyNetworkSettings", "GetNetworkSettings", "GetNetworkStatus"],
            device.Calls.Skip(calls));
        Assert.Equal(wanted, device.NetworkInUse);
        Assert.Equal(Settings(), device.NetworkSaved);          // applied, not saved
        Assert.Equal(new SerialLink("COM10"), session.Link);
        Assert.False(vm.HasEdits);
        Assert.False(vm.IsPending);
        Assert.Equal("In use now: TCP 192.168.0.101:1000, subnet mask 255.255.255.0, gateway none", vm.InUseText);
        Assert.Equal(["Network: the settings were applied."], Messages());
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsWorking);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Apply_WhatWaitsOnTheDevice_SendsNoSet()
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = Settings(port: 2000);             // set before and not applied
        NetworkTabViewModel vm = Create(device, out _);
        int calls = device.Calls.Count;
        Assert.True(vm.ApplyCommand.CanExecute(null));

        await Apply(vm);

        Assert.DoesNotContain("SetNetworkSettings", device.Calls.Skip(calls));
        Assert.Equal(Settings(port: 2000), device.NetworkInUse);
        Assert.False(vm.IsPending);
    }

    [Fact]
    public async Task Apply_OverEthernet_AsksFirstAndGoesOnWithTheNewLink()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out DeviceSession session, link: Udp);
        vm.AddressText = "192.168.0.101";
        vm.PortText = "1001";

        // Cancel: nothing is sent.
        _dialogs.ConfirmAnswer = false;
        int calls = device.Calls.Count;
        await Apply(vm);
        Assert.Equal(calls, device.Calls.Count);
        Assert.Equal("192.168.0.101", vm.AddressText);
        (string title, string message) = Assert.Single(_dialogs.Confirmations);
        Assert.Equal("Network", title);
        Assert.Equal(
            "The device will use the new settings and this connection breaks. The program connects again over UDP 192.168.0.101:1001."
            + Environment.NewLine + Environment.NewLine + "Continue?",
            message);

        // OK: the settings are applied and the session goes on over the new link.
        _dialogs.ConfirmAnswer = true;
        await Apply(vm);

        Assert.Equal(new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.101"), 1001), session.Link);
        Assert.False(session.IsLinkLost);
        Assert.False(vm.HasEdits);
        Assert.False(vm.IsPending);
        Assert.Equal("In use now: UDP 192.168.0.101:1001, subnet mask 255.255.255.0, gateway none", vm.InUseText);
        Assert.Equal(["Network: the settings were applied."], Messages());
        Assert.Empty(_dialogs.Notices);
    }

    [Fact]
    public async Task Apply_AnAddressThisPcCannotReach_IsWarnedAbout()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _, link: Udp);
        vm.HostAddresses = () =>
        [
            (IPAddress.Parse("192.168.0.10"), IPAddress.Parse("255.255.255.0")),
            (IPAddress.Parse("10.20.30.40"), IPAddress.Parse("255.255.0.0")),
        ];
        vm.AddressText = "192.168.5.100";
        _dialogs.ConfirmAnswer = false;

        await Apply(vm);

        string message = Assert.Single(_dialogs.Confirmations).Message;
        Assert.Contains(
            "Warning: 192.168.5.100 is not in a subnet of this PC (192.168.0.10, 10.20.30.40). The device may not answer there; "
            + "it then has to be set over the serial link.",
            message);
        Assert.Equal(Settings(), device.NetworkInRam);          // cancelled: nothing sent

        // An address in the second subnet of the PC is not warned about.
        _dialogs.Confirmations.Clear();
        vm.AddressText = "10.20.1.1";
        vm.SubnetMaskText = "255.255.0.0";
        await Apply(vm);
        Assert.DoesNotContain("Warning", Assert.Single(_dialogs.Confirmations).Message);
    }

    [Fact]
    public async Task Apply_WhenThePcAddressesAreNotKnown_AsksWithoutTheWarning()
    {
        NetworkTabViewModel vm = Create(SimulatedDevice.Provisioned(), out _, link: Udp);
        vm.HostAddresses = () => [];
        vm.AddressText = "172.16.0.5";
        _dialogs.ConfirmAnswer = false;

        await Apply(vm);

        Assert.DoesNotContain("Warning", Assert.Single(_dialogs.Confirmations).Message);
    }

    [Fact]
    public async Task Save_AsksAlwaysAndSavesTheWholeUserData()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out DeviceSession session);
        vm.GatewayText = "192.168.0.1";

        await Save(vm);

        string message = Assert.Single(_dialogs.Confirmations).Message;
        Assert.Equal(
            "The whole user data of the device is saved, not only the network settings: values of other areas that were changed are saved too."
            + Environment.NewLine + Environment.NewLine + "Continue?",
            message);                                           // over serial: no word about a broken connection
        Assert.Equal(1, device.SaveCount);
        Assert.Equal(Settings(gateway: "192.168.0.1"), device.NetworkSaved);
        Assert.Equal(Settings(gateway: "192.168.0.1"), device.NetworkInUse);
        Assert.Equal(["Network: the settings were applied and saved to the device."], Messages());
        Assert.Equal(new SerialLink("COM10"), session.Link);

        // Without a change the save is still asked and made.
        await Save(vm);
        Assert.Equal(2, _dialogs.Confirmations.Count);
        Assert.Equal(2, device.SaveCount);

        // Cancel: no save.
        _dialogs.ConfirmAnswer = false;
        await Save(vm);
        Assert.Equal(2, device.SaveCount);
    }

    [Fact]
    public async Task Save_OverEthernetWithAChange_NamesBothInOneQuestion()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out DeviceSession session, link: Udp);
        vm.Mode = vm.Modes[1];

        await Save(vm);

        string message = Assert.Single(_dialogs.Confirmations).Message;
        Assert.StartsWith("The device will use the new settings and this connection breaks. The program connects again over TCP 192.168.0.100:1000.", message);
        Assert.Contains("The whole user data of the device is saved", message);
        Assert.Equal("TCP 192.168.0.100:1000", session.Link.DisplayName);
        Assert.Equal(EthernetProtocol.Tcp, device.NetworkSaved.Mode);
        Assert.Equal(1, device.SaveCount);
    }

    [Fact]
    public async Task Apply_TheDeviceDoesNotAcceptTheSettings_KeepsTheFields()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out _);
        vm.PortText = "2000";
        device.Fault = method => method == "SetNetworkSettings"
            ? new DeviceException(DeviceFailure.Rejected, 0xE0, "nak", null, RejectCode.Range) : null;

        await Apply(vm);

        Assert.Equal(("2000", EditState.Edited), (vm.PortText, vm.PortState));
        Assert.DoesNotContain("ApplyNetworkSettings", device.Calls);
        Assert.Equal(["Network: the device did not accept the settings (value or channel out of range)."], Messages());
        Assert.Equal(MessageLevel.Warning, _log[0].Level);
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsWorking);
    }

    [Fact]
    public async Task Save_Failed_TellsItAndShowsThatTheSettingsWait()
    {
        var device = SimulatedDevice.Provisioned();
        device.SaveFails = true;
        NetworkTabViewModel vm = Create(device, out _);
        vm.PortText = "2000";

        await Save(vm);

        Assert.Equal(["Network: the settings were not saved (the device tried and failed)."], Messages());
        Assert.Equal(Settings(port: 2000), device.NetworkInRam);    // sent to the RAM, not applied
        Assert.Equal(Settings(), device.NetworkInUse);
        Assert.True(vm.IsPending);
        Assert.Equal("2000", vm.PortText);
        Assert.False(vm.HasEdits);                                  // the field is what the device has in RAM now
        Assert.True(vm.ApplyCommand.CanExecute(null));              // it can be applied without a save
    }

    [Fact]
    public async Task Apply_TheDeviceCannotBeReachedAgain_EndsTheConnection()
    {
        var device = SimulatedDevice.Provisioned();
        NetworkTabViewModel vm = Create(device, out DeviceSession session, link: Udp);
        var ended = new List<LinkSettings>();
        vm.ConnectionEnded += (_, link) => ended.Add(link);
        vm.AddressText = "192.168.0.101";
        device.Fault = method => device.NetworkApplyCount > 0 ? new DeviceException(DeviceFailure.Timeout, 0, "no answer") : null;

        await Apply(vm);

        Assert.Equal([new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("192.168.0.101"), 1000)], ended);
        Assert.True(session.IsLinkLost);
        Assert.False(vm.IsBusy);
        Assert.Empty(Messages());           // the Main Window tells it once
    }

    // ---- Configuration Window ----

    [Fact]
    public void Configuration_UserMode_HasTheNetworkTabOnly()
    {
        var vm = new ConfigurationViewModel(Connect(SimulatedDevice.Provisioned()), action => action(), Log, _dialogs);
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
        var vm = new ConfigurationViewModel(Connect(SimulatedDevice.Provisioned(), AccessMode.Admin), action => action(), Log, _dialogs);
        _cleanup.Add(vm);

        Assert.Equal(["Network", "Calibration", "Update", "Factory", "PSU", "System"], vm.Tabs.Select(t => t.Header));
        Assert.Equal([true, false, false, false, false, false], vm.Tabs.Select(t => t.IsAvailable));       // Plan D35
        Assert.Equal(ConfigurationTab.Network, vm.SelectedTab!.Tab);
    }

    [Fact]
    public async Task Configuration_Opened_ReadsTheTabInFrontOnce()
    {
        var device = SimulatedDevice.Provisioned();
        var vm = new ConfigurationViewModel(Connect(device), action => action(), Log, _dialogs);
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
