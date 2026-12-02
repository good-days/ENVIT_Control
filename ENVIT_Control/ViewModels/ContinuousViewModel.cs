using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Localization;

namespace ENVIT_Control.ViewModels;

/// <summary>
/// Sends the newest value only (Plan D26): while a request is on its way, later values replace each other and one
/// request follows with the last of them. A slider that is dragged does not queue a request per step.
/// </summary>
internal sealed class LatestValueSender<TResult>(Func<int, Task<TResult>> send, Action<TResult> applied, Action<DeviceException> failed)
{
    private int? _pending;
    private Task _running = Task.CompletedTask;

    /// <summary>True while a value is on its way or waits.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Completes when nothing is on its way and nothing waits.</summary>
    public Task WhenIdle => _running;

    public void Post(int value)
    {
        _pending = value;
        if (!IsBusy)
        {
            IsBusy = true;
            _running = RunAsync();
        }
    }

    private async Task RunAsync()
    {
        try
        {
            while (_pending is { } value)
            {
                _pending = null;
                try
                {
                    TResult result = await send(value);
                    if (_pending is null)
                    {
                        applied(result);        // the answer of the last value: this is what the device uses
                    }
                }
                catch (DeviceException ex)
                {
                    _pending = null;            // a rejected value is not followed by a queued one
                    failed(ex);
                }
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>Words for a failed request (Plan section 7.2).</summary>
internal static class FailureText
{
    public static string Of(DeviceException ex)
    {
        Loc loc = Loc.Instance;
        return ex.Failure switch
        {
            DeviceFailure.Rejected => ex.RejectCode switch
            {
                RejectCode.Range => loc[StringKeys.ReasonRange],
                RejectCode.State => loc[StringKeys.ReasonState],
                RejectCode.Unsupported => loc[StringKeys.ReasonUnsupported],
                RejectCode.Fail => loc[StringKeys.ReasonFail],
                _ => loc.Format(StringKeys.ReasonRejected, (int)ex.RejectCode),
            },
            DeviceFailure.Response => loc[StringKeys.ReasonBadAnswer],
            _ => loc[StringKeys.ReasonNoAnswer],
        };
    }
}

/// <summary>Words for the PSU state of a channel (Plan D11, Instruction v00.01.04 section 3).</summary>
internal static class HealthText
{
    public static string Of(ChannelHealth health, PsuAbnormal abnormal)
    {
        Loc loc = Loc.Instance;
        return health.Issue switch
        {
            ChannelIssue.DeviceAbnormal => Of(abnormal),
            ChannelIssue.NotUsable => loc[StringKeys.HealthNotUsable],
            ChannelIssue.Lost => loc[StringKeys.HealthLost],
            ChannelIssue.WriteError => loc.Format(StringKeys.HealthWriteError, health.Error),
            ChannelIssue.VerifyRunning => loc[StringKeys.HealthVerifyRunning],
            ChannelIssue.ModuleWarning => loc[StringKeys.HealthModuleWarning],
            _ => string.Empty,
        };
    }

    public static string Of(PsuAbnormal abnormal) => Loc.Instance[abnormal switch
    {
        PsuAbnormal.Verify => StringKeys.HealthAbnormalVerify,
        PsuAbnormal.EmergencyStop => StringKeys.HealthAbnormalEmergencyStop,
        PsuAbnormal.Bus => StringKeys.HealthAbnormalBus,
        _ => StringKeys.HealthAbnormalUpdate,
    }];
}

/// <summary>One LED channel of the Continuous area: brightness and on / off (Plan D25, D26).</summary>
public partial class ContinuousChannelViewModel : ObservableObject
{
    private readonly ContinuousViewModel _owner;
    private readonly LatestValueSender<int> _sender;
    private int _brightness;
    private string _brightnessText;

    internal ContinuousChannelViewModel(ContinuousViewModel owner, int channel, string label, int brightness, int maximum)
    {
        _owner = owner;
        Channel = channel;
        Label = label;
        Maximum = maximum;
        _brightness = brightness;
        _brightnessText = Text(brightness);
        _sender = new LatestValueSender<int>(
            value => owner.Session.SetBrightnessAsync(channel, value),
            Show,
            ex =>
            {
                // The screen shows what the device uses (Plan section 5.2, principle 4).
                Show(owner.Session.Brightness.ElementAtOrDefault(channel));
                owner.ReportFailure(StringKeys.MsgBrightnessRejected, Label, ex);
            });
    }

    /// <summary>Channel, 0 based.</summary>
    public int Channel { get; }

    /// <summary>"CH 1".</summary>
    public string Label { get; }

    /// <summary>Brightness maximum of the device.</summary>
    public int Maximum { get; }

    /// <summary>Slider: every change is sent, the newest value only while a request is on its way.</summary>
    public int Brightness
    {
        get => _brightness;
        set
        {
            int clamped = Math.Clamp(value, 0, Maximum);
            if (clamped == _brightness)
            {
                return;
            }

            Show(clamped);
            _sender.Post(clamped);
        }
    }

    /// <summary>Number box: sent when the text is committed (Enter or leaving the box).</summary>
    public string BrightnessText
    {
        get => _brightnessText;
        set
        {
            string text = value?.Trim() ?? string.Empty;
            if (text.Length is > 0 and <= 5 && text.All(char.IsAsciiDigit)
                && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number <= Maximum)
            {
                _brightnessText = Text(number);
                OnPropertyChanged();
                Brightness = number;
                return;
            }

            // Not a brightness: the box goes back to the value in use.
            _brightnessText = Text(_brightness);
            OnPropertyChanged();
            _owner.Log(MessageLevel.Warning, Loc.Instance.Format(StringKeys.MsgBrightnessInvalid, Label, Maximum));
        }
    }

    /// <summary>The output is requested on: the state of the On button.</summary>
    [ObservableProperty]
    private bool _isRequested;

    /// <summary>The output is on: the lamp.</summary>
    [ObservableProperty]
    private bool _isOn;

    /// <summary>PSU state of the channel: the mark next to the name (Plan D11). Shown only; nothing is operated
    /// from it.</summary>
    [ObservableProperty]
    private ChannelCondition _condition;

    /// <summary>What the mark means, for its tool tip. Empty when the channel is normal.</summary>
    [ObservableProperty]
    private string _conditionText = string.Empty;

    /// <summary>The state of the channel itself that was last written to the Message Log.</summary>
    internal ChannelHealth LoggedHealth { get; set; } = ChannelHealth.Normal;

    /// <summary>True while a brightness of this channel is on its way: values of the device do not overwrite what
    /// the user is setting.</summary>
    internal bool IsSending => _sender.IsBusy;

    internal Task WhenIdle => _sender.WhenIdle;

    /// <summary>On button: asks for the other state. The button shows what the device answers.</summary>
    [RelayCommand]
    private Task ToggleOutputAsync() => _owner.SwitchAsync(this, !IsRequested);

    /// <summary>Shows a brightness without sending it.</summary>
    internal void Show(int brightness)
    {
        _brightness = brightness;
        _brightnessText = Text(brightness);
        OnPropertyChanged(nameof(Brightness));
        OnPropertyChanged(nameof(BrightnessText));
    }

    internal void Show(OutputMask outputs)
    {
        IsRequested = outputs.IsRequested(Channel);
        IsOn = outputs.IsOn(Channel);
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Continuous area of the Main Window (Plan section 7.2, D20, D25 to D27; Instruction v00.01.02): one row per LED
/// channel and a row for all channels. What is shown is what the device answered; a rejected request puts the
/// device's value back and writes the cause to the Message Log.
/// </summary>
public partial class ContinuousViewModel : ObservableObject, IDisposable
{
    private readonly Action<Action> _post;
    private readonly Action<MessageLevel, string> _log;
    private readonly LatestValueSender<IReadOnlyList<int>> _allSender;
    private readonly Loc _loc = Loc.Instance;
    private int _allBrightness;
    private string _allBrightnessText = "0";
    private (PsuAbnormal Abnormal, bool Verifying) _loggedDevice;
    private bool _disposed;

    /// <param name="session">The connected device.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="log">Writes a line to the Message Log.</param>
    public ContinuousViewModel(DeviceSession session, Action<Action> post, Action<MessageLevel, string> log)
    {
        Session = session;
        _post = post;
        _log = log;
        Maximum = session.Info?.BrightnessMax ?? 0;

        IReadOnlyList<int> brightness = session.Brightness;
        OutputMask outputs = session.Status?.Outputs ?? OutputMask.None;
        var channels = new List<ContinuousChannelViewModel>();
        for (int c = 0; c < (session.Info?.LedChannels ?? 0); c++)
        {
            var channel = new ContinuousChannelViewModel(
                this, c, _loc.Format(StringKeys.MainChannelLed, c + 1), brightness.ElementAtOrDefault(c), Maximum);
            channel.Show(outputs);
            channels.Add(channel);
        }

        Channels = channels;
        _allSender = new LatestValueSender<IReadOnlyList<int>>(
            session.SetBrightnessAllAsync,
            _ => ShowBrightness(force: true),
            ex =>
            {
                ShowBrightness(force: true);
                ReportFailure(StringKeys.MsgBrightnessRejected, _loc[StringKeys.MainAll], ex);
            });

        session.StatusChanged += OnStatusChanged;
        session.BrightnessChanged += OnBrightnessChanged;
        _loc.PropertyChanged += OnLanguageChanged;
        ShowHealth();       // what is not normal at connection is told once
    }

    internal DeviceSession Session { get; }

    /// <summary>Brightness maximum of the device.</summary>
    public int Maximum { get; }

    public IReadOnlyList<ContinuousChannelViewModel> Channels { get; }

    /// <summary>Slider of the All row: sets every usable channel, all or nothing (Plan D27).</summary>
    public int AllBrightness
    {
        get => _allBrightness;
        set
        {
            int clamped = Math.Clamp(value, 0, Maximum);
            if (clamped == _allBrightness)
            {
                return;
            }

            ShowAll(clamped);
            _allSender.Post(clamped);
        }
    }

    public string AllBrightnessText
    {
        get => _allBrightnessText;
        set
        {
            string text = value?.Trim() ?? string.Empty;
            if (text.Length is > 0 and <= 5 && text.All(char.IsAsciiDigit)
                && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number <= Maximum)
            {
                AllBrightness = number;
                ShowAll(_allBrightness);
                return;
            }

            ShowAll(_allBrightness);
            Log(MessageLevel.Warning, _loc.Format(StringKeys.MsgBrightnessInvalid, _loc[StringKeys.MainAll], Maximum));
        }
    }

    /// <summary>True while All On or All Off is running.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AllOnCommand), nameof(AllOffCommand))]
    private bool _isSwitchingAll;

    private bool CanSwitchAll => !IsSwitchingAll;

    /// <summary>Completes when no brightness is on its way (for tests).</summary>
    internal Task WhenIdle => Task.WhenAll([_allSender.WhenIdle, .. Channels.Select(c => c.WhenIdle)]);

    [RelayCommand(CanExecute = nameof(CanSwitchAll))]
    private Task AllOnAsync() => SwitchAllAsync(on: true);

    [RelayCommand(CanExecute = nameof(CanSwitchAll))]
    private Task AllOffAsync() => SwitchAllAsync(on: false);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Session.StatusChanged -= OnStatusChanged;
        Session.BrightnessChanged -= OnBrightnessChanged;
        _loc.PropertyChanged -= OnLanguageChanged;
    }

    internal void Log(MessageLevel level, string text) => _log(level, text);

    /// <summary>Writes why a request did not work. A lost link is told once by the Main Window, not here.</summary>
    internal void ReportFailure(string messageKey, string subject, DeviceException ex)
    {
        if (!Session.IsLinkLost)
        {
            Log(MessageLevel.Warning, _loc.Format(messageKey, subject, FailureText.Of(ex)));
        }
    }

    internal async Task SwitchAsync(ContinuousChannelViewModel channel, bool on)
    {
        try
        {
            OutputSwitch state = await Session.SetOutputAsync(channel.Channel, on);
            channel.IsRequested = state.Requested;
            channel.IsOn = state.Actual;
        }
        catch (DeviceException ex)
        {
            ShowOutputs();
            ReportFailure(on ? StringKeys.MsgOutputOnRejected : StringKeys.MsgOutputOffRejected, channel.Label, ex);
        }
    }

    /// <summary>Every channel in turn with the command of the Continuous mode (Plan D27). A channel that cannot
    /// follow does not stop the others; they are named in one line.</summary>
    private async Task SwitchAllAsync(bool on)
    {
        IsSwitchingAll = true;
        var failed = new List<string>();
        try
        {
            foreach (ContinuousChannelViewModel channel in Channels)
            {
                try
                {
                    OutputSwitch state = await Session.SetOutputAsync(channel.Channel, on);
                    channel.IsRequested = state.Requested;
                    channel.IsOn = state.Actual;
                }
                catch (DeviceException ex)
                {
                    if (ex.IsLinkLoss)
                    {
                        return;     // the link is going away: the rest would only wait for timeouts
                    }

                    failed.Add(channel.Label);
                }
            }
        }
        finally
        {
            IsSwitchingAll = false;
        }

        ShowOutputs();
        if (failed.Count > 0)
        {
            Log(MessageLevel.Warning, _loc.Format(on ? StringKeys.MsgAllOnPartly : StringKeys.MsgAllOffPartly, string.Join(", ", failed)));
        }
    }

    private void ShowAll(int value)
    {
        _allBrightness = value;
        _allBrightnessText = value.ToString(CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(AllBrightness));
        OnPropertyChanged(nameof(AllBrightnessText));
    }

    /// <summary>Shows the brightness the device uses. A channel the user is setting right now is left alone unless
    /// <paramref name="force"/> is set.</summary>
    private void ShowBrightness(bool force)
    {
        IReadOnlyList<int> brightness = Session.Brightness;
        foreach (ContinuousChannelViewModel channel in Channels)
        {
            if (force || !channel.IsSending)
            {
                channel.Show(brightness.ElementAtOrDefault(channel.Channel));
            }
        }
    }

    private void ShowOutputs()
    {
        OutputMask outputs = Session.Status?.Outputs ?? OutputMask.None;
        foreach (ContinuousChannelViewModel channel in Channels)
        {
            channel.Show(outputs);
        }
    }

    /// <summary>
    /// Marks the channels that are not normal and writes changes to the Message Log (Plan D11, section 7.2). A state
    /// of the whole device (abnormal, verification running) is written once, not once per channel; the state of a
    /// channel itself is written when it changes.
    /// </summary>
    private void ShowHealth()
    {
        DeviceStatus? status = Session.Status;
        if (status is null)
        {
            return;
        }

        PsuAbnormal abnormal = status.Psu.Abnormal;
        (PsuAbnormal Abnormal, bool Verifying) device = (abnormal, abnormal == PsuAbnormal.None && status.Psu.VerifyRunning);
        if (device != _loggedDevice)
        {
            if (device.Abnormal != PsuAbnormal.None)
            {
                Log(MessageLevel.Error, _loc.Format(StringKeys.MsgDeviceAbnormal, HealthText.Of(device.Abnormal)));
            }
            else if (device.Verifying)
            {
                Log(MessageLevel.Warning, _loc[StringKeys.MsgDeviceVerifying]);
            }
            else
            {
                Log(MessageLevel.Info, _loc[StringKeys.MsgDeviceNormal]);
            }

            _loggedDevice = device;
        }

        bool deviceWide = device.Abnormal != PsuAbnormal.None || device.Verifying;
        foreach (ContinuousChannelViewModel channel in Channels)
        {
            ChannelHealth health = ChannelHealth.Of(status, channel.Channel);
            channel.Condition = health.Condition;
            channel.ConditionText = HealthText.Of(health, abnormal);
            if (deviceWide || health == channel.LoggedHealth)
            {
                continue;
            }

            (MessageLevel level, string key) = health.Condition switch
            {
                ChannelCondition.Error => (MessageLevel.Error, StringKeys.MsgChannelError),
                ChannelCondition.Warning => (MessageLevel.Warning, StringKeys.MsgChannelWarning),
                _ => (MessageLevel.Info, StringKeys.MsgChannelNormal),
            };
            Log(level, _loc.Format(key, channel.Label, channel.ConditionText));
            channel.LoggedHealth = health;
        }
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Loc.IndexerName || _disposed || Session.Status is not { } status)
        {
            return;
        }

        // The tool tips of the marks follow the language; lines already in the log stay as written.
        foreach (ContinuousChannelViewModel channel in Channels)
        {
            channel.ConditionText = HealthText.Of(ChannelHealth.Of(status, channel.Channel), status.Psu.Abnormal);
        }
    }

    // ---- events of the session: worker thread ----

    private void OnStatusChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (!_disposed)
        {
            ShowOutputs();
            ShowHealth();
        }
    });

    private void OnBrightnessChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (!_disposed)
        {
            ShowBrightness(force: false);
        }
    });
}
