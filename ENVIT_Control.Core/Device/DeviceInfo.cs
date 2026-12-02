namespace ENVIT_Control.Core.Device;

/// <summary>Operation mode of the device. Bit n of the mode mask is value n.</summary>
public enum OperationMode
{
    Continuous = 0,
    Strobe = 1,
    Sequential = 2,
}

/// <summary>Names the firmware answers (Plan section 6.3).</summary>
public static class FirmwareNames
{
    public const string Application = "PSU_MAIN_APP";
    public const string Bootloader = "PSU_MAIN_BL";
}

/// <summary>
/// What the program needs to build its screen (Plan D9): read once at connection. A device that has not been
/// provisioned answers 0 LED channels and empty texts.
/// </summary>
public sealed record DeviceInfo(
    string ModelName,
    string SerialNumber,
    int LedChannels,
    int TriggerInputs,
    int TriggerOutputs,
    int Motors,
    byte ModeMask,
    byte ModeDefined,
    int BrightnessMax)
{
    /// <summary>Oldest application the program works with (Plan section 4.1): v00.09.15 answers the output state
    /// with the warning mask, which the protocol DLL 0.10.2 needs. The device information read came with
    /// v00.09.14.</summary>
    public static Version MinimumFirmware { get; } = new(0, 9, 15);

    /// <summary>False for a device without factory data (Plan D8).</summary>
    public bool IsProvisioned => LedChannels >= 1;

    /// <summary>True when the device supports <paramref name="mode"/>.</summary>
    public bool Supports(OperationMode mode) => (ModeMask & (1 << (int)mode)) != 0;
}
