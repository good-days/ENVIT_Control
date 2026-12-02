using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Localization;
using ENVIT_Control.Services;
using ENVIT_Control.Transport;

namespace ENVIT_Control.ViewModels;

/// <summary>Why the Main Window asks to be closed.</summary>
public enum CloseReason
{
    /// <summary>The user pressed Disconnect.</summary>
    Disconnect,

    /// <summary>The device stopped answering (Plan D22).</summary>
    LinkLost,

    /// <summary>New network settings were applied and the device could not be reached again (Plan section 7.3).</summary>
    ReconnectFailed,
}

/// <summary>A place for one channel in an area. The controls of the channel come with the phase of the area.</summary>
public sealed record ChannelSlot(int Number, string Label);

/// <summary>A line of the Message Log as the screen shows it.</summary>
public sealed record MessageLine(string Time, MessageLevel Level, string Text);

/// <summary>A line of the Protocol Log as the screen shows it.</summary>
public sealed record ProtocolLine(string Time, string Direction, string Hex);

/// <summary>
/// Main Window (Plan section 7.2, Instruction v00.00.06): the frame built from what the device answered at
/// connection. What is shown or enabled comes from <see cref="SessionFeatures"/> only (Plan section 5.2,
/// principle 6). Events of the session arrive on the worker thread and are passed to the UI thread with
/// <c>post</c>.
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    public const int MessageLogCapacity = 1000;
    public const int ProtocolLogCapacity = 2000;

    private readonly DeviceSession _session;
    private readonly IConnectionDialogs _dialogs;
    private readonly Action<Action> _post;
    private readonly Loc _loc = Loc.Instance;
    private bool _closing;
    private bool _disposed;

    /// <param name="session">The connected device. The view model does not own it.</param>
    /// <param name="dialogs">Notices.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public MainViewModel(DeviceSession session, IConnectionDialogs dialogs, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(post);
        _session = session;
        _dialogs = dialogs;
        _post = post;

        DeviceInfo? info = session.Info;
        Features = session.Features;
        TriggerInputs = Slots(info?.TriggerInputs ?? 0, StringKeys.MainChannelIn);
        TriggerOutputs = Slots(info?.TriggerOutputs ?? 0, StringKeys.MainChannelOut);
        LedChannels = Slots(info?.LedChannels ?? 0, StringKeys.MainChannelLed);

        _loc.PropertyChanged += OnLanguageChanged;
        _session.OperationModeChanged += OnOperationModeChanged;
        _session.LinkLost += OnLinkLost;
        _session.LinkChanged += OnLinkChanged;
        if (Features.ProtocolLog)
        {
            // The lines of the connection are there already; later lines arrive through the event.
            foreach (ProtocolLogEntry entry in _session.ProtocolLog.Snapshot())
            {
                AddProtocolLine(entry);
            }

            _session.ProtocolLog.Added += OnProtocolLogAdded;
        }

        WriteConnectionMessages();

        // The Continuous area exists for an application; in the bootloader there is nothing to control. It writes
        // what is not normal at connection to the log, after the lines of the connection.
        if (!IsBootloader && info is not null)
        {
            Continuous = new ContinuousViewModel(session, post, AddMessage);
            // The internal trigger first: its line of a new frequency comes before what the Trigger Output area
            // tells about it.
            if (Features.InternalTrigger && session.InternalTrigger is not null)
            {
                InternalTrigger = new InternalTriggerViewModel(session, post, AddMessage);
            }

            if (session.TriggerOutputs.Count > 0)
            {
                TriggerOutput = new TriggerOutputViewModel(session, post, AddMessage);
            }

            Configuration = new ConfigurationViewModel(session, post, AddMessage, dialogs);
            Configuration.ConnectionEnded += OnConnectionEnded;
        }
    }

    /// <summary>Window title: product name and version (not translated).</summary>
    public string Title { get; } = ToolInfo.Title;

    /// <summary>Version of the protocol DLL in use, for example "0.10.1".</summary>
    public string ProtocolVersionText { get; } = ProtocolLibrary.VersionText;

    public SessionFeatures Features { get; }

    public bool IsAdmin => _session.Mode == AccessMode.Admin;

    public bool IsBootloader => _session.State == DeviceState.Bootloader;

    /// <summary>Name of the link, for example "COM10".</summary>
    public string LinkText => _session.Link.DisplayName;

    /// <summary>Top bar: "Model name (application version)"; "Bootloader (version)" in the recovery mode.</summary>
    public string DeviceTitle => _loc.Format(
        StringKeys.MainDeviceTitle,
        IsBootloader || _session.Info is null ? _loc[StringKeys.MainBootloader] : _session.Info.ModelName,
        ToolInfo.ToVersionText(_session.FirmwareVersion));

    public string ModeText => _loc[IsAdmin ? StringKeys.MainModeAdmin : StringKeys.MainModeUser];

    /// <summary>"LED Control (current mode)".</summary>
    public string LedControlHeader => _loc.Format(StringKeys.MainLedControl, OperationModeText);

    public string OperationModeText => _session.OperationMode switch
    {
        OperationMode.Continuous => _loc[StringKeys.MainContinuous],
        OperationMode.Strobe => _loc[StringKeys.MainStrobe],
        OperationMode.Sequential => _loc[StringKeys.MainSequential],
        _ => "-",
    };

    /// <summary>Text over an area that cannot be used (Plan D23).</summary>
    public string UnavailableText => _loc[IsBootloader ? StringKeys.MainNotAvailableInRecovery : StringKeys.MainNotSupported];

    // One slot per channel the device has (Plan D9).
    public IReadOnlyList<ChannelSlot> TriggerInputs { get; }

    public IReadOnlyList<ChannelSlot> TriggerOutputs { get; }

    public IReadOnlyList<ChannelSlot> LedChannels { get; }

    /// <summary>Continuous area: brightness and on / off of the LED channels. Null in the bootloader state.</summary>
    public ContinuousViewModel? Continuous { get; }

    /// <summary>Trigger Output area: the settings of the Trigger Outputs. Null in the bootloader state and for a
    /// device without Trigger Output.</summary>
    public TriggerOutputViewModel? TriggerOutput { get; }

    /// <summary>Internal trigger of the Trigger header: the frequency, in both modes (Plan D10). Null in the
    /// bootloader state and for a device without Trigger Output.</summary>
    public InternalTriggerViewModel? InternalTrigger { get; }

    /// <summary>Configuration Window (Plan section 7.3). Null in the bootloader state: its Update tab comes with
    /// Phase 6, and until then the Configuration button is off there.</summary>
    public ConfigurationViewModel? Configuration { get; }

    /// <summary>
    /// The link the Connection Window should start with after this window closed: set when new network settings
    /// were applied and the device could not be reached again (Plan section 7.3, D24). Null otherwise.
    /// </summary>
    public LinkSettings? NextLink { get; private set; }

    /// <summary>Raised when the Configuration Window should be shown. The view opens it once and brings it to the
    /// front after that; it is used together with the Main Window (Plan D34).</summary>
    public event EventHandler? ConfigurationRequested;

    public ObservableCollection<MessageLine> Messages { get; } = [];

    public ObservableCollection<ProtocolLine> ProtocolLines { get; } = [];

    /// <summary>The newest message, shown in the log bar while the log is closed.</summary>
    [ObservableProperty]
    private string _lastMessage = string.Empty;

    [ObservableProperty]
    private bool _isLogExpanded;

    /// <summary>True while the screen is in Korean. Changed in Admin Mode only (Plan D17).</summary>
    public bool IsKorean
    {
        get => _loc.Language == Loc.Korean;
        set
        {
            if (Features.LanguageSwitch)
            {
                _loc.SetLanguage(value ? Loc.Korean : Loc.English);
            }
        }
    }

    /// <summary>Raised on the UI thread when the window should close and the connection end.</summary>
    public event EventHandler<CloseReason>? CloseRequested;

    /// <summary>Starts the periodic read of the session. Call it after the window is shown.</summary>
    public void Start() => _session.Start();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Disconnect() => RequestClose(CloseReason.Disconnect);

    [RelayCommand]
    private void ToggleLog() => IsLogExpanded = !IsLogExpanded;

    /// <summary>True while the device saves its user data: the window does not take other input (Plan section 4.4).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(DataSaveCommand), nameof(DisconnectCommand), nameof(OpenConfigurationCommand))]
    private bool _isSaving;

    public bool IsIdle => !IsSaving;

    private bool CanSave => Features.DataSave && !IsSaving;

    /// <summary>
    /// Data Save (Plan D28): after a confirmation the device saves its whole user data, which takes up to about 4 s.
    /// The result goes to the Message Log; a failure is also shown as a notice.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task DataSaveAsync()
    {
        if (!_dialogs.Confirm(_loc[StringKeys.SaveConfirmTitle], _loc[StringKeys.SaveConfirmMessage]))
        {
            return;
        }

        IsSaving = true;
        try
        {
            await _session.SaveUserDataAsync();
            AddMessage(MessageLevel.Info, _loc[StringKeys.MsgSaved]);
        }
        catch (DeviceException ex)
        {
            if (!_session.IsLinkLost)
            {
                string text = _loc.Format(StringKeys.MsgSaveFailed, FailureText.Of(ex));
                AddMessage(MessageLevel.Error, text);
                _dialogs.ShowNotice(_loc[StringKeys.SaveConfirmTitle], text);
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    private bool CanOpenConfiguration => Configuration?.HasAvailableTab == true && !IsSaving;

    /// <summary>Configuration button of the top bar: shows the Configuration Window.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenConfiguration))]
    private void OpenConfiguration() => ConfigurationRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Continuous?.Dispose();
        TriggerOutput?.Dispose();
        InternalTrigger?.Dispose();
        if (Configuration is not null)
        {
            Configuration.ConnectionEnded -= OnConnectionEnded;
            Configuration.Dispose();
        }
        _loc.PropertyChanged -= OnLanguageChanged;
        _session.OperationModeChanged -= OnOperationModeChanged;
        _session.LinkLost -= OnLinkLost;
        _session.LinkChanged -= OnLinkChanged;
        _session.ProtocolLog.Added -= OnProtocolLogAdded;
    }

    private void RequestClose(CloseReason reason)
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        CloseRequested?.Invoke(this, reason);
    }

    private void WriteConnectionMessages()
    {
        AddMessage(MessageLevel.Info, _loc.Format(StringKeys.MsgConnected, LinkText, ModeText));
        if (IsBootloader || _session.Info is not { } info)
        {
            AddMessage(MessageLevel.Warning, _loc.Format(StringKeys.MsgBootloader, ToolInfo.ToVersionText(_session.FirmwareVersion)));
        }
        else
        {
            AddMessage(MessageLevel.Info, _loc.Format(
                StringKeys.MsgDevice, info.ModelName, info.SerialNumber, ToolInfo.ToVersionText(_session.FirmwareVersion)));
            AddMessage(MessageLevel.Info, _loc.Format(
                StringKeys.MsgChannels, info.LedChannels, info.TriggerInputs, info.TriggerOutputs, info.Motors));
        }

        if (IsAdmin)
        {
            AddMessage(MessageLevel.Info, _loc.Format(StringKeys.MsgProtocol, ProtocolVersionText));
        }
    }

    private void AddMessage(MessageLevel level, string text)
    {
        if (Messages.Count >= MessageLogCapacity)
        {
            Messages.RemoveAt(0);
        }

        Messages.Add(new MessageLine(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), level, text));
        LastMessage = text;
    }

    private void AddProtocolLine(ProtocolLogEntry entry)
    {
        // A serial link hands a response over in several reads (found on the device, Instruction v00.00.06
        // section 10): received bytes that follow received bytes continue the same line.
        if (entry.Kind == DeviceTraceKind.Received && ProtocolLines.Count > 0 && ProtocolLines[^1] is { Direction: "RX" } last)
        {
            ProtocolLines[^1] = last with { Hex = last.Hex.Length == 0 ? entry.HexText : $"{last.Hex} {entry.HexText}" };
            return;
        }

        if (ProtocolLines.Count >= ProtocolLogCapacity)
        {
            ProtocolLines.RemoveAt(0);
        }

        ProtocolLines.Add(new ProtocolLine(
            entry.Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), entry.Direction, entry.HexText));
    }

    private IReadOnlyList<ChannelSlot> Slots(int count, string labelKey) =>
        [.. Enumerable.Range(1, count).Select(n => new ChannelSlot(n, _loc.Format(labelKey, n)))];

    // ---- events of the session: worker thread ----

    private void OnProtocolLogAdded(object? sender, ProtocolLogEntry entry) => _post(() =>
    {
        if (!_disposed)
        {
            AddProtocolLine(entry);
        }
    });

    private void OnOperationModeChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(OperationModeText));
        OnPropertyChanged(nameof(LedControlHeader));
        AddMessage(MessageLevel.Info, _loc.Format(StringKeys.MsgModeChanged, OperationModeText));
    });

    /// <summary>The program reached the device again over another link (changed network settings): the top bar
    /// shows the new link.</summary>
    private void OnLinkChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(LinkText));
        AddMessage(MessageLevel.Info, _loc.Format(StringKeys.MsgReconnected, LinkText));
    });

    /// <summary>
    /// The Network tab applied new settings and the device did not answer at its new address: the connection is
    /// over. The user is told once, and the Connection Window comes back with the new address filled in.
    /// </summary>
    private void OnConnectionEnded(object? sender, LinkSettings newLink) => _post(() =>
    {
        if (_disposed || _closing)
        {
            return;
        }

        NextLink = newLink;
        string text = _loc.Format(StringKeys.NetReconnectFailed, newLink.DisplayName);
        AddMessage(MessageLevel.Error, text);
        _dialogs.ShowNotice(_loc[StringKeys.NetConfirmTitle], text);
        RequestClose(CloseReason.ReconnectFailed);
    });

    private void OnLinkLost(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed || _closing)
        {
            return;
        }

        string text = _loc[StringKeys.MsgLinkLost];
        AddMessage(MessageLevel.Error, text);
        _dialogs.ShowNotice(_loc[StringKeys.MainLinkLostTitle], text);
        RequestClose(CloseReason.LinkLost);
    });

    // ---- language: UI thread ----

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Loc.IndexerName)
        {
            return;
        }

        // Texts made in C# follow the language; lines already in the logs stay as they were written.
        OnPropertyChanged(nameof(IsKorean));
        OnPropertyChanged(nameof(DeviceTitle));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(OperationModeText));
        OnPropertyChanged(nameof(LedControlHeader));
        OnPropertyChanged(nameof(UnavailableText));
    }
}
