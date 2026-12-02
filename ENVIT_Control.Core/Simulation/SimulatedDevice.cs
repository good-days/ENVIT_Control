using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Simulation;

/// <summary>
/// A device without hardware, for tests and screen development (Instruction v00.00.02 section 6). It follows the
/// firmware where the connection judgement depends on it: the bootloader knows six commands, a locked
/// administrator command is an unknown command, and a wrong key locks the area. The program has no way to connect
/// to it from the screen. The keys here are made-up values of the simulation.
/// </summary>
public sealed class SimulatedDevice : IControlDevice
{
    public const byte CommandVersion = 0xF0;
    public const byte CommandDeviceInfo = 0xF3;
    public const byte CommandOperationMode = 0xF4;
    public const byte CommandAdmin = 0xFE;
    public const byte CommandFirmwareName = 0x71;

    private readonly System.Threading.Lock _lock = new();
    private readonly List<string> _calls = [];

    public string LinkName { get; init; } = "SIM";

    public event EventHandler<DeviceTraceEventArgs>? Trace;

    /// <summary>"PSU_MAIN_APP" or "PSU_MAIN_BL".</summary>
    public string FirmwareName { get; set; } = FirmwareNames.Application;

    public Version FirmwareVersion { get; set; } = new(0, 9, 14);

    public DeviceInfo Info { get; set; } = DefaultInfo;

    public OperationMode OperationMode { get; set; } = OperationMode.Continuous;

    /// <summary>False: an application older than v00.09.14, which does not know the device information read.</summary>
    public bool SupportsDeviceInfo { get; set; } = true;

    /// <summary>Key the application and the bootloader accept.</summary>
    public byte[] MasterKey { get; set; } = "SIM-MASTER-KEY"u8.ToArray();

    /// <summary>Key of this device, accepted by the application only. Null when none is set.</summary>
    public byte[]? AdminKey { get; set; } = "SIM-ADMIN-KEY"u8.ToArray();

    /// <summary>State of the administrator area of the link.</summary>
    public bool Unlocked { get; set; }

    /// <summary>False: no response arrives (Timeout).</summary>
    public bool Responding { get; set; } = true;

    /// <summary>True: the port or socket fails (Link).</summary>
    public bool LinkBroken { get; set; }

    /// <summary>Called with the method name before every request; a returned exception is thrown instead of the
    /// answer.</summary>
    public Func<string, DeviceException?>? Fault { get; set; }

    public bool IsBootloader => FirmwareName == FirmwareNames.Bootloader;

    public bool IsDisposed { get; private set; }

    /// <summary>Names of the methods called so far, in order.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_lock)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Information of a provisioned board as the firmware v00.09.14 answers it: no trigger input, two
    /// trigger outputs, Continuous only.</summary>
    public static DeviceInfo DefaultInfo { get; } = new(
        ModelName: "EVSRC-SIM4",
        SerialNumber: "SIM000001",
        LedChannels: 4,
        TriggerInputs: 0,
        TriggerOutputs: 2,
        Motors: 0,
        ModeMask: 0x01,
        ModeDefined: 0x07,
        BrightnessMax: 1023);

    /// <summary>Information of a board without factory data.</summary>
    public static DeviceInfo NotProvisionedInfo { get; } = new(
        ModelName: string.Empty,
        SerialNumber: string.Empty,
        LedChannels: 0,
        TriggerInputs: 0,
        TriggerOutputs: 2,
        Motors: 0,
        ModeMask: 0x01,
        ModeDefined: 0x07,
        BrightnessMax: 1023);

    public static SimulatedDevice Provisioned() => new();

    public static SimulatedDevice NotProvisioned() => new() { Info = NotProvisionedInfo };

    /// <summary>A device in the bootloader (recovery mode).</summary>
    public static SimulatedDevice Bootloader() => new() { FirmwareName = FirmwareNames.Bootloader, FirmwareVersion = new(0, 3, 6) };

    /// <summary>An application older than v00.09.14.</summary>
    public static SimulatedDevice OldApplication() => new() { FirmwareVersion = new(0, 9, 13), SupportsDeviceInfo = false };

    public Version GetVersion()
    {
        Enter(nameof(GetVersion), CommandVersion);
        return Leave(CommandVersion, FirmwareVersion);
    }

    public bool IsUnlocked()
    {
        Enter(nameof(IsUnlocked), CommandAdmin);
        return Leave(CommandAdmin, Unlocked);
    }

    public void Unlock(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Enter(nameof(Unlock), CommandAdmin);
        bool accepted = key.AsSpan().SequenceEqual(MasterKey)
            || (!IsBootloader && AdminKey is not null && key.AsSpan().SequenceEqual(AdminKey));
        Unlocked = accepted;
        if (!accepted)
        {
            throw Reject(CommandAdmin, RejectCode.Invalid);
        }

        Leave(CommandAdmin, true);
    }

    public void Lock()
    {
        Enter(nameof(Lock), CommandAdmin);
        Unlocked = false;
        Leave(CommandAdmin, true);
    }

    public DeviceInfo GetDeviceInfo()
    {
        Enter(nameof(GetDeviceInfo), CommandDeviceInfo);
        if (IsBootloader || !SupportsDeviceInfo)
        {
            throw Reject(CommandDeviceInfo, RejectCode.UnknownCommand);
        }

        return Leave(CommandDeviceInfo, Info);
    }

    public OperationMode GetOperationMode()
    {
        Enter(nameof(GetOperationMode), CommandOperationMode);
        if (IsBootloader)
        {
            throw Reject(CommandOperationMode, RejectCode.UnknownCommand);
        }

        return Leave(CommandOperationMode, OperationMode);
    }

    public string GetFirmwareName()
    {
        Enter(nameof(GetFirmwareName), CommandFirmwareName);
        if (!Unlocked)
        {
            // The administrator area is hidden while it is locked.
            throw Reject(CommandFirmwareName, RejectCode.UnknownCommand);
        }

        return Leave(CommandFirmwareName, FirmwareName);
    }

    public void Dispose() => IsDisposed = true;

    private void Enter(string method, byte command)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        lock (_lock)
        {
            _calls.Add(method);
        }

        if (LinkBroken)
        {
            throw new DeviceException(DeviceFailure.Link, command, "Simulated link failure.");
        }

        // The request leaves the PC even when no response comes back. The data is the command code only.
        Trace?.Invoke(this, new DeviceTraceEventArgs(DeviceTraceKind.Sent, DateTime.UtcNow, [command]));

        if (!Responding)
        {
            throw new DeviceException(DeviceFailure.Timeout, command, "Simulated timeout.");
        }

        DeviceException? fault = Fault?.Invoke(method);
        if (fault is not null)
        {
            throw fault;
        }
    }

    private T Leave<T>(byte command, T value)
    {
        Trace?.Invoke(this, new DeviceTraceEventArgs(DeviceTraceKind.Received, DateTime.UtcNow, [command]));
        return value;
    }

    private DeviceException Reject(byte command, RejectCode code)
    {
        Trace?.Invoke(this, new DeviceTraceEventArgs(DeviceTraceKind.Received, DateTime.UtcNow, [command, (byte)code]));
        return new DeviceException(DeviceFailure.Rejected, command, $"Simulated NAK {code}.", null, code);
    }
}
