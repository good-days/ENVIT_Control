using System.Net;
using ENVIT_Control.Core;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Settings;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Connection Window view model (Plan sections 6.2, 6.3, 7.1, D24; Instruction v00.00.05 section 4).</summary>
[Collection(ScreenCollection.Name)]
public sealed class ConnectionViewModelTests : IDisposable
{
    private readonly TempSettings _temp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly List<DeviceSession> _sessions = [];

    public void Dispose()
    {
        foreach (DeviceSession session in _sessions)
        {
            session.Dispose();
        }

        _temp.Dispose();
    }

    private ConnectionViewModel Create(FakeConnector connector)
    {
        var viewModel = new ConnectionViewModel(connector, new SessionConnector(connector), _temp.Store, _dialogs);
        viewModel.Connected += (_, session) => _sessions.Add(session);
        return viewModel;
    }

    private ConnectionViewModel Create(SimulatedDevice device, out FakeConnector connector)
    {
        connector = new FakeConnector(device);
        return Create(connector);
    }

    // ---- start values ----

    [Fact]
    public void Start_WithoutSettings_ShowsTheDefaults()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        Assert.True(vm.IsSerial);
        Assert.False(vm.IsEthernet);
        Assert.Equal(["COM3", "COM10"], vm.PortNames);
        Assert.Equal("COM3", vm.SelectedPort);
        Assert.Equal(["192", "168", "0", "100"], new[] { vm.Ip1, vm.Ip2, vm.Ip3, vm.Ip4 });
        Assert.Equal("1000", vm.PortText);
        Assert.Equal("Ready", vm.StatusText);
        Assert.Equal(ConnectionStatusKind.Idle, vm.StatusKind);
        Assert.Equal($"ENVIT Control {ToolInfo.VersionText}", vm.Title);
        Assert.True(vm.ConnectCommand.CanExecute(null));
    }

    [Fact]
    public void Start_WithSettings_ShowsTheLastConnection()
    {
        _temp.Store.Save(new ConnectionSettings { Kind = LinkKind.Tcp, SerialPort = "COM10", Address = "10.1.2.3", Port = 5000 });

        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        Assert.True(vm.IsTcp);
        Assert.True(vm.IsEthernet);
        Assert.Equal("COM10", vm.SelectedPort);
        Assert.Equal(["10", "1", "2", "3"], new[] { vm.Ip1, vm.Ip2, vm.Ip3, vm.Ip4 });
        Assert.Equal("5000", vm.PortText);
    }

    [Fact]
    public void Start_SavedPortThatIsGone_SelectsTheFirstPort()
    {
        _temp.Store.Save(new ConnectionSettings { SerialPort = "COM77" });

        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        Assert.Equal("COM3", vm.SelectedPort);
    }

    [Fact]
    public void RefreshPorts_KeepsTheChosenPortWhileItExists()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out FakeConnector connector);
        vm.SelectedPort = "COM10";

        connector.PortNames.Add("COM11");
        vm.RefreshPortsCommand.Execute(null);
        Assert.Equal(["COM3", "COM10", "COM11"], vm.PortNames);
        Assert.Equal("COM10", vm.SelectedPort);

        connector.PortNames.Remove("COM10");
        vm.RefreshPortsCommand.Execute(null);
        Assert.Equal("COM3", vm.SelectedPort);

        connector.PortNames.Clear();
        vm.RefreshPortsCommand.Execute(null);
        Assert.Null(vm.SelectedPort);
    }

    [Fact]
    public void LinkChoice_IsOneOfThree()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out _);

        vm.IsUdp = true;
        Assert.Equal((false, true, false, true), (vm.IsSerial, vm.IsUdp, vm.IsTcp, vm.IsEthernet));
        vm.IsTcp = true;
        Assert.Equal((false, false, true, true), (vm.IsSerial, vm.IsUdp, vm.IsTcp, vm.IsEthernet));
        vm.IsTcp = false;       // the radio button that loses the choice does not change it
        Assert.True(vm.IsTcp);
        vm.IsSerial = true;
        Assert.Equal((true, false, false, false), (vm.IsSerial, vm.IsUdp, vm.IsTcp, vm.IsEthernet));
    }

    // ---- User Mode ----

    [Fact]
    public async Task Connect_Serial_ConnectsInUserModeAndSavesTheSettings()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out FakeConnector connector);
        vm.SelectedPort = "COM10";

        await vm.ConnectCommand.ExecuteAsync(null);

        DeviceSession session = Assert.Single(_sessions);
        Assert.Equal(AccessMode.User, session.Mode);
        Assert.Equal(new SerialLink("COM10"), Assert.Single(connector.Opened));
        Assert.Equal(ConnectionStatusKind.Connected, vm.StatusKind);
        Assert.Equal("Connected to COM10.", vm.StatusText);
        Assert.False(vm.IsBusy);
        Assert.Equal(0, _dialogs.KeyAsked);
        ConnectionSettings saved = _temp.Store.Load(out SettingsLoadStatus status);
        Assert.Equal(SettingsLoadStatus.Loaded, status);
        Assert.Equal((LinkKind.Serial, "COM10"), (saved.Kind, saved.SerialPort));
    }

    [Theory]
    [InlineData(false, EthernetProtocol.Udp, LinkKind.Udp)]
    [InlineData(true, EthernetProtocol.Tcp, LinkKind.Tcp)]
    public async Task Connect_Ethernet_UsesTheTypedAddress(bool tcp, EthernetProtocol protocol, LinkKind kind)
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out FakeConnector connector);
        vm.IsUdp = !tcp;
        vm.IsTcp = tcp;
        (vm.Ip1, vm.Ip2, vm.Ip3, vm.Ip4, vm.PortText) = ("10", "0", "0", "7", " 5000 ");

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Single(_sessions);
        Assert.Equal(new EthernetLink(protocol, IPAddress.Parse("10.0.0.7"), 5000), Assert.Single(connector.Opened));
        ConnectionSettings saved = _temp.Store.Load(out _);
        Assert.Equal((kind, "10.0.0.7", 5000), (saved.Kind, saved.Address, saved.Port));
    }

    [Theory]
    [InlineData("256", "1000", "Enter 0 to 255 in each part of the IP address.")]
    [InlineData("", "1000", "Enter 0 to 255 in each part of the IP address.")]
    [InlineData("-1", "1000", "Enter 0 to 255 in each part of the IP address.")]
    [InlineData("1a", "1000", "Enter 0 to 255 in each part of the IP address.")]
    [InlineData("100", "0", "Enter a port of 1 to 65535.")]
    [InlineData("100", "65536", "Enter a port of 1 to 65535.")]
    [InlineData("100", "", "Enter a port of 1 to 65535.")]
    public async Task Connect_Ethernet_ChecksTheInputBeforeAnythingIsOpened(string lastOctet, string port, string message)
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out FakeConnector connector);
        vm.IsUdp = true;
        vm.Ip4 = lastOctet;
        vm.PortText = port;

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Empty(connector.Opened);
        Assert.Empty(_sessions);
        Assert.Equal(ConnectionStatusKind.Error, vm.StatusKind);
        Assert.Equal(message, vm.StatusText);
    }

    [Fact]
    public async Task Connect_Serial_WithoutAPort_AsksForOne()
    {
        var connector = new FakeConnector(SimulatedDevice.Provisioned());
        connector.PortNames.Clear();
        ConnectionViewModel vm = Create(connector);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Empty(connector.Opened);
        Assert.Equal("Select a serial port.", vm.StatusText);
    }

    [Theory]
    [InlineData(LinkOpenFailure.PortNotFound, "COM3: the port could not be opened.")]
    [InlineData(LinkOpenFailure.PortInUse, "COM3: the port is in use by another program.")]
    [InlineData(LinkOpenFailure.Refused, "COM3: refused. The device may be in UDP mode or use another port, or another program is connected to it.")]
    [InlineData(LinkOpenFailure.TimedOut, "COM3: no answer. Check the address and the network.")]
    [InlineData(LinkOpenFailure.Unreachable, "COM3: the address cannot be reached. Check the network.")]
    [InlineData(LinkOpenFailure.Other, "COM3: the link could not be opened.")]
    public async Task Connect_LinkThatDoesNotOpen_TellsWhy(LinkOpenFailure failure, string message)
    {
        ConnectionViewModel vm = Create(new FakeConnector(_ => throw new LinkOpenException(failure, "detail")));

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Empty(_sessions);
        Assert.Equal(ConnectionStatusKind.Error, vm.StatusKind);
        Assert.Equal(message, vm.StatusText);
        Assert.Empty(_dialogs.Notices);
        Assert.Equal(SettingsLoadStatus.Missing, LoadStatus());
    }

    [Fact]
    public async Task Connect_DeviceThatDoesNotAnswer_SaysSo()
    {
        var device = SimulatedDevice.Provisioned();
        device.Responding = false;
        ConnectionViewModel vm = Create(device, out _);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Empty(_sessions);
        Assert.Equal("COM3: the device did not answer.", vm.StatusText);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public async Task Connect_FailureAfterTheFirstAnswer_NamesTheStep()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "GetOperationMode"
            ? new DeviceException(DeviceFailure.Timeout, SimulatedDevice.CommandOperationMode, "timeout")
            : null;
        ConnectionViewModel vm = Create(device, out _);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal("COM3: communication failed (GetOperationMode).", vm.StatusText);
    }

    [Fact]
    public async Task Connect_DeviceWithoutFactoryData_IsRefusedWithTheManufacturerNotice()
    {
        var device = SimulatedDevice.NotProvisioned();
        ConnectionViewModel vm = Create(device, out _);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Empty(_sessions);
        Assert.Equal("Connection refused.", vm.StatusText);
        Assert.Equal(ConnectionStatusKind.Error, vm.StatusKind);
        (string title, string message) = Assert.Single(_dialogs.Notices);
        Assert.Equal("Connection refused", title);
        Assert.Contains("This model is not supported.", message);
        Assert.Contains("Please contact the manufacturer.", message);
        Assert.True(device.IsDisposed);
        Assert.Equal(SettingsLoadStatus.Missing, LoadStatus());
    }

    [Fact]
    public async Task Connect_UserMode_Bootloader_IsRefused()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Bootloader(), out _);

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Empty(_sessions);
        Assert.Contains("cannot be used with this program", Assert.Single(_dialogs.Notices).Message);
    }

    // ---- Admin Mode ----

    [Fact]
    public async Task ConnectAdmin_WithTheKey_ConnectsInAdminMode()
    {
        var device = SimulatedDevice.Provisioned();
        ConnectionViewModel vm = Create(device, out _);
        _dialogs.KeyText = "SIM-MASTER-KEY";

        await vm.ConnectAdminAsync();

        DeviceSession session = Assert.Single(_sessions);
        Assert.Equal(AccessMode.Admin, session.Mode);
        Assert.True(device.Unlocked);
        Assert.Equal(1, _dialogs.KeyAsked);
        Assert.Equal("Connected to COM3.", vm.StatusText);
    }

    [Fact]
    public async Task ConnectAdmin_Cancelled_DoesNothing()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out FakeConnector connector);
        _dialogs.KeyText = null;

        await vm.ConnectAdminAsync();

        Assert.Empty(connector.Opened);
        Assert.Equal("Ready", vm.StatusText);
        Assert.Equal(ConnectionStatusKind.Idle, vm.StatusKind);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("한글로 쓴 키")]
    public async Task ConnectAdmin_TextThatIsNotAKey_IsNotSent(string text)
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out FakeConnector connector);
        _dialogs.KeyText = text;

        await vm.ConnectAdminAsync();

        Assert.Empty(connector.Opened);
        Assert.Equal("The key must be 4 to 32 characters.", vm.StatusText);
    }

    [Fact]
    public async Task ConnectAdmin_InputIsCheckedBeforeTheKeyIsAsked()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out _);
        vm.IsUdp = true;
        vm.PortText = "0";
        _dialogs.KeyText = "SIM-MASTER-KEY";

        await vm.ConnectAdminAsync();

        Assert.Equal(0, _dialogs.KeyAsked);
        Assert.Equal("Enter a port of 1 to 65535.", vm.StatusText);
    }

    [Fact]
    public async Task ConnectAdmin_WrongKey_IsRefusedWithTheRecoveryHint()
    {
        var device = SimulatedDevice.Provisioned();
        ConnectionViewModel vm = Create(device, out _);
        _dialogs.KeyText = "WRONG-KEY-TEXT";

        await vm.ConnectAdminAsync();

        Assert.Empty(_sessions);
        string message = Assert.Single(_dialogs.Notices).Message;
        Assert.Contains("did not accept the key", message);
        Assert.Contains("recovery mode accepts the master key only", message);
        Assert.DoesNotContain("WRONG-KEY-TEXT", message + vm.StatusText);
        Assert.True(device.IsDisposed);
    }

    [Fact]
    public async Task ConnectAdmin_OldApplication_TellsTheVersions()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.OldApplication(), out _);
        _dialogs.KeyText = "SIM-MASTER-KEY";

        await vm.ConnectAdminAsync();

        string message = Assert.Single(_dialogs.Notices).Message;
        Assert.Contains("v00.09.13", message);
        Assert.Contains("v00.09.14 or later", message);
    }

    [Fact]
    public async Task ConnectAdmin_Bootloader_Connects()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Bootloader(), out _);
        _dialogs.KeyText = "SIM-MASTER-KEY";

        await vm.ConnectAdminAsync();

        Assert.Equal(DeviceState.Bootloader, Assert.Single(_sessions).State);
    }

    [Fact]
    public async Task SettingsFile_NeverHoldsTheKey()
    {
        ConnectionViewModel vm = Create(SimulatedDevice.Provisioned(), out _);
        _dialogs.KeyText = "SIM-MASTER-KEY";

        await vm.ConnectAdminAsync();

        Assert.Single(_sessions);
        string text = File.ReadAllText(_temp.Store.Path);
        Assert.DoesNotContain("SIM-MASTER-KEY", text);
        Assert.DoesNotContain("admin", text, StringComparison.OrdinalIgnoreCase);
    }

    private SettingsLoadStatus LoadStatus()
    {
        _temp.Store.Load(out SettingsLoadStatus status);
        return status;
    }
}
