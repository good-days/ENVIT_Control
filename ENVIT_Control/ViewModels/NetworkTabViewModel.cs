using System.ComponentModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Settings;
using ENVIT_Control.Localization;

namespace ENVIT_Control.ViewModels;

/// <summary>
/// Network tab of the Configuration Window (Plan section 7.3, D36; Instruction v00.03.03): mode, IP address,
/// subnet mask, gateway and port of the device, and its MAC address. The values are the settings in the RAM of
/// the device; editing sends nothing, and a field that waits for Apply is marked. The values are checked with the
/// rules of the device before they can be sent.
/// </summary>
public sealed partial class NetworkTabViewModel : ObservableObject, IDisposable
{
    private readonly DeviceSession _session;
    private readonly Action<Action> _post;
    private readonly Action<MessageLevel, string> _log;
    private readonly Loc _loc = Loc.Instance;
    private NetworkSettings? _inRam;
    private NetworkStatus? _status;
    private ChoiceOption<EthernetProtocol> _mode;
    private string _addressText = string.Empty;
    private string _subnetMaskText = string.Empty;
    private string _gatewayText = string.Empty;
    private string _portText = string.Empty;
    private bool _disposed;

    /// <param name="session">The connected device.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="log">Writes a line to the Message Log.</param>
    public NetworkTabViewModel(DeviceSession session, Action<Action> post, Action<MessageLevel, string> log)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _post = post;
        _log = log;

        // UDP and TCP are names of the protocol: not translated.
        Modes =
        [
            new ChoiceOption<EthernetProtocol>(EthernetProtocol.Udp, () => "UDP"),
            new ChoiceOption<EthernetProtocol>(EthernetProtocol.Tcp, () => "TCP"),
        ];
        _mode = Modes[0];
        _loc.PropertyChanged += OnLanguageChanged;
    }

    /// <summary>The settings in the RAM of the device as last read. Null before the first read.</summary>
    public NetworkSettings? InRam => _inRam;

    /// <summary>The network state of the device as last read. Null before the first read.</summary>
    public NetworkStatus? Status => _status;

    public IReadOnlyList<ChoiceOption<EthernetProtocol>> Modes { get; }

    /// <summary>True once the settings were read: the fields show values of the device.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isLoaded;

    /// <summary>True while a request of the tab is on its way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(RevertCommand))]
    private bool _isBusy;

    /// <summary>What went wrong with the last read, for the tab. Empty when it worked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    private string _loadError = string.Empty;

    public bool HasLoadError => LoadError.Length > 0;

    /// <summary>The fields take input: values of the device are there and no request is on its way.</summary>
    public bool CanEdit => IsLoaded && !IsBusy;

    public ChoiceOption<EthernetProtocol> Mode
    {
        get => _mode;
        set
        {
            // A selection box hands over null while its items change.
            if (value is not null && SetProperty(ref _mode, value))
            {
                EditsChanged();
            }
        }
    }

    /// <summary>IPv4 address of the device, dotted.</summary>
    public string AddressText
    {
        get => _addressText;
        set
        {
            if (SetProperty(ref _addressText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    public string SubnetMaskText
    {
        get => _subnetMaskText;
        set
        {
            if (SetProperty(ref _subnetMaskText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    /// <summary>Gateway address; 0.0.0.0 means none.</summary>
    public string GatewayText
    {
        get => _gatewayText;
        set
        {
            if (SetProperty(ref _gatewayText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    /// <summary>Port of the device, 1 to 65535.</summary>
    public string PortText
    {
        get => _portText;
        set
        {
            if (SetProperty(ref _portText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    public EditState ModeState => _inRam is null || _mode.Value == _inRam.Mode ? EditState.Same : EditState.Edited;

    public EditState AddressState => AddressStateOf(_addressText, NetworkRules.IsHostAddress, _inRam?.Address);

    public EditState SubnetMaskState => AddressStateOf(_subnetMaskText, NetworkRules.IsSubnetMask, _inRam?.SubnetMask);

    public EditState GatewayState => AddressStateOf(_gatewayText, NetworkRules.IsGateway, _inRam?.Gateway);

    public EditState PortState =>
        !TickText.TryParseCount(_portText, NetworkRules.PortMin, NetworkRules.PortMax, out int port) ? EditState.Invalid
        : port == _inRam?.Port ? EditState.Same
        : EditState.Edited;

    /// <summary>True when a field differs from the settings of the device, valid or not.</summary>
    public bool HasEdits =>
        IsLoaded && (ModeState != EditState.Same || AddressState != EditState.Same || SubnetMaskState != EditState.Same
            || GatewayState != EditState.Same || PortState != EditState.Same);

    /// <summary>MAC address in use and where it comes from. Read only (Plan section 7.3).</summary>
    public string MacText => _status is null
        ? string.Empty
        : _loc.Format(_status.MacIsSet ? StringKeys.NetMacSet : StringKeys.NetMacFromId, _status.MacAddress);

    /// <summary>True when the settings in RAM are not the ones in use: they wait for Apply or Save.</summary>
    public bool IsPending => _status?.Pending == true;

    /// <summary>"In use now: UDP 192.168.0.100:1000, subnet mask 255.255.255.0, gateway none".</summary>
    public string InUseText => _status is null ? string.Empty : _loc.Format(
        StringKeys.NetInUse,
        Protocol(_status.InUse.Mode), _status.InUse.Address, _status.InUse.Port, _status.InUse.SubnetMask,
        NetworkRules.IsNone(_status.InUse.Gateway) ? _loc[StringKeys.NetGatewayNone] : _status.InUse.Gateway.ToString());

    /// <summary>State of the Ethernet cable and controller of the device.</summary>
    public string CableText => _status is null ? string.Empty
        : !_status.Ready ? _loc[StringKeys.NetNotReady]
        : _loc[_status.LinkUp ? StringKeys.NetCableUp : StringKeys.NetCableDown];

    private bool CanRead => !IsBusy;

    private bool CanRevert => !IsBusy && HasEdits;

    /// <summary>Reads the settings when the tab is shown for the first time. A failure stays on the tab.</summary>
    public Task LoadAsync() => IsLoaded || IsBusy ? Task.CompletedTask : ReadFromDeviceAsync(tell: false);

    /// <summary>Read: asks the device for its settings and shows them. Fields that wait for Apply are replaced.</summary>
    [RelayCommand(CanExecute = nameof(CanRead))]
    private Task ReadAsync() => ReadFromDeviceAsync(tell: true);

    /// <summary>Revert: puts the settings of the device as last read back. Nothing is sent.</summary>
    [RelayCommand(CanExecute = nameof(CanRevert))]
    private void Revert()
    {
        if (_inRam is not null && _status is not null)
        {
            Show(new NetworkState(_inRam, _status), discardEdits: true);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.PropertyChanged -= OnLanguageChanged;
    }

    /// <summary>The settings on the screen. False while a field is not valid.</summary>
    internal bool TryRead(out NetworkSettings wanted)
    {
        bool valid = ConnectionSettings.TryParseAddress(_addressText.Trim(), out IPAddress address);
        valid &= ConnectionSettings.TryParseAddress(_subnetMaskText.Trim(), out IPAddress mask);
        valid &= ConnectionSettings.TryParseAddress(_gatewayText.Trim(), out IPAddress gateway);
        valid &= TickText.TryParseCount(_portText, NetworkRules.PortMin, NetworkRules.PortMax, out int port);
        wanted = new NetworkSettings(_mode.Value, port, address, mask, gateway);
        return valid && wanted.IsValid;
    }

    /// <summary>
    /// Shows what the device has. A field the user has changed and not sent stays as typed, unless
    /// <paramref name="discardEdits"/> says otherwise.
    /// </summary>
    internal void Show(NetworkState state, bool discardEdits)
    {
        bool keepMode = !discardEdits && IsLoaded && ModeState != EditState.Same;
        bool keepAddress = !discardEdits && IsLoaded && AddressState != EditState.Same;
        bool keepMask = !discardEdits && IsLoaded && SubnetMaskState != EditState.Same;
        bool keepGateway = !discardEdits && IsLoaded && GatewayState != EditState.Same;
        bool keepPort = !discardEdits && IsLoaded && PortState != EditState.Same;

        _inRam = state.InRam;
        _status = state.Status;
        if (!keepMode)
        {
            _mode = Modes.First(m => m.Value == state.InRam.Mode);
        }

        if (!keepAddress)
        {
            _addressText = state.InRam.Address.ToString();
        }

        if (!keepMask)
        {
            _subnetMaskText = state.InRam.SubnetMask.ToString();
        }

        if (!keepGateway)
        {
            _gatewayText = state.InRam.Gateway.ToString();
        }

        if (!keepPort)
        {
            _portText = state.InRam.Port.ToString(CultureInfo.InvariantCulture);
        }

        IsLoaded = true;
        LoadError = string.Empty;
        OnPropertyChanged(nameof(InRam));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(SubnetMaskText));
        OnPropertyChanged(nameof(GatewayText));
        OnPropertyChanged(nameof(PortText));
        OnPropertyChanged(nameof(MacText));
        OnPropertyChanged(nameof(IsPending));
        OnPropertyChanged(nameof(InUseText));
        OnPropertyChanged(nameof(CableText));
        EditsChanged();
    }

    private async Task ReadFromDeviceAsync(bool tell)
    {
        IsBusy = true;
        try
        {
            Show(await _session.ReadNetworkAsync(), discardEdits: true);
            if (tell)
            {
                _log(MessageLevel.Info, _loc[StringKeys.MsgNetworkRead]);
            }
        }
        catch (DeviceException ex)
        {
            // What is on the screen stays, edits included. A lost link is told once by the Main Window.
            if (!IsLoaded)
            {
                LoadError = _loc[StringKeys.NetLoadFailed];
            }

            if (!_session.IsLinkLost)
            {
                _log(MessageLevel.Warning, _loc.Format(StringKeys.MsgNetworkReadFailed, FailureText.Of(ex)));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void EditsChanged()
    {
        OnPropertyChanged(nameof(ModeState));
        OnPropertyChanged(nameof(AddressState));
        OnPropertyChanged(nameof(SubnetMaskState));
        OnPropertyChanged(nameof(GatewayState));
        OnPropertyChanged(nameof(PortState));
        OnPropertyChanged(nameof(HasEdits));
        ReadCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
    }

    // ---- language: UI thread ----

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Loc.IndexerName)
        {
            return;
        }

        OnPropertyChanged(nameof(MacText));
        OnPropertyChanged(nameof(InUseText));
        OnPropertyChanged(nameof(CableText));
        if (HasLoadError)
        {
            LoadError = _loc[StringKeys.NetLoadFailed];
        }
    }

    /// <summary>State of an address field: a dotted IPv4 address the device takes for this field.</summary>
    private static EditState AddressStateOf(string text, Func<IPAddress?, bool> rule, IPAddress? device) =>
        !ConnectionSettings.TryParseAddress(text.Trim(), out IPAddress address) || !rule(address) ? EditState.Invalid
        : address.Equals(device) ? EditState.Same
        : EditState.Edited;

    private static string Protocol(EthernetProtocol mode) => mode == EthernetProtocol.Tcp ? "TCP" : "UDP";
}
