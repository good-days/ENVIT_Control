using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Localization;

namespace ENVIT_Control.ViewModels;

/// <summary>State of a setting on the screen against the value the device uses (Plan D31).</summary>
public enum EditState
{
    /// <summary>The value of the device.</summary>
    Same,

    /// <summary>Changed on the screen and not sent yet.</summary>
    Edited,

    /// <summary>Not a value the device can take; nothing can be sent.</summary>
    Invalid,
}

/// <summary>An item of a selection box. The label follows the language.</summary>
public sealed class ChoiceOption<T>(T value, Func<string> label) : ObservableObject
{
    public T Value { get; } = value;

    public string Label => label();

    internal void Refresh() => OnPropertyChanged(nameof(Label));
}

/// <summary>
/// Times of a Trigger Output as text: the screen shows microseconds with one decimal, the device counts in 0.1 us
/// (Plan section 7.2).
/// </summary>
internal static class TickText
{
    public static string Of(long ticks) =>
        (ticks / (decimal)TriggerOutputSettings.TicksPerMicrosecond).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>Reads microseconds with at most one decimal, within <paramref name="minimum"/> ticks and 65535.</summary>
    public static bool TryParse(string? text, int minimum, out int ticks)
    {
        ticks = 0;
        string trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > 8
            || !decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal microseconds))
        {
            return false;
        }

        decimal scaled = microseconds * TriggerOutputSettings.TicksPerMicrosecond;
        if (scaled != decimal.Truncate(scaled) || scaled < minimum || scaled > TriggerOutputSettings.ValueMax)
        {
            return false;
        }

        ticks = (int)scaled;
        return true;
    }

    public static bool TryParseCount(string? text, int minimum, int maximum, out int count)
    {
        string trimmed = text?.Trim() ?? string.Empty;
        count = 0;
        return trimmed.Length is > 0 and <= 6 && trimmed.All(char.IsAsciiDigit)
            && int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out count)
            && count >= minimum && count <= maximum;
    }
}

/// <summary>
/// One Trigger Output of the Trigger Output area (Plan D30, D31; Instruction v00.02.02). The On button is sent at
/// once. The other settings are edited on the screen and sent together with Apply: the device stops a running
/// burst on every set, so nothing is sent while nothing changed.
/// </summary>
public partial class TriggerOutputChannelViewModel : ObservableObject
{
    private readonly TriggerOutputViewModel _owner;
    private TriggerOutputSettings _applied;
    private ChoiceOption<int> _source;
    private ChoiceOption<RetriggerMode> _retrigger;
    private string _delayText;
    private string _pulseText;
    private string _burstText;

    internal TriggerOutputChannelViewModel(
        TriggerOutputViewModel owner, string label, TriggerOutputSettings applied, TriggerOutputCounters counters,
        IReadOnlyList<ChoiceOption<int>> sources, IReadOnlyList<ChoiceOption<RetriggerMode>> retriggers)
    {
        Counters = counters;
        _owner = owner;
        Output = applied.Output;
        Label = label;
        Sources = sources;
        Retriggers = retriggers;
        _applied = applied;
        IsRequested = applied.On;
        _source = SourceOf(applied.Source);
        _retrigger = RetriggerOf(applied.Retrigger);
        _delayText = TickText.Of(applied.Delay);
        _pulseText = TickText.Of(applied.Pulse);
        _burstText = Count(applied.Burst);
    }

    /// <summary>Output, 0 based.</summary>
    public int Output { get; }

    /// <summary>"OUT 1".</summary>
    public string Label { get; }

    /// <summary>The settings the device uses.</summary>
    public TriggerOutputSettings Applied => _applied;

    /// <summary>True where the retrigger setting is shown: Admin Mode (Plan D33). Where it is not shown, Apply sends
    /// the retrigger policy the device has.</summary>
    public bool ShowsRetrigger => _owner.ShowsRetrigger;

    /// <summary>True where the Trigger State (counters, burst lamp, Clear) is shown: Admin Mode (Plan D33).</summary>
    public bool ShowsState => _owner.ShowsState;

    /// <summary>Internal and the trigger inputs of the device (Plan D30).</summary>
    public IReadOnlyList<ChoiceOption<int>> Sources { get; }

    public IReadOnlyList<ChoiceOption<RetriggerMode>> Retriggers { get; }

    /// <summary>The output is enabled on the device: the state of the On button.</summary>
    [ObservableProperty]
    private bool _isRequested;

    /// <summary>True while a request of this output is on its way.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(
        nameof(ApplyCommand), nameof(ReadCommand), nameof(RevertCommand), nameof(ToggleOutputCommand), nameof(ClearCountersCommand))]
    private bool _isBusy;

    /// <summary>Counters of the output as the device last answered them (Instruction v00.02.03).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLate))]
    private TriggerOutputCounters _counters;

    /// <summary>The device handled a timer late: the counter that should stay 0 is not 0.</summary>
    public bool HasLate => Counters.Late > 0;

    /// <summary>What the present settings of the device lead to, for the mark next to the name. Empty: nothing to
    /// tell.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string _notice = string.Empty;

    public bool HasNotice => Notice.Length > 0;

    public ChoiceOption<int> Source
    {
        get => _source;
        set
        {
            // A selection box hands over null while its items change.
            if (value is not null && SetProperty(ref _source, value))
            {
                EditsChanged();
            }
        }
    }

    public ChoiceOption<RetriggerMode> Retrigger
    {
        get => _retrigger;
        set
        {
            if (value is not null && SetProperty(ref _retrigger, value))
            {
                EditsChanged();
            }
        }
    }

    /// <summary>Delay in microseconds, 0.0 to 1000.0 (Plan D32).</summary>
    public string DelayText
    {
        get => _delayText;
        set
        {
            if (SetProperty(ref _delayText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    /// <summary>Pulse in microseconds, 0.1 to 1000.0 (Plan D32).</summary>
    public string PulseText
    {
        get => _pulseText;
        set
        {
            if (SetProperty(ref _pulseText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    /// <summary>Pulses per trigger, 1 to 65535.</summary>
    public string BurstText
    {
        get => _burstText;
        set
        {
            if (SetProperty(ref _burstText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    public EditState SourceState => _source.Value == _applied.Source ? EditState.Same : EditState.Edited;

    public EditState RetriggerState => _retrigger.Value == _applied.Retrigger ? EditState.Same : EditState.Edited;

    public EditState DelayState => TimeStateOf(_delayText, TriggerOutputSettings.DelayMin, _applied.Delay);

    public EditState PulseState => TimeStateOf(_pulseText, TriggerOutputSettings.PulseMin, _applied.Pulse);

    public EditState BurstState => StateOf(
        TickText.TryParseCount(_burstText, TriggerOutputSettings.BurstMin, TriggerOutputSettings.ValueMax, out int burst), burst, _applied.Burst);

    /// <summary>True when a setting on the screen differs from the device, valid or not.</summary>
    public bool HasEdits =>
        SourceState != EditState.Same || RetriggerState != EditState.Same || DelayState != EditState.Same
        || PulseState != EditState.Same || BurstState != EditState.Same;

    private bool CanApply => !IsBusy && TryRead(out TriggerOutputSettings wanted) && wanted != _applied;

    private bool CanRevert => !IsBusy && HasEdits;

    private bool CanToggle => !IsBusy;

    /// <summary>Apply: sends every setting in one request (Plan D31). Not possible while nothing changed or a
    /// value is not valid.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() =>
        TryRead(out TriggerOutputSettings wanted) && wanted != _applied ? _owner.ApplyAsync(this, wanted) : Task.CompletedTask;

    /// <summary>Read: asks the device for its present settings and shows them (Plan D33). Settings that wait for
    /// Apply are replaced by what the device answers.</summary>
    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task ReadAsync() => _owner.ReadAsync(this);

    /// <summary>Revert: puts the values of the device as last read back on the screen. Nothing is sent.</summary>
    [RelayCommand(CanExecute = nameof(CanRevert))]
    private void Revert() => Show(_applied, discardEdits: true);

    /// <summary>On button: asks for the other state at once. Settings that wait for Apply stay on the screen.</summary>
    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task ToggleOutputAsync() => _owner.SwitchAsync(this, !IsRequested);

    /// <summary>Clear: sets the counters of this output to 0 on the device. A running burst goes on.</summary>
    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task ClearCountersAsync() => _owner.ClearAsync(this);

    /// <summary>
    /// Shows what the device uses. A setting the user has changed and not sent stays as typed, unless
    /// <paramref name="discardEdits"/> says otherwise.
    /// </summary>
    internal void Show(TriggerOutputSettings device, bool discardEdits)
    {
        bool keepSource = !discardEdits && SourceState != EditState.Same;
        bool keepRetrigger = !discardEdits && RetriggerState != EditState.Same;
        bool keepDelay = !discardEdits && DelayState != EditState.Same;
        bool keepPulse = !discardEdits && PulseState != EditState.Same;
        bool keepBurst = !discardEdits && BurstState != EditState.Same;

        _applied = device;
        IsRequested = device.On;
        if (!keepSource)
        {
            _source = SourceOf(device.Source);
        }

        if (!keepRetrigger)
        {
            _retrigger = RetriggerOf(device.Retrigger);
        }

        if (!keepDelay)
        {
            _delayText = TickText.Of(device.Delay);
        }

        if (!keepPulse)
        {
            _pulseText = TickText.Of(device.Pulse);
        }

        if (!keepBurst)
        {
            _burstText = Count(device.Burst);
        }

        OnPropertyChanged(nameof(Applied));
        OnPropertyChanged(nameof(Source));
        OnPropertyChanged(nameof(Retrigger));
        OnPropertyChanged(nameof(DelayText));
        OnPropertyChanged(nameof(PulseText));
        OnPropertyChanged(nameof(BurstText));
        EditsChanged();
    }

    /// <summary>The settings on the screen with the on / off state of the device. False while a value is not valid.</summary>
    private bool TryRead(out TriggerOutputSettings wanted)
    {
        bool valid = DelayState != EditState.Invalid && PulseState != EditState.Invalid && BurstState != EditState.Invalid;
        TickText.TryParse(_delayText, TriggerOutputSettings.DelayMin, out int delay);
        TickText.TryParse(_pulseText, TriggerOutputSettings.PulseMin, out int pulse);
        TickText.TryParseCount(_burstText, TriggerOutputSettings.BurstMin, TriggerOutputSettings.ValueMax, out int burst);
        wanted = _applied with { Source = _source.Value, Retrigger = _retrigger.Value, Delay = delay, Pulse = pulse, Burst = burst };
        return valid;
    }

    private void EditsChanged()
    {
        OnPropertyChanged(nameof(SourceState));
        OnPropertyChanged(nameof(RetriggerState));
        OnPropertyChanged(nameof(DelayState));
        OnPropertyChanged(nameof(PulseState));
        OnPropertyChanged(nameof(BurstState));
        OnPropertyChanged(nameof(HasEdits));
        ApplyCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
    }

    private ChoiceOption<int> SourceOf(int source) => Sources.FirstOrDefault(o => o.Value == source) ?? Sources[0];

    private ChoiceOption<RetriggerMode> RetriggerOf(RetriggerMode mode) => Retriggers.FirstOrDefault(o => o.Value == mode) ?? Retriggers[0];

    /// <summary>
    /// State of a delay or pulse. A new value stays within 1 ms (Plan D32); a larger one the device has already is
    /// shown as it is and does not block Apply for the other settings.
    /// </summary>
    private static EditState TimeStateOf(string text, int minimum, int applied) =>
        !TickText.TryParse(text, minimum, out int ticks) ? EditState.Invalid
        : ticks == applied ? EditState.Same
        : ticks > TriggerOutputSettings.TimeLimit ? EditState.Invalid
        : EditState.Edited;

    private static EditState StateOf(bool valid, int value, int applied) =>
        !valid ? EditState.Invalid : value == applied ? EditState.Same : EditState.Edited;

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Trigger Output area of the Main Window (Plan section 7.2, D30, D31; Instruction v00.02.02): one column per
/// Trigger Output of the device. What is shown as the state of the device is what the device answered; a rejected
/// request leaves the edits on the screen and writes the cause to the Message Log.
/// </summary>
public sealed partial class TriggerOutputViewModel : ObservableObject, IDisposable
{
    private readonly Action<Action> _post;
    private readonly Action<MessageLevel, string> _log;
    private readonly Loc _loc = Loc.Instance;
    private readonly List<ChoiceOption<int>> _sources = [];
    private readonly List<ChoiceOption<RetriggerMode>> _retriggers = [];
    private bool _disposed;

    /// <param name="session">The connected device.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="log">Writes a line to the Message Log.</param>
    public TriggerOutputViewModel(DeviceSession session, Action<Action> post, Action<MessageLevel, string> log)
    {
        ArgumentNullException.ThrowIfNull(session);
        Session = session;
        _post = post;
        _log = log;

        IReadOnlyList<TriggerOutputSettings> settings = session.TriggerOutputs;

        // Internal and the trigger inputs the device has (Plan D30). A source the device uses already is listed
        // too, so that it can be shown.
        int inputs = Math.Clamp(session.Info?.TriggerInputs ?? 0, 0, TriggerOutputSettings.SourceMax);
        _sources.Add(new ChoiceOption<int>(TriggerOutputSettings.SourceInternal, () => _loc[StringKeys.TrigSourceInternal]));
        foreach (int input in Enumerable.Range(1, inputs).Union(settings.Select(s => s.Source).Where(s => s > inputs)).Order())
        {
            _sources.Add(new ChoiceOption<int>(input, () => _loc.Format(StringKeys.MainChannelIn, input)));
        }

        _retriggers.Add(new ChoiceOption<RetriggerMode>(RetriggerMode.Restart, () => _loc[StringKeys.TrigRetriggerRestart]));
        _retriggers.Add(new ChoiceOption<RetriggerMode>(RetriggerMode.Ignore, () => _loc[StringKeys.TrigRetriggerIgnore]));

        IReadOnlyList<TriggerOutputCounters> counters = session.TriggerCounters;
        Outputs = [.. settings.Select(s => new TriggerOutputChannelViewModel(
            this, _loc.Format(StringKeys.MainChannelOut, s.Output + 1), s,
            counters.ElementAtOrDefault(s.Output) ?? TriggerOutputCounters.Zero(s.Output), _sources, _retriggers))];

        session.TriggerOutputsChanged += OnDeviceChanged;
        session.InternalTriggerChanged += OnDeviceChanged;
        session.TriggerCountersChanged += OnCountersChanged;
        _loc.PropertyChanged += OnLanguageChanged;
        ShowNotices(log: true);
        foreach (TriggerOutputChannelViewModel output in Outputs.Where(o => o.HasLate))
        {
            _log(MessageLevel.Warning, _loc.Format(StringKeys.MsgCountersLate, output.Label, output.Counters.Late));
        }
    }

    internal DeviceSession Session { get; }

    public IReadOnlyList<TriggerOutputChannelViewModel> Outputs { get; }

    /// <summary>Retrigger column: Admin Mode (Plan D33).</summary>
    public bool ShowsRetrigger => Session.Features.TriggerOutputRetrigger;

    /// <summary>Trigger State of the outputs: Admin Mode (Plan D33).</summary>
    public bool ShowsState => Session.Features.TriggerOutputState;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Session.TriggerOutputsChanged -= OnDeviceChanged;
        Session.InternalTriggerChanged -= OnDeviceChanged;
        Session.TriggerCountersChanged -= OnCountersChanged;
        _loc.PropertyChanged -= OnLanguageChanged;
    }

    internal async Task ApplyAsync(TriggerOutputChannelViewModel output, TriggerOutputSettings wanted)
    {
        output.IsBusy = true;
        try
        {
            TriggerOutputSettings applied = await Session.SetTriggerOutputAsync(wanted);
            output.Show(applied, discardEdits: true);
            _log(MessageLevel.Info, _loc.Format(StringKeys.MsgTriggerApplied, output.Label));
            ShowNotices(log: true);
        }
        catch (DeviceException ex)
        {
            // The edits stay, so that the value the device did not take can be corrected.
            ReportFailure(StringKeys.MsgTriggerRejected, output.Label, ex);
        }
        finally
        {
            output.IsBusy = false;
        }
    }

    internal async Task ReadAsync(TriggerOutputChannelViewModel output)
    {
        output.IsBusy = true;
        try
        {
            TriggerOutputSettings read = await Session.ReadTriggerOutputAsync(output.Output);
            output.Show(read, discardEdits: true);
            _log(MessageLevel.Info, _loc.Format(StringKeys.MsgTriggerRead, output.Label));
            ShowNotices(log: true);
        }
        catch (DeviceException ex)
        {
            // What is on the screen stays, edits included.
            ReportFailure(StringKeys.MsgTriggerReadFailed, output.Label, ex);
        }
        finally
        {
            output.IsBusy = false;
        }
    }

    internal async Task SwitchAsync(TriggerOutputChannelViewModel output, bool on)
    {
        output.IsBusy = true;
        try
        {
            bool applied = await Session.SetTriggerOutputOnAsync(output.Output, on);
            output.Show(output.Applied with { On = applied }, discardEdits: false);
            ShowNotices(log: true);
        }
        catch (DeviceException ex)
        {
            ReportFailure(on ? StringKeys.MsgOutputOnRejected : StringKeys.MsgOutputOffRejected, output.Label, ex);
        }
        finally
        {
            output.IsBusy = false;
        }
    }

    internal async Task ClearAsync(TriggerOutputChannelViewModel output)
    {
        output.IsBusy = true;
        try
        {
            ShowCounters(output, await Session.ClearTriggerCountersAsync(output.Output));
        }
        catch (DeviceException ex)
        {
            ReportFailure(StringKeys.MsgCountersClearFailed, output.Label, ex);
        }
        finally
        {
            output.IsBusy = false;
        }
    }

    /// <summary>Shows the counters of an output. The Late counter should stay 0: the Message Log gets a line when
    /// it leaves 0.</summary>
    private void ShowCounters(TriggerOutputChannelViewModel output, TriggerOutputCounters counters)
    {
        bool lateBegins = counters.Late > 0 && !output.HasLate;
        output.Counters = counters;
        if (lateBegins)
        {
            _log(MessageLevel.Warning, _loc.Format(StringKeys.MsgCountersLate, output.Label, counters.Late));
        }
    }

    /// <summary>Writes why a request did not work. A lost link is told once by the Main Window, not here.</summary>
    private void ReportFailure(string messageKey, string subject, DeviceException ex)
    {
        if (!Session.IsLinkLost)
        {
            _log(MessageLevel.Warning, _loc.Format(messageKey, subject, FailureText.Of(ex)));
        }
    }

    /// <summary>
    /// A burst that is not shorter than the period of the internal trigger never ends with Restart, and loses
    /// triggers with Ignore (Plan section 11, Phase 3). The mark tells it; the Message Log gets a line when it
    /// begins.
    /// </summary>
    private void ShowNotices(bool log)
    {
        InternalTriggerFrequency? frequency = Session.InternalTrigger;
        foreach (TriggerOutputChannelViewModel output in Outputs)
        {
            TriggerOutputSettings applied = output.Applied;
            string notice = string.Empty;
            if (frequency is not null && frequency.ActualMilliHz > 0 && applied.On
                && applied.Source == TriggerOutputSettings.SourceInternal && applied.OutlastsPeriodOf(frequency))
            {
                long period = TriggerOutputSettings.TicksPerSecond * 1000 / frequency.ActualMilliHz;
                notice = _loc.Format(
                    applied.Retrigger == RetriggerMode.Restart ? StringKeys.TrigOutlastsRestart : StringKeys.TrigOutlastsIgnore,
                    TickText.Of(applied.BurstLength), TickText.Of(period));
            }

            bool begins = notice.Length > 0 && !output.HasNotice;
            output.Notice = notice;
            if (log && begins)
            {
                _log(MessageLevel.Warning, $"{output.Label}: {notice}");
            }
        }
    }

    // ---- events of the session: worker thread ----

    private void OnDeviceChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed)
        {
            return;
        }

        // An output with a request of its own on the way shows the answer itself, and then tells what follows
        // from it: the lines of the log keep their order.
        IReadOnlyList<TriggerOutputSettings> settings = Session.TriggerOutputs;
        foreach (TriggerOutputChannelViewModel output in Outputs)
        {
            if (!output.IsBusy && output.Output < settings.Count && settings[output.Output] != output.Applied)
            {
                output.Show(settings[output.Output], discardEdits: false);
            }
        }

        if (!Outputs.Any(o => o.IsBusy))
        {
            ShowNotices(log: true);
        }
    });

    private void OnCountersChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlyList<TriggerOutputCounters> counters = Session.TriggerCounters;
        foreach (TriggerOutputChannelViewModel output in Outputs)
        {
            if (output.Output < counters.Count && counters[output.Output] != output.Counters)
            {
                ShowCounters(output, counters[output.Output]);
            }
        }
    });

    // ---- language: UI thread ----

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Loc.IndexerName)
        {
            return;
        }

        foreach (ChoiceOption<int> option in _sources)
        {
            option.Refresh();
        }

        foreach (ChoiceOption<RetriggerMode> option in _retriggers)
        {
            option.Refresh();
        }

        // The text of a mark follows the language; lines already in the log stay as they were written.
        foreach (TriggerOutputChannelViewModel output in Outputs)
        {
            output.Notice = string.Empty;
        }

        ShowNotices(log: false);
    }
}
