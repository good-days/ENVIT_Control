using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Settings;
using ENVIT_Control.Localization;
using ENVIT_Control.Services;

namespace ENVIT_Control.ViewModels;

/// <summary>What the status bar of the Connection Window shows.</summary>
public enum ConnectionStatusKind
{
    Idle,
    Busy,
    Connected,
    Error,
}

/// <summary>
/// Connection Window (Plan section 7.1, Instruction v00.00.05 section 4): serial port or Ethernet address, Connect
/// for User Mode, and the connection in Admin Mode after the icon was held and a key was typed (Plan section 6.2).
/// </summary>
public partial class ConnectionViewModel : ObservableObject
{
    private readonly IDeviceConnector _links;
    private readonly SessionConnector _sessions;
    private readonly ConnectionSettingsStore _store;
    private readonly IConnectionDialogs _dialogs;
    private readonly Loc _loc = Loc.Instance;
    private ConnectionSettings _settings;

    public ConnectionViewModel(IDeviceConnector links, SessionConnector sessions, ConnectionSettingsStore store, IConnectionDialogs dialogs)
    {
        _links = links;
        _sessions = sessions;
        _store = store;
        _dialogs = dialogs;

        _settings = store.Load(out _);
        _kind = _settings.Kind;
        string[] parts = _settings.Address.Split('.');
        _ip1 = parts[0];
        _ip2 = parts[1];
        _ip3 = parts[2];
        _ip4 = parts[3];
        _portText = _settings.Port.ToString(CultureInfo.InvariantCulture);
        _statusText = _loc[StringKeys.ConnStatusIdle];
        RefreshPorts(_settings.SerialPort);
    }

    /// <summary>Window title: product name and version.</summary>
    public string Title { get; } = ToolInfo.Title;

    public ObservableCollection<string> PortNames { get; } = [];

    /// <summary>Raised on the calling context when a device is connected. The receiver owns the session.</summary>
    public event EventHandler<DeviceSession>? Connected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSerial), nameof(IsUdp), nameof(IsTcp), nameof(IsEthernet))]
    private LinkKind _kind;

    [ObservableProperty]
    private string? _selectedPort;

    [ObservableProperty]
    private string _ip1;

    [ObservableProperty]
    private string _ip2;

    [ObservableProperty]
    private string _ip3;

    [ObservableProperty]
    private string _ip4;

    [ObservableProperty]
    private string _portText;

    [ObservableProperty]
    private string _statusText;

    [ObservableProperty]
    private ConnectionStatusKind _statusKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(RefreshPortsCommand))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    public bool IsSerial
    {
        get => Kind == LinkKind.Serial;
        set => Select(value, LinkKind.Serial);
    }

    public bool IsUdp
    {
        get => Kind == LinkKind.Udp;
        set => Select(value, LinkKind.Udp);
    }

    public bool IsTcp
    {
        get => Kind == LinkKind.Tcp;
        set => Select(value, LinkKind.Tcp);
    }

    public bool IsEthernet => Kind != LinkKind.Serial;

    /// <summary>Reads the serial ports of the PC again. The chosen port stays chosen while it exists.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void RefreshPorts() => RefreshPorts(SelectedPort);

    /// <summary>Connect button: User Mode.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ConnectAsync() => ConnectAsync(AccessMode.User);

    /// <summary>Icon held for three seconds: asks for the key and connects in Admin Mode.</summary>
    public Task ConnectAdminAsync() => ConnectAsync(AccessMode.Admin);

    private async Task ConnectAsync(AccessMode mode)
    {
        if (IsBusy)
        {
            return;
        }

        if (!TryReadLink(out LinkSettings? link, out string? problem))
        {
            SetStatus(ConnectionStatusKind.Error, problem);
            return;
        }

        byte[]? key = null;
        if (mode == AccessMode.Admin)
        {
            string? text = _dialogs.AskAdminKey();
            if (text is null)
            {
                return;     // cancelled: nothing changes
            }

            key = AdminKeyText.ToKey(text);
            if (key is null)
            {
                SetStatus(ConnectionStatusKind.Error, _loc[StringKeys.KeyInvalid]);
                return;
            }
        }

        IsBusy = true;
        SetStatus(ConnectionStatusKind.Busy, _loc.Format(StringKeys.ConnStatusConnecting, link.DisplayName));
        ConnectOutcome outcome;
        try
        {
            outcome = await Task.Run(() => _sessions.Connect(link, mode, key));
        }
        finally
        {
            if (key is not null)
            {
                Array.Clear(key);       // the key is not kept after the unlock (Plan D6, section 6.2)
            }

            IsBusy = false;
        }

        Report(link, outcome);
    }

    private void Report(LinkSettings link, ConnectOutcome outcome)
    {
        string name = link.DisplayName;
        if (outcome.LinkError is { } linkError)
        {
            string key = linkError.Failure switch
            {
                LinkOpenFailure.PortNotFound => StringKeys.ConnFailPortNotFound,
                LinkOpenFailure.PortInUse => StringKeys.ConnFailPortInUse,
                LinkOpenFailure.Refused => StringKeys.ConnFailTcpRefused,
                LinkOpenFailure.TimedOut => StringKeys.ConnFailTcpTimedOut,
                LinkOpenFailure.Unreachable => StringKeys.ConnFailUnreachable,
                _ => StringKeys.ConnFailOther,
            };
            SetStatus(ConnectionStatusKind.Error, _loc.Format(key, name));
            return;
        }

        ConnectResult result = outcome.Result!;
        switch (result.Status)
        {
            case ConnectStatus.Connected when outcome.Session is { } session:
                _settings = _settings.With(link);
                _store.Save(_settings);     // a failed save does not stop the connection
                SetStatus(ConnectionStatusKind.Connected, _loc.Format(StringKeys.ConnStatusConnected, name));
                Connected?.Invoke(this, session);
                break;

            case ConnectStatus.Refused:
                SetStatus(ConnectionStatusKind.Error, _loc[StringKeys.ConnStatusRefused]);
                _dialogs.ShowNotice(_loc[StringKeys.ConnRefusedTitle], RefusalText(result));
                break;

            default:
                bool silent = result.FailedStep == ConnectionSequence.StepVersion && result.Error is { IsLinkLoss: true };
                SetStatus(ConnectionStatusKind.Error, silent
                    ? _loc.Format(StringKeys.ConnFailNoResponse, name)
                    : _loc.Format(StringKeys.ConnFailCommunication, name, result.FailedStep));
                break;
        }
    }

    private string RefusalText(ConnectResult result) => result.Refusal switch
    {
        RefusalReason.NotProvisioned => _loc[StringKeys.ConnRefusedNotProvisioned],
        RefusalReason.FirmwareTooOld => _loc.Format(
            StringKeys.ConnRefusedFirmwareTooOld,
            ToolInfo.ToVersionText(result.FirmwareVersion ?? new Version(0, 0, 0)),
            ToolInfo.ToVersionText(DeviceInfo.MinimumFirmware)),
        RefusalReason.WrongKey => _loc[StringKeys.ConnRefusedWrongKey],
        _ => _loc[StringKeys.ConnRefusedUnsupportedFirmware],
    };

    private bool TryReadLink([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LinkSettings? link, out string? problem)
    {
        link = null;
        problem = null;
        if (Kind == LinkKind.Serial)
        {
            if (string.IsNullOrWhiteSpace(SelectedPort))
            {
                problem = _loc[StringKeys.ConnInvalidNoPort];
                return false;
            }

            link = new SerialLink(SelectedPort);
            return true;
        }

        var octets = new byte[4];
        string[] parts = [Ip1, Ip2, Ip3, Ip4];
        for (int i = 0; i < 4; i++)
        {
            if (!TryParseNumber(parts[i], 0, 255, out int octet))
            {
                problem = _loc[StringKeys.ConnInvalidAddress];
                return false;
            }

            octets[i] = (byte)octet;
        }

        if (!TryParseNumber(PortText, 1, 65535, out int port))
        {
            problem = _loc[StringKeys.ConnInvalidPort];
            return false;
        }

        link = new EthernetLink(Kind == LinkKind.Udp ? EthernetProtocol.Udp : EthernetProtocol.Tcp, new IPAddress(octets), port);
        return true;
    }

    /// <summary>Digits only: no sign, no spaces inside, no other number forms.</summary>
    private static bool TryParseNumber(string? text, int min, int max, out int value)
    {
        value = 0;
        string trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length is > 0 and <= 5 && trimmed.All(char.IsAsciiDigit)
            && int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value >= min && value <= max;
    }

    private void RefreshPorts(string? preferred)
    {
        IReadOnlyList<string> names;
        try
        {
            names = _links.GetSerialPortNames();
        }
        catch (PlatformNotSupportedException)
        {
            names = [];
        }

        PortNames.Clear();
        foreach (string name in names)
        {
            PortNames.Add(name);
        }

        SelectedPort = !string.IsNullOrEmpty(preferred) && PortNames.Contains(preferred) ? preferred : PortNames.FirstOrDefault();
    }

    private void Select(bool selected, LinkKind kind)
    {
        if (selected)
        {
            Kind = kind;
        }
    }

    private void SetStatus(ConnectionStatusKind kind, string? text)
    {
        StatusKind = kind;
        StatusText = text ?? string.Empty;
    }
}
