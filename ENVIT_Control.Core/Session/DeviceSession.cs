using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;

namespace ENVIT_Control.Core.Session;

/// <summary>Timing of a session (Plan section 5.3).</summary>
public sealed record SessionOptions
{
    /// <summary>Period of the operation mode read, which also watches the link.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    public int LinkLossThreshold { get; init; } = DeviceWorker.DefaultLinkLossThreshold;

    /// <summary>Largest number of Protocol Log lines kept.</summary>
    public int ProtocolLogCapacity { get; init; } = 2000;
}

/// <summary>
/// A connected device (Plan section 5.1, Instruction v00.00.04 section 3): what was read at connection, what the
/// connection offers, and the worker that sends the requests. Made by <see cref="SessionConnector"/>. Events are
/// raised on the worker thread; a view model passes them on to the UI thread.
/// </summary>
public sealed class DeviceSession : IDisposable
{
    private readonly IControlDevice _device;
    private readonly DeviceWorker _worker;
    private readonly SessionOptions _options;
    private readonly object _gate = new();
    private OperationMode? _operationMode;
    private bool _closed;

    internal DeviceSession(
        IControlDevice device, LinkSettings link, ConnectResult result, LogBuffer<ProtocolLogEntry> protocolLog, SessionOptions options)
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
        _operationMode = result.OperationMode;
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

    /// <summary>Operation mode as the device last answered it. Null in the bootloader state.</summary>
    public OperationMode? OperationMode
    {
        get
        {
            lock (_gate)
            {
                return _operationMode;
            }
        }
    }

    public bool IsLinkLost => _worker.IsLinkLost;

    /// <summary>The device stopped answering (Plan D22). Raised once.</summary>
    public event EventHandler? LinkLost;

    public event EventHandler? OperationModeChanged;

    /// <summary>Starts the periodic read. Call it after the event handlers are attached.</summary>
    public void Start() => _worker.StartPolling(_options.PollInterval, Poll);

    /// <summary>Runs a request of the user ahead of the polling.</summary>
    public Task<T> RunAsync<T>(Func<IControlDevice, T> request) => _worker.RunAsync(request);

    public Task RunAsync(Action<IControlDevice> request) => _worker.RunAsync(request);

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

    private void Release()
    {
        _worker.Dispose();
        _device.Dispose();
    }

    private void Poll(IControlDevice device)
    {
        if (State == DeviceState.Bootloader)
        {
            // The bootloader does not know the operation mode: the version read only watches the link.
            device.GetVersion();
            return;
        }

        OperationMode mode = device.GetOperationMode();
        bool changed;
        lock (_gate)
        {
            changed = _operationMode != mode;
            _operationMode = mode;
        }

        if (changed)
        {
            OperationModeChanged?.Invoke(this, EventArgs.Empty);
        }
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

        return new ConnectOutcome { Result = result, Session = new DeviceSession(device, link, result, protocolLog, _options) };
    }
}
