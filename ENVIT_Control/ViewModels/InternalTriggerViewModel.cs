using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Localization;

namespace ENVIT_Control.ViewModels;

/// <summary>
/// Internal trigger of the Trigger header (Plan D10, D31; Instruction v00.02.04): the frequency of the one timer
/// that every Trigger Output with the source Internal uses. Shown and set in both modes. The frequency is typed
/// and sent with Apply; next to it stands the frequency the timer of the device makes.
/// </summary>
public sealed partial class InternalTriggerViewModel : ObservableObject, IDisposable
{
    private readonly DeviceSession _session;
    private readonly Action<Action> _post;
    private readonly Action<MessageLevel, string> _log;
    private readonly Loc _loc = Loc.Instance;
    private InternalTriggerFrequency _applied;
    private string _frequencyText;
    private bool _disposed;

    /// <param name="session">The connected device; it has read the frequency at the connection.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="log">Writes a line to the Message Log.</param>
    public InternalTriggerViewModel(DeviceSession session, Action<Action> post, Action<MessageLevel, string> log)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _post = post;
        _log = log;
        _applied = session.InternalTrigger
            ?? throw new ArgumentException("The session has no internal trigger frequency.", nameof(session));
        _frequencyText = Text(_applied.Hz);
        _session.InternalTriggerChanged += OnDeviceChanged;
        _loc.PropertyChanged += OnLanguageChanged;
    }

    /// <summary>The frequency the device uses.</summary>
    public InternalTriggerFrequency Applied => _applied;

    /// <summary>Frequency in Hz, 1 to 100000.</summary>
    public string FrequencyText
    {
        get => _frequencyText;
        set
        {
            if (SetProperty(ref _frequencyText, value ?? string.Empty))
            {
                EditsChanged();
            }
        }
    }

    public EditState State =>
        !TickText.TryParseCount(_frequencyText, InternalTriggerFrequency.HzMin, InternalTriggerFrequency.HzMax, out int hz) ? EditState.Invalid
        : hz == _applied.Hz ? EditState.Same
        : EditState.Edited;

    /// <summary>"actual 69991.251 Hz": what the timer of the device makes of the frequency in use.</summary>
    public string ActualText => _loc.Format(StringKeys.TrigActual, Actual(_applied));

    /// <summary>True while the frequency is on its way.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isBusy;

    private bool CanApply => !IsBusy && State == EditState.Edited;

    /// <summary>Apply: sends the frequency. Not possible while it is the one in use or not a frequency.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (State != EditState.Edited
            || !TickText.TryParseCount(_frequencyText, InternalTriggerFrequency.HzMin, InternalTriggerFrequency.HzMax, out int hz))
        {
            return;
        }

        IsBusy = true;
        try
        {
            Show(await _session.SetInternalTriggerFrequencyAsync(hz), discardEdit: true);
        }
        catch (DeviceException ex)
        {
            if (!_session.IsLinkLost)
            {
                _log(MessageLevel.Warning, _loc.Format(StringKeys.MsgFrequencyRejected, FailureText.Of(ex)));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.InternalTriggerChanged -= OnDeviceChanged;
        _loc.PropertyChanged -= OnLanguageChanged;
    }

    /// <summary>
    /// Shows what the device uses and writes a new frequency to the Message Log. A frequency the user has typed
    /// and not sent stays, unless <paramref name="discardEdit"/> says otherwise. The answer of a request and the
    /// event of the session both come here, in either order: the line is written by the one that brings the change.
    /// </summary>
    private void Show(InternalTriggerFrequency device, bool discardEdit)
    {
        bool keep = !discardEdit && State != EditState.Same;
        bool changed = device != _applied;
        _applied = device;
        if (changed)
        {
            _log(MessageLevel.Info, _loc.Format(StringKeys.MsgFrequencyApplied, Text(device.Hz), Actual(device)));
        }

        if (!keep)
        {
            _frequencyText = Text(device.Hz);
        }

        OnPropertyChanged(nameof(Applied));
        OnPropertyChanged(nameof(FrequencyText));
        OnPropertyChanged(nameof(ActualText));
        EditsChanged();
    }

    private void EditsChanged()
    {
        OnPropertyChanged(nameof(State));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    // ---- event of the session: worker thread ----

    private void OnDeviceChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (!_disposed && _session.InternalTrigger is { } device && device != _applied)
        {
            Show(device, discardEdit: false);
        }
    });

    // ---- language: UI thread ----

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == Loc.IndexerName)
        {
            OnPropertyChanged(nameof(ActualText));
        }
    }

    private static string Text(int hz) => hz.ToString(CultureInfo.InvariantCulture);

    private static string Actual(InternalTriggerFrequency frequency) =>
        (frequency.ActualMilliHz / 1000m).ToString("0.###", CultureInfo.InvariantCulture);
}
