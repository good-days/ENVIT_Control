using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Connection;

/// <summary>How the program is connected (Plan D5).</summary>
public enum AccessMode
{
    User,
    Admin,
}

/// <summary>What runs on the device.</summary>
public enum DeviceState
{
    Application,

    /// <summary>Bootloader (recovery mode): only the firmware update is offered, in Admin Mode (Plan D8).</summary>
    Bootloader,
}

public enum ConnectStatus
{
    Connected,

    /// <summary>The device answered, and the program does not connect to it (Plan section 6.3).</summary>
    Refused,

    /// <summary>A request failed.</summary>
    Failed,
}

public enum RefusalReason
{
    None,

    /// <summary>No factory data: 0 LED channels.</summary>
    NotProvisioned,

    /// <summary>User Mode: the device does not know the device information read. It is in the bootloader, or its
    /// application is older than v00.09.14; the two cannot be told apart without a key.</summary>
    UnsupportedFirmware,

    /// <summary>Admin Mode: the application is older than v00.09.14.</summary>
    FirmwareTooOld,

    /// <summary>Admin Mode: the device did not accept the key.</summary>
    WrongKey,
}

/// <summary>Result of <see cref="ConnectionSequence.Run"/>.</summary>
public sealed record ConnectResult
{
    public required ConnectStatus Status { get; init; }

    public required AccessMode Mode { get; init; }

    public RefusalReason Refusal { get; init; }

    public DeviceState State { get; init; }

    /// <summary>Version of the running firmware, when it was read.</summary>
    public Version? FirmwareVersion { get; init; }

    /// <summary>Firmware name, read in Admin Mode only.</summary>
    public string? FirmwareName { get; init; }

    /// <summary>Device information of a connected application.</summary>
    public DeviceInfo? Info { get; init; }

    /// <summary>Operation mode of a connected application.</summary>
    public OperationMode? OperationMode { get; init; }

    /// <summary>Step that failed, when <see cref="Status"/> is Failed.</summary>
    public string? FailedStep { get; init; }

    /// <summary>The failure, when <see cref="Status"/> is Failed.</summary>
    public DeviceException? Error { get; init; }

    public bool IsConnected => Status == ConnectStatus.Connected;
}
