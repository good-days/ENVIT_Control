namespace ENVIT_Control.Core.Device;

/// <summary>What the bytes of a trace are.</summary>
public enum DeviceTraceKind
{
    Sent,
    Received,

    /// <summary>Received bytes that belong to no response.</summary>
    Discarded,
}

/// <summary>Bytes sent, received or dropped. A key is never part of the data (Plan section 5.2, principle 7).</summary>
public sealed class DeviceTraceEventArgs(DeviceTraceKind kind, DateTime timestamp, byte[] data) : EventArgs
{
    public DeviceTraceKind Kind { get; } = kind;

    /// <summary>Time of the report, UTC.</summary>
    public DateTime Timestamp { get; } = timestamp;

    public byte[] Data { get; } = data;
}

/// <summary>
/// The device as the program sees it (Plan section 5.1). The implementation talks through the protocol DLL
/// (ENVIT_Control.Transport); tests use <see cref="Simulation.SimulatedDevice"/>. Every method sends one request
/// and waits for its response; nothing is sent a second time. A failure is a <see cref="DeviceException"/>.
/// The methods block, so they are not called on the UI thread (Plan section 5.2, principle 2).
/// </summary>
public interface IControlDevice : IDisposable
{
    /// <summary>Name of the link for the screen, for example "COM10" or "UDP 192.168.0.100:1000".</summary>
    string LinkName { get; }

    /// <summary>Bytes sent, received or dropped. Raised on the thread of the request.</summary>
    event EventHandler<DeviceTraceEventArgs>? Trace;

    // ---- user area ----

    /// <summary>Version of the running firmware (0xF0): of the bootloader while the device is in the bootloader.</summary>
    Version GetVersion();

    /// <summary>True while the administrator area of this link is open (0xFE).</summary>
    bool IsUnlocked();

    /// <summary>Opens the administrator area with a key of 4 to 32 bytes (0xFE). A wrong key is rejected as Invalid
    /// and leaves the area locked.</summary>
    void Unlock(byte[] key);

    /// <summary>Closes the administrator area (0xFE).</summary>
    void Lock();

    /// <summary>Device information (0xF3). The bootloader and an application older than v00.09.14 reject it as
    /// UnknownCommand.</summary>
    DeviceInfo GetDeviceInfo();

    /// <summary>Operation mode (0xF4).</summary>
    OperationMode GetOperationMode();

    // ---- administrator area: rejected as UnknownCommand while locked ----

    /// <summary>Name of the running firmware (0x71): <see cref="FirmwareNames"/>.</summary>
    string GetFirmwareName();
}
