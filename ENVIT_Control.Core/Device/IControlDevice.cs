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

    // ---- user area: Continuous brightness and on / off (Instruction v00.01.01). The bootloader knows none of them.
    //      A set command answers the values the device uses afterwards, and enters the Continuous mode. ----

    /// <summary>Continuous brightness of every LED channel of the device (0xCC), index = channel.</summary>
    IReadOnlyList<int> GetBrightnessAll();

    /// <summary>Sets the Continuous brightness of one channel, 0 to the brightness maximum (0xCC). Rejected as Range
    /// for a value or channel out of range, and as State while the verification runs or the device is abnormal.</summary>
    int SetBrightness(int channel, int value);

    /// <summary>Sets the Continuous brightness of every usable channel, all or nothing (0xCC). Rejected as State
    /// when no channel is usable.</summary>
    IReadOnlyList<int> SetBrightnessAll(int value);

    /// <summary>Switches the output of a channel on or off (0xCD: the same output as the PSU on / off, Plan D20).
    /// On is rejected as State when the output cannot switch on. The actual state follows a little later.</summary>
    OutputSwitch SetOutput(int channel, bool on);

    /// <summary>On / off state of all channels (0x99).</summary>
    OutputMask GetOutputMask();

    /// <summary>Output state of all channels: on / off, pending writes, errors and warnings (0x9B, 52 bytes since
    /// firmware v00.09.15).</summary>
    OutputState GetOutputState();

    /// <summary>PSU state (0x97).</summary>
    PsuState GetPsuState();

    /// <summary>Saves the whole user data with the mode and the outputs on at this moment (0xFF). Takes up to about
    /// 4 s. Rejected as Fail when the save failed.</summary>
    void SaveUserData();

    // ---- user area: Trigger Outputs and the internal trigger source (Instruction v00.02.01). The bootloader knows
    //      none of them. They do not depend on the operation mode or the PSU state. A set is kept in RAM until the
    //      user data is saved. ----

    /// <summary>All settings of a Trigger Output (0xA3). <paramref name="output"/>: 0 or 1.</summary>
    TriggerOutputSettings GetTriggerOutput(int output);

    /// <summary>Sets all settings of a Trigger Output and returns the ones the device uses afterwards (0xA3).
    /// Every accepted set reprograms the output, also when it changes nothing: a running burst is stopped. Rejected
    /// as Range for a pulse or burst of 0, and as Unsupported for a trigger input the device does not have.</summary>
    TriggerOutputSettings SetTriggerOutput(TriggerOutputSettings settings);

    /// <summary>Enables or disables a Trigger Output, the other settings stay (0xA4). Returns the state the device
    /// answered. Reprograms the output like every set.</summary>
    bool SetTriggerOutputOn(int output, bool on);

    /// <summary>Counters of a Trigger Output (0xA9).</summary>
    TriggerOutputCounters GetTriggerCounters(int output);

    /// <summary>Sets the counters of a Trigger Output to 0 and returns the counters read after it (0xA9). A running
    /// burst goes on.</summary>
    TriggerOutputCounters ClearTriggerCounters(int output);

    /// <summary>Frequency of the internal trigger source (0xA8).</summary>
    InternalTriggerFrequency GetInternalTriggerFrequency();

    /// <summary>Sets the frequency of the internal trigger source, 1 to 100000 Hz (0xA8). Rejected as Range
    /// otherwise.</summary>
    InternalTriggerFrequency SetInternalTriggerFrequency(int hz);

    // ---- user area: network settings (Instruction v00.03.01). The bootloader knows none of them. A set changes the
    //      settings in RAM only; the device uses them after an apply or a save. ----

    /// <summary>Network settings in RAM: mode, port, address, subnet mask, gateway (0xE0).</summary>
    NetworkSettings GetNetworkSettings();

    /// <summary>Sets the network settings in RAM at once and returns the ones the device has afterwards (0xE0).
    /// Rejected as Range when a value is not valid; nothing changes then.</summary>
    NetworkSettings SetNetworkSettings(NetworkSettings settings);

    /// <summary>The settings in use and the state of the Ethernet link (0xE9).</summary>
    NetworkStatus GetNetworkStatus();

    /// <summary>
    /// Applies the network settings in RAM without saving them (0xEF). When they differ from the ones in use
    /// (<see cref="NetworkStatus.Pending"/>), an Ethernet link breaks after the response and the device uses the
    /// new settings at the latest 3.5 s later; a serial link is not affected. Rejected as State when the settings
    /// in RAM are not valid.
    /// </summary>
    void ApplyNetworkSettings();

    /// <summary>
    /// Saves the whole user data, network settings included, and applies the network settings like
    /// <see cref="ApplyNetworkSettings"/> (0xE7). Takes up to about 4 s. Rejected as Fail when the save failed.
    /// </summary>
    void SaveNetworkSettings();

    // ---- administrator area: rejected as UnknownCommand while locked ----

    /// <summary>Name of the running firmware (0x71): <see cref="FirmwareNames"/>.</summary>
    string GetFirmwareName();
}
