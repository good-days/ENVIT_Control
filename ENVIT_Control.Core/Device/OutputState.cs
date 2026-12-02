namespace ENVIT_Control.Core.Device;

/// <summary>On / off state of one channel as the device answered it (Plan D25).</summary>
/// <param name="Channel">Channel, 0 based.</param>
/// <param name="Requested">The output is requested on.</param>
/// <param name="Actual">The output is on at this moment. A channel just switched on may still be off, and a channel
/// with brightness 0 stays off while it is requested on (firmware v00.09.15).</param>
public sealed record OutputSwitch(int Channel, bool Requested, bool Actual);

/// <summary>On / off state of all channels: bit c = channel c.</summary>
public sealed record OutputMask(uint Requested, uint Actual)
{
    public static OutputMask None { get; } = new(0, 0);

    public bool IsRequested(int channel) => IsSet(Requested, channel);

    public bool IsOn(int channel) => IsSet(Actual, channel);

    /// <summary>The mask with the state of one channel replaced.</summary>
    public OutputMask With(OutputSwitch state)
    {
        ArgumentNullException.ThrowIfNull(state);
        uint bit = Bit(state.Channel);
        return new OutputMask(
            state.Requested ? Requested | bit : Requested & ~bit,
            state.Actual ? Actual | bit : Actual & ~bit);
    }

    internal static bool IsSet(uint mask, int channel) => channel is >= 0 and < 32 && (mask & (1u << channel)) != 0;

    private static uint Bit(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 31);
        return 1u << channel;
    }
}

/// <summary>Why the device holds every output off. None when it is operable.</summary>
public enum PsuAbnormal
{
    None = 0,

    /// <summary>The verification of the PSU modules ended in an inhibit.</summary>
    Verify = 1,
    EmergencyStop = 2,

    /// <summary>Bus fault while an output was on.</summary>
    Bus = 3,

    /// <summary>An output could not be switched off before a firmware update.</summary>
    Update = 4,
}

/// <summary>PSU state for the user (0x97). Masks: bit c = channel c.</summary>
/// <param name="VerifyRunning">The verification of the PSU modules is running: set commands are rejected.</param>
/// <param name="OutputsReleased">The global inhibit is released: outputs may switch on.</param>
/// <param name="Usable">Channels that can be used.</param>
/// <param name="Lost">Channels whose module stopped answering.</param>
/// <param name="Fault">Channels whose module reports a status bit.</param>
public sealed record PsuState(bool VerifyRunning, bool OutputsReleased, uint Usable, uint Lost, uint Fault, PsuAbnormal Abnormal)
{
    public bool IsUsable(int channel) => OutputMask.IsSet(Usable, channel);

    public bool IsLost(int channel) => OutputMask.IsSet(Lost, channel);
}

/// <summary>What the periodic read brings (Plan section 5.3).</summary>
public sealed record DeviceStatus(OperationMode Mode, OutputMask Outputs, PsuState Psu);
