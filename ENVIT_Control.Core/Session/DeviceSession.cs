using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;

namespace ENVIT_Control.Core.Session;

/// <summary>Timing of a session (Plan section 5.3).</summary>
public sealed record SessionOptions
{
    /// <summary>Period of the status read (on / off, PSU state, operation mode), which also watches the link.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    public int LinkLossThreshold { get; init; } = DeviceWorker.DefaultLinkLossThreshold;

    /// <summary>Largest number of Protocol Log lines kept.</summary>
    public int ProtocolLogCapacity { get; init; } = 2000;
}

/// <summary>What is read once after the connection of an application (Instruction v00.01.01 section 3).</summary>
public sealed record InitialState(IReadOnlyList<int> Brightness, OutputState Output, PsuState Psu)
{
    public const string StepBrightness = nameof(IControlDevice.GetBrightnessAll);
    public const string StepOutputs = nameof(IControlDevice.GetOutputState);
    public const string StepPsu = nameof(IControlDevice.GetPsuState);
    public const string StepTriggerOutput = nameof(IControlDevice.GetTriggerOutput);
    public const string StepInternalTrigger = nameof(IControlDevice.GetInternalTriggerFrequency);
    public const string StepTriggerCounters = nameof(IControlDevice.GetTriggerCounters);

    /// <summary>Settings of the Trigger Outputs of the device, index = output (Instruction v00.02.01 section 3).</summary>
    public IReadOnlyList<TriggerOutputSettings> TriggerOutputs { get; init; } = [];

    /// <summary>Frequency of the internal trigger source. Null when the device has no Trigger Output.</summary>
    public InternalTriggerFrequency? InternalTrigger { get; init; }

    /// <summary>Counters of the Trigger Outputs, index = output (Instruction v00.02.03 section 2). Empty where the
    /// Trigger State is not shown (Plan D33).</summary>
    public IReadOnlyList<TriggerOutputCounters> TriggerCounters { get; init; } = [];
}

/// <summary>
/// A connected device (Plan section 5.1, Instructions v00.00.04 and v00.01.01): what was read at connection, what
/// the connection offers, the state the device answers, and the worker that sends the requests. Made by
/// <see cref="SessionConnector"/>. Events are raised on the worker thread; a view model passes them on to the UI
/// thread. Values shown on the screen are the ones the device answered (Plan section 5.2, principle 4).
/// </summary>
public sealed class DeviceSession : IDisposable
{
    private readonly IControlDevice _device;
    private readonly DeviceWorker _worker;
    private readonly SessionOptions _options;
    private readonly object _gate = new();
    private DeviceStatus? _status;
    private int[] _brightness;
    private TriggerOutputSettings[] _triggerOutputs;
    private InternalTriggerFrequency? _internalTrigger;
    private TriggerOutputCounters[] _triggerCounters;
    private bool _closed;

    internal DeviceSession(
        IControlDevice device, LinkSettings link, ConnectResult result, InitialState? initial,
        LogBuffer<ProtocolLogEntry> protocolLog, SessionOptions options)
    {
        if (!result.IsConnected || result.FirmwareVersion is null)
        {
            throw new ArgumentException("A session needs a connected result.", nameof(result));
        }

        _device = device;
        _options = options;
        Link = link;
        Mode = result.Mode;
        State = result.State;
        FirmwareVersion = result.FirmwareVersion;
        FirmwareName = result.FirmwareName;
        Info = result.Info;
        _brightness = initial is null ? [] : [.. initial.Brightness];
        _triggerOutputs = initial is null ? [] : [.. initial.TriggerOutputs];
        _internalTrigger = initial?.InternalTrigger;
        _triggerCounters = initial is null ? [] : [.. initial.TriggerCounters];
        _status = initial is null || result.OperationMode is null
            ? null
            : new DeviceStatus(result.OperationMode.Value, initial.Output, initial.Psu);
        Features = SessionFeatures.For(Mode, State, Info);
        ProtocolLog = protocolLog;
        _worker = new DeviceWorker(device, options.LinkLossThreshold);
        _worker.LinkLost += (_, _) => LinkLost?.Invoke(this, EventArgs.Empty);
    }

    public LinkSettings Link { get; }

    public AccessMode Mode { get; }

    public DeviceState State { get; }

    /// <summary>Version of the running firmware: of the bootloader in the bootloader state.</summary>
    public Version FirmwareVersion { get; }

    /// <summary>Firmware name, known in Admin Mode only.</summary>
    public string? FirmwareName { get; }

    /// <summary>Device information. Null in the bootloader state.</summary>
    public DeviceInfo? Info { get; }

    public SessionFeatures Features { get; }

    /// <summary>Bytes of the link. Filled in Admin Mode only, from the first request of the connection.</summary>
    public LogBuffer<ProtocolLogEntry> ProtocolLog { get; }

    /// <summary>State as the device last answered it. Null in the bootloader state.</summary>
    public DeviceStatus? Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    /// <summary>Operation mode as the device last answered it. Null in the bootloader state.</summary>
    public OperationMode? OperationMode => Status?.Mode;

    /// <summary>Continuous brightness of the LED channels as the device last answered it, index = channel.</summary>
    public IReadOnlyList<int> Brightness
    {
        get
        {
            lock (_gate)
            {
                return [.. _brightness];
            }
        }
    }

    /// <summary>Settings of the Trigger Outputs as the device last answered them, index = output. Empty in the
    /// bootloader state. The device does not change them on its own, so they are read at the connection and after
    /// a set only.</summary>
    public IReadOnlyList<TriggerOutputSettings> TriggerOutputs
    {
        get
        {
            lock (_gate)
            {
                return [.. _triggerOutputs];
            }
        }
    }

    /// <summary>Frequency of the internal trigger source as the device last answered it. Null in the bootloader
    /// state and for a device without Trigger Output.</summary>
    public InternalTriggerFrequency? InternalTrigger
    {
        get
        {
            lock (_gate)
            {
                return _internalTrigger;
            }
        }
    }

    /// <summary>Counters of the Trigger Outputs as the device last answered them, index = output. The counters of
    /// an output that is on are read with every status read; the others at the connection and after a set
    /// (Plan section 5.3). Empty and not read where the Trigger State is not shown: User Mode (Plan D33).</summary>
    public IReadOnlyList<TriggerOutputCounters> TriggerCounters
    {
        get
        {
            lock (_gate)
            {
                return [.. _triggerCounters];
            }
        }
    }

    public bool IsLinkLost => _worker.IsLinkLost;

    /// <summary>The device stopped answering (Plan D22). Raised once.</summary>
    public event EventHandler? LinkLost;

    public event EventHandler? OperationModeChanged;

    /// <summary>The output state (on / off, pending, errors, warnings), the PSU state or the operation mode changed.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>The brightness of one or more channels changed.</summary>
    public event EventHandler? BrightnessChanged;

    /// <summary>The settings of a Trigger Output changed.</summary>
    public event EventHandler? TriggerOutputsChanged;

    /// <summary>The frequency of the internal trigger source changed.</summary>
    public event EventHandler? InternalTriggerChanged;

    /// <summary>A counter of a Trigger Output changed.</summary>
    public event EventHandler? TriggerCountersChanged;

    /// <summary>Starts the periodic read. Call it after the event handlers are attached.</summary>
    public void Start() => _worker.StartPolling(_options.PollInterval, Poll);

    /// <summary>Runs a request of the user ahead of the polling.</summary>
    public Task<T> RunAsync<T>(Func<IControlDevice, T> request) => _worker.RunAsync(request);

    public Task RunAsync(Action<IControlDevice> request) => _worker.RunAsync(request);

    /// <summary>Sets the Continuous brightness of a channel and returns the value the device uses.</summary>
    public Task<int> SetBrightnessAsync(int channel, int value) => _worker.RunAsync(device =>
    {
        int applied = device.SetBrightness(channel, value);
        bool changed;
        lock (_gate)
        {
            changed = channel < _brightness.Length && _brightness[channel] != applied;
            if (channel < _brightness.Length)
            {
                _brightness[channel] = applied;
            }
        }

        AfterSet(device, changed);
        return applied;
    });

    /// <summary>Sets the Continuous brightness of every usable channel, all or nothing.</summary>
    public Task<IReadOnlyList<int>> SetBrightnessAllAsync(int value) => _worker.RunAsync(device =>
    {
        IReadOnlyList<int> applied = device.SetBrightnessAll(value);
        bool changed;
        lock (_gate)
        {
            changed = !_brightness.AsSpan().SequenceEqual([.. applied]);
            _brightness = [.. applied];
        }

        AfterSet(device, changed);
        return applied;
    });

    /// <summary>Switches the output of a channel and returns the state the device answered. The actual state may
    /// follow a little later: the periodic read brings it.</summary>
    public Task<OutputSwitch> SetOutputAsync(int channel, bool on) => _worker.RunAsync(device =>
    {
        OutputSwitch state = device.SetOutput(channel, on);
        DeviceStatus? before;
        DeviceStatus? after;
        lock (_gate)
        {
            before = _status;
            after = _status is null ? null : _status with { Output = _status.Output.With(state) };
            _status = after;
        }

        Report(before, after);
        AfterSet(device, brightnessChanged: false);
        return state;
    });

    /// <summary>
    /// Sets all settings of a Trigger Output and returns the ones the device uses (Plan D31). The device stops a
    /// running burst on every set, so the caller sends only when a value changed.
    /// </summary>
    public Task<TriggerOutputSettings> SetTriggerOutputAsync(TriggerOutputSettings settings) => _worker.RunAsync(device =>
    {
        TriggerOutputSettings applied = device.SetTriggerOutput(settings);
        StoreTriggerOutput(applied);
        AfterTriggerSet(device, applied.Output);
        return applied;
    });

    /// <summary>
    /// Reads the settings of a Trigger Output from the device again (the Read button, Plan D33) and returns them.
    /// Where the Trigger State is shown, its counters are read too.
    /// </summary>
    public Task<TriggerOutputSettings> ReadTriggerOutputAsync(int output) => _worker.RunAsync(device =>
    {
        TriggerOutputSettings read = device.GetTriggerOutput(output);
        StoreTriggerOutput(read);
        AfterTriggerSet(device, output);
        return read;
    });

    /// <summary>Enables or disables a Trigger Output and returns the state the device answered.</summary>
    public Task<bool> SetTriggerOutputOnAsync(int output, bool on) => _worker.RunAsync(device =>
    {
        bool applied = device.SetTriggerOutputOn(output, on);
        TriggerOutputSettings? known;
        lock (_gate)
        {
            known = output >= 0 && output < _triggerOutputs.Length ? _triggerOutputs[output] : null;
        }

        if (known is not null)
        {
            StoreTriggerOutput(known with { On = applied });
        }

        AfterTriggerSet(device, output);
        return applied;
    });

    /// <summary>Sets the counters of a Trigger Output to 0 and returns the counters the device read after it.</summary>
    public Task<TriggerOutputCounters> ClearTriggerCountersAsync(int output) => _worker.RunAsync(device =>
    {
        TriggerOutputCounters cleared = device.ClearTriggerCounters(output);
        StoreTriggerCounters([cleared]);
        return cleared;
    });

    /// <summary>Sets the frequency of the internal trigger source and returns what the device answered.</summary>
    public Task<InternalTriggerFrequency> SetInternalTriggerFrequencyAsync(int hz) => _worker.RunAsync(device =>
    {
        InternalTriggerFrequency applied = device.SetInternalTriggerFrequency(hz);
        bool changed;
        lock (_gate)
        {
            changed = _internalTrigger != applied;
            _internalTrigger = applied;
        }

        if (changed)
        {
            InternalTriggerChanged?.Invoke(this, EventArgs.Empty);
        }

        return applied;
    });

    /// <summary>Saves the user data of the device (Plan D28). Takes up to about 4 s.</summary>
    public Task SaveUserDataAsync() => _worker.RunAsync(device => device.SaveUserData());

    /// <summary>
    /// Ends the connection: in Admin Mode the administrator area is closed first, because a serial link keeps it
    /// open after the port is closed (Plan section 6.2). Nothing is sent when the link is lost.
    /// </summary>
    public async Task CloseAsync()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
        }

        _worker.StopPolling();
        if (Mode == AccessMode.Admin && !_worker.IsLinkLost)
        {
            try
            {
                await _worker.RunAsync(ConnectionSequence.TryLock).ConfigureAwait(false);
            }
            catch (DeviceException)
            {
                // The link went away in the meantime.
            }
        }

        // A request in progress may take up to its timeout; do not hold the caller's thread for it.
        await Task.Run(Release).ConfigureAwait(false);
    }

    /// <summary>Ends the connection without sending anything.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
        }

        Release();
    }

    /// <summary>Reads what a session of an application starts with. Runs before the worker exists.</summary>
    /// <param name="readTriggerState">True where the Trigger State is shown (<see cref="SessionFeatures.TriggerOutputState"/>).</param>
    internal static InitialState ReadInitialState(IControlDevice device, DeviceInfo info, bool readTriggerState, out string step)
    {
        step = InitialState.StepBrightness;
        IReadOnlyList<int> brightness = device.GetBrightnessAll();
        step = InitialState.StepOutputs;
        OutputState outputs = device.GetOutputState();
        step = InitialState.StepPsu;
        PsuState psu = device.GetPsuState();

        // The protocol has two Trigger Outputs; a device without one is not asked.
        int count = Math.Clamp(info.TriggerOutputs, 0, TriggerOutputSettings.MaxOutputs);
        var triggerOutputs = new TriggerOutputSettings[count];
        step = InitialState.StepTriggerOutput;
        for (int output = 0; output < count; output++)
        {
            triggerOutputs[output] = device.GetTriggerOutput(output);
        }

        InternalTriggerFrequency? internalTrigger = null;
        if (count > 0)
        {
            step = InitialState.StepInternalTrigger;
            internalTrigger = device.GetInternalTriggerFrequency();
        }

        var triggerCounters = new TriggerOutputCounters[readTriggerState ? count : 0];
        step = InitialState.StepTriggerCounters;
        for (int output = 0; output < triggerCounters.Length; output++)
        {
            triggerCounters[output] = device.GetTriggerCounters(output);
        }

        return new InitialState(brightness, outputs, psu)
        {
            TriggerOutputs = triggerOutputs,
            InternalTrigger = internalTrigger,
            TriggerCounters = triggerCounters,
        };
    }

    /// <summary>A set stops a running burst and counts it (Abort): read the counters of the output right away. An
    /// output that is switched off is not read by the periodic read any more, so this is its last value. A failure
    /// here is left to the periodic read.</summary>
    private void AfterTriggerSet(IControlDevice device, int output)
    {
        try
        {
            ReadTriggerCounters(device, o => o.Output == output);
        }
        catch (DeviceException)
        {
        }
    }

    /// <summary>Reads the counters of the Trigger Outputs chosen: one request each, the protocol has no read of
    /// both.</summary>
    private void ReadTriggerCounters(IControlDevice device, Func<TriggerOutputSettings, bool> chosen)
    {
        if (!Features.TriggerOutputState)
        {
            return;     // not shown, not read (Plan D33)
        }

        TriggerOutputSettings[] outputs;
        lock (_gate)
        {
            outputs = [.. _triggerOutputs];
        }

        var read = new List<TriggerOutputCounters>(outputs.Length);
        foreach (TriggerOutputSettings output in outputs)
        {
            if (chosen(output))
            {
                read.Add(device.GetTriggerCounters(output.Output));
            }
        }

        StoreTriggerCounters(read);
    }

    private void StoreTriggerCounters(IReadOnlyList<TriggerOutputCounters> read)
    {
        bool changed = false;
        lock (_gate)
        {
            foreach (TriggerOutputCounters counters in read)
            {
                if (counters.Output >= 0 && counters.Output < _triggerCounters.Length && _triggerCounters[counters.Output] != counters)
                {
                    _triggerCounters[counters.Output] = counters;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            TriggerCountersChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void StoreTriggerOutput(TriggerOutputSettings applied)
    {
        bool changed = false;
        lock (_gate)
        {
            if (applied.Output >= 0 && applied.Output < _triggerOutputs.Length)
            {
                changed = _triggerOutputs[applied.Output] != applied;
                _triggerOutputs[applied.Output] = applied;
            }
        }

        if (changed)
        {
            TriggerOutputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Release()
    {
        _worker.Dispose();
        _device.Dispose();
    }

    /// <summary>A set command enters the Continuous mode and an output follows its request a little later: read the
    /// state right away instead of waiting for the next period. A failure here is left to the periodic read.</summary>
    private void AfterSet(IControlDevice device, bool brightnessChanged)
    {
        if (brightnessChanged)
        {
            BrightnessChanged?.Invoke(this, EventArgs.Empty);
        }

        try
        {
            ReadStatus(device);
        }
        catch (DeviceException)
        {
        }
    }

    private void Poll(IControlDevice device)
    {
        if (State == DeviceState.Bootloader)
        {
            // The bootloader knows none of the status commands: the version read only watches the link.
            device.GetVersion();
            return;
        }

        ReadStatus(device);

        // The counters of an output that is off do not move.
        ReadTriggerCounters(device, output => output.On);
    }

    /// <summary>One status read: three requests. The first request without an answer ends it, so a dead link costs
    /// one timeout per period, not three.</summary>
    private void ReadStatus(IControlDevice device)
    {
        OutputState outputs = device.GetOutputState();
        PsuState psu = device.GetPsuState();
        OperationMode mode = device.GetOperationMode();
        var after = new DeviceStatus(mode, outputs, psu);
        DeviceStatus? before;
        lock (_gate)
        {
            before = _status;
            _status = after;
        }

        Report(before, after);
    }

    private void Report(DeviceStatus? before, DeviceStatus? after)
    {
        if (after is null || before == after)
        {
            return;
        }

        if (before?.Mode != after.Mode)
        {
            OperationModeChanged?.Invoke(this, EventArgs.Empty);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Result of <see cref="SessionConnector.Connect"/>: exactly one of the three is set, except that
/// <see cref="Result"/> comes with <see cref="Session"/>.</summary>
public sealed record ConnectOutcome
{
    /// <summary>The link could not be opened. Nothing was sent.</summary>
    public LinkOpenException? LinkError { get; init; }

    /// <summary>Result of the connection sequence, when the link opened.</summary>
    public ConnectResult? Result { get; init; }

    /// <summary>The session, when the result is Connected.</summary>
    public DeviceSession? Session { get; init; }
}

/// <summary>Opens a link, runs the connection sequence and makes the session (Plan section 6.3).</summary>
public sealed class SessionConnector(IDeviceConnector connector, SessionOptions? options = null)
{
    private readonly SessionOptions _options = options ?? new SessionOptions();

    /// <summary>
    /// Connects. Blocks for the requests, so it is not called on the UI thread. The key is used for the unlock and
    /// not kept. A device that is refused or fails is closed again.
    /// </summary>
    public ConnectOutcome Connect(LinkSettings link, AccessMode mode, byte[]? key = null)
    {
        ArgumentNullException.ThrowIfNull(link);
        IControlDevice device;
        try
        {
            device = connector.Open(link);
        }
        catch (LinkOpenException ex)
        {
            return new ConnectOutcome { LinkError = ex };
        }

        var protocolLog = new LogBuffer<ProtocolLogEntry>(_options.ProtocolLogCapacity);
        if (mode == AccessMode.Admin)
        {
            device.Trace += (_, e) => protocolLog.Add(new ProtocolLogEntry(e.Timestamp, e.Kind, e.Data));
        }

        ConnectResult result;
        try
        {
            result = ConnectionSequence.Run(device, mode, key);
        }
        catch
        {
            device.Dispose();
            throw;
        }

        if (!result.IsConnected)
        {
            device.Dispose();
            return new ConnectOutcome { Result = result };
        }

        InitialState? initial = null;
        if (result.State == DeviceState.Application)
        {
            string step = string.Empty;
            try
            {
                bool readTriggerState = SessionFeatures.For(mode, result.State, result.Info).TriggerOutputState;
                initial = DeviceSession.ReadInitialState(device, result.Info!, readTriggerState, out step);
            }
            catch (DeviceException ex)
            {
                if (mode == AccessMode.Admin)
                {
                    ConnectionSequence.TryLock(device);
                }

                device.Dispose();
                return new ConnectOutcome { Result = result with { Status = ConnectStatus.Failed, FailedStep = step, Error = ex } };
            }
        }

        return new ConnectOutcome
        {
            Result = result,
            Session = new DeviceSession(device, link, result, initial, protocolLog, _options),
        };
    }
}
