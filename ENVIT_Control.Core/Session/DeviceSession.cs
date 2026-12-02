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

    /// <summary>How long the program tries to reach the device again after changed network settings were applied.
    /// The device uses them at the latest 3.5 s after its response (Plan section 4.3).</summary>
    public TimeSpan ReconnectTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Pause between two tries to reach the device again.</summary>
    public TimeSpan ReconnectRetryDelay { get; init; } = TimeSpan.FromMilliseconds(300);
}

/// <summary>Network settings of the device as the Network tab shows them: the ones in RAM and the state.</summary>
public sealed record NetworkState(NetworkSettings InRam, NetworkStatus Status);

/// <summary>What an apply or a save of the network settings did to the link (Plan section 7.3).</summary>
public enum NetworkApplyOutcome
{
    /// <summary>The link is the one before: nothing changed for the device, or the link is serial.</summary>
    LinkKept,

    /// <summary>The Ethernet link broke and the program reached the device again with the new settings.</summary>
    Reconnected,
}

/// <summary>Result of <see cref="DeviceSession.ApplyNetworkAsync"/>.</summary>
/// <param name="Link">The link in use afterwards.</param>
/// <param name="State">The network settings read after the apply.</param>
public sealed record NetworkApplyResult(NetworkApplyOutcome Outcome, LinkSettings Link, NetworkState State);

/// <summary>
/// Changed network settings were applied and the device could not be reached again in time. The connection is
/// over; <see cref="NewLink"/> is where the device should answer now.
/// </summary>
public sealed class NetworkReconnectException(LinkSettings newLink, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public LinkSettings NewLink { get; } = newLink;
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
    private IControlDevice _device;
    private readonly IDeviceConnector? _connector;
    private readonly EventHandler<DeviceTraceEventArgs>? _trace;
    private byte[]? _key;
    private readonly DeviceWorker _worker;
    private readonly SessionOptions _options;
    private readonly object _gate = new();
    private DeviceStatus? _status;
    private int[] _brightness;
    private TriggerOutputSettings[] _triggerOutputs;
    private InternalTriggerFrequency? _internalTrigger;
    private TriggerOutputCounters[] _triggerCounters;
    private bool _closed;

    /// <param name="connector">Opens the link again after changed network settings (Instruction v00.03.02).</param>
    /// <param name="key">Admin Mode: the key the device accepted. It is kept in memory with the session for the
    /// unlock after a reconnect, and cleared when the session ends (Plan section 6.2).</param>
    /// <param name="trace">Admin Mode: the handler that writes the bytes of a link to the Protocol Log.</param>
    internal DeviceSession(
        IControlDevice device, LinkSettings link, ConnectResult result, InitialState? initial,
        LogBuffer<ProtocolLogEntry> protocolLog, SessionOptions options,
        IDeviceConnector? connector = null, byte[]? key = null, EventHandler<DeviceTraceEventArgs>? trace = null)
    {
        if (!result.IsConnected || result.FirmwareVersion is null)
        {
            throw new ArgumentException("A session needs a connected result.", nameof(result));
        }

        _device = device;
        _options = options;
        _connector = connector;
        _trace = trace;
        _key = result.Mode == AccessMode.Admin && key is not null ? [.. key] : null;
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
        _worker.LinkLost += (_, _) =>
        {
            ForgetKey();        // the connection is over (Plan section 6.2)
            LinkLost?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>The link in use. It changes when changed network settings were applied over Ethernet.</summary>
    public LinkSettings Link { get; private set; }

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

    /// <summary>The program reached the device again over another link (<see cref="Link"/>).</summary>
    public event EventHandler? LinkChanged;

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

    // ---- network settings (Plan section 7.3, Instruction v00.03.02) ----

    /// <summary>Reads the network settings in RAM and the network state.</summary>
    public Task<NetworkState> ReadNetworkAsync() => _worker.RunAsync(ReadNetwork);

    /// <summary>Sets the network settings in RAM and returns the ones the device has afterwards. The device uses
    /// them after <see cref="ApplyNetworkAsync"/>.</summary>
    public Task<NetworkSettings> SetNetworkSettingsAsync(NetworkSettings settings) =>
        _worker.RunAsync(device => device.SetNetworkSettings(settings));

    /// <summary>
    /// Applies the network settings in RAM (<paramref name="save"/>: and saves the whole user data, up to about
    /// 4 s). When they differ from the ones in use and the link is Ethernet, the link breaks after the response:
    /// the program opens a link for the new settings and tries until the device answers there with the new
    /// settings in use, unlocks again in Admin Mode, and goes on with that link. Requests and the status read
    /// wait meanwhile.
    /// </summary>
    /// <exception cref="DeviceException">The apply or the save itself failed; nothing changed for the link.</exception>
    /// <exception cref="NetworkReconnectException">The device did not answer with the new settings in time. The
    /// connection is over: later requests fail, and <see cref="LinkLost"/> is not raised.</exception>
    public Task<NetworkApplyResult> ApplyNetworkAsync(bool save) => _worker.RunAsync(device =>
    {
        NetworkState before = ReadNetwork(device);
        bool breaks = before.Status.Pending && Link is EthernetLink;
        try
        {
            if (save)
            {
                device.SaveNetworkSettings();
            }
            else
            {
                device.ApplyNetworkSettings();
            }
        }
        catch (DeviceException ex) when (breaks && ex.IsLinkLoss)
        {
            // The response did not arrive although the link had to break anyway: the device may have applied the
            // settings. Whether it did shows at the new link.
        }

        if (!breaks)
        {
            return new NetworkApplyResult(NetworkApplyOutcome.LinkKept, Link, ReadNetwork(device));
        }

        EthernetLink newLink = before.InRam.ToLink();
        NetworkState after = Reconnect(newLink, before.InRam);
        return new NetworkApplyResult(NetworkApplyOutcome.Reconnected, newLink, after);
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
        ForgetKey();
    }

    private void ForgetKey()
    {
        byte[]? key = Interlocked.Exchange(ref _key, null);
        if (key is not null)
        {
            Array.Clear(key);
        }
    }

    private static NetworkState ReadNetwork(IControlDevice device) => new(device.GetNetworkSettings(), device.GetNetworkStatus());

    /// <summary>
    /// Runs on the worker thread after changed settings were applied over Ethernet: opens the new link and asks
    /// until the device answers there with the new settings in use. A device that still answers with the old
    /// settings pending has not applied them yet and is asked again.
    /// </summary>
    private NetworkState Reconnect(EthernetLink newLink, NetworkSettings expected)
    {
        if (_connector is null)
        {
            _worker.GiveUp();
            ForgetKey();
            throw new NetworkReconnectException(newLink, "This session cannot open a link again.");
        }

        long deadline = Environment.TickCount64 + (long)_options.ReconnectTimeout.TotalMilliseconds;
        Exception? last = null;
        while (true)
        {
            IControlDevice? candidate = null;
            try
            {
                candidate = _connector.Open(newLink);
                if (_trace is not null)
                {
                    candidate.Trace += _trace;
                }

                candidate.GetVersion();
                NetworkState state = ReadNetwork(candidate);
                if (!state.Status.Pending && state.Status.InUse == expected)
                {
                    Adopt(candidate, newLink);
                    return state;
                }

                last = new DeviceException(DeviceFailure.Response, 0, "The device has not applied the new network settings yet.");
            }
            catch (Exception ex) when (ex is DeviceException or LinkOpenException)
            {
                last = ex;
            }

            if (candidate is not null && !ReferenceEquals(candidate, _device))
            {
                candidate.Dispose();
            }

            if (Environment.TickCount64 >= deadline)
            {
                break;
            }

            Thread.Sleep(_options.ReconnectRetryDelay);
        }

        _worker.GiveUp();
        ForgetKey();
        throw new NetworkReconnectException(
            newLink, $"The device did not answer at {newLink.DisplayName} within {_options.ReconnectTimeout.TotalSeconds:0} s.", last);
    }

    /// <summary>Goes on with the new link: checks that it is the same device, unlocks again in Admin Mode and hands
    /// the device object to the worker. Throws when the device there is another one or refuses the key.</summary>
    private void Adopt(IControlDevice candidate, EthernetLink newLink)
    {
        if (Info is not null)
        {
            DeviceInfo info = candidate.GetDeviceInfo();
            if (info.SerialNumber != Info.SerialNumber || info.ModelName != Info.ModelName)
            {
                throw new DeviceException(
                    DeviceFailure.Response, 0, $"Another device answers at {newLink.DisplayName} ({info.ModelName}, {info.SerialNumber}).");
            }
        }

        // A new Ethernet link starts with the administrator area locked (Plan section 4.3).
        byte[]? key = _key;
        if (Mode == AccessMode.Admin)
        {
            if (key is null)
            {
                throw new DeviceException(DeviceFailure.Response, 0, "The key of this session is gone; the device cannot be unlocked again.");
            }

            candidate.Unlock(key);
        }

        IControlDevice old = _device;
        _device = candidate;
        _worker.ReplaceDevice(candidate);
        Link = newLink;
        if (!ReferenceEquals(old, candidate))
        {
            old.Dispose();
        }

        LinkChanged?.Invoke(this, EventArgs.Empty);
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
        EventHandler<DeviceTraceEventArgs>? trace = null;
        if (mode == AccessMode.Admin)
        {
            // The same handler goes to a link that is opened again later (Instruction v00.03.02).
            trace = (_, e) => protocolLog.Add(new ProtocolLogEntry(e.Timestamp, e.Kind, e.Data));
            device.Trace += trace;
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
            Session = new DeviceSession(device, link, result, initial, protocolLog, _options, connector, key, trace),
        };
    }
}
