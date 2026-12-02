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

/// <summary>How the last write to the PSU module of a channel ended (0x9B). The values are those of the protocol.</summary>
public enum OutputError
{
    None = 0,

    /// <summary>The module did not acknowledge a write.</summary>
    Nack = 1,
    Bus = 2,

    /// <summary>The value read back differs from the one written.</summary>
    Readback = 3,

    /// <summary>The write did not progress.</summary>
    Stall = 4,

    /// <summary>Switched off: the module stopped answering.</summary>
    Lost = 5,

    /// <summary>Reserved since firmware v00.09.15.</summary>
    Fault = 6,

    /// <summary>Switched off: communication errors several times in a row.</summary>
    Cml = 7,
}

/// <summary>
/// Output state of all channels (0x9B, firmware v00.09.15 and later). Masks: bit c = channel c. A set command is
/// acknowledged before the module is written; this state shows whether the write is still pending and how it ended.
/// </summary>
/// <param name="Requested">Channels requested on.</param>
/// <param name="Actual">Channels on. A channel at brightness 0 keeps its request with the output off.</param>
/// <param name="Pending">Channels with a write that has not ended yet.</param>
/// <param name="Error">Channels whose last write ended in an error.</param>
/// <param name="Warning">Channels whose module reports a warning (temperature, output voltage, output off). Not
/// latched; the output stays on.</param>
/// <param name="Errors">Last error of each channel, index = channel.</param>
public sealed record OutputState(uint Requested, uint Actual, uint Pending, uint Error, uint Warning, IReadOnlyList<OutputError> Errors)
{
    public static OutputState None { get; } = new(0, 0, 0, 0, 0, []);

    /// <summary>The on / off part.</summary>
    public OutputMask Outputs => new(Requested, Actual);

    public OutputError ErrorOf(int channel) =>
        channel >= 0 && channel < Errors.Count ? Errors[channel] : OutputError.None;

    /// <summary>The state with the on / off state of one channel replaced.</summary>
    public OutputState With(OutputSwitch state)
    {
        OutputMask outputs = Outputs.With(state);
        return this with { Requested = outputs.Requested, Actual = outputs.Actual };
    }

    // The list is compared by its values, so two reads of the same state are equal.
    public bool Equals(OutputState? other) =>
        other is not null && Requested == other.Requested && Actual == other.Actual && Pending == other.Pending
        && Error == other.Error && Warning == other.Warning && Errors.SequenceEqual(other.Errors);

    public override int GetHashCode() => HashCode.Combine(Requested, Actual, Pending, Error, Warning);
}

/// <summary>What the periodic read brings (Plan section 5.3).</summary>
public sealed record DeviceStatus(OperationMode Mode, OutputState Output, PsuState Psu)
{
    /// <summary>On / off state of all channels.</summary>
    public OutputMask Outputs => Output.Outputs;
}

/// <summary>How serious the state of a channel is (Plan D11).</summary>
public enum ChannelCondition
{
    Normal,

    /// <summary>The channel works; something needs attention.</summary>
    Warning,

    /// <summary>The channel cannot give its output.</summary>
    Error,
}

/// <summary>Why a channel is not normal.</summary>
public enum ChannelIssue
{
    None,

    /// <summary>The device holds every output off (<see cref="PsuState.Abnormal"/>).</summary>
    DeviceAbnormal,

    /// <summary>No usable PSU module for the channel.</summary>
    NotUsable,

    /// <summary>The PSU module stopped answering.</summary>
    Lost,

    /// <summary>The last write to the PSU module ended in an error (<see cref="OutputState.Errors"/>).</summary>
    WriteError,

    /// <summary>The verification of the PSU modules is running: settings are rejected for the moment.</summary>
    VerifyRunning,

    /// <summary>The PSU module reports a warning.</summary>
    ModuleWarning,
}

/// <summary>
/// The state of one LED channel for the screen (Plan D11, Instruction v00.01.04 section 3). The one place that
/// decides it: an error when the channel cannot give its output, a warning when it works but needs attention.
/// </summary>
public sealed record ChannelHealth(ChannelCondition Condition, ChannelIssue Issue, OutputError Error = OutputError.None)
{
    public static ChannelHealth Normal { get; } = new(ChannelCondition.Normal, ChannelIssue.None);

    public static ChannelHealth Of(DeviceStatus? status, int channel)
    {
        if (status is null)
        {
            return Normal;
        }

        PsuState psu = status.Psu;
        OutputState output = status.Output;
        if (psu.Abnormal != PsuAbnormal.None)
        {
            return new ChannelHealth(ChannelCondition.Error, ChannelIssue.DeviceAbnormal);
        }

        if (psu.VerifyRunning)
        {
            // Usable and lost are not known until the verification has ended.
            return new ChannelHealth(ChannelCondition.Warning, ChannelIssue.VerifyRunning);
        }

        if (!psu.IsUsable(channel))
        {
            return new ChannelHealth(ChannelCondition.Error, ChannelIssue.NotUsable);
        }

        if (psu.IsLost(channel))
        {
            return new ChannelHealth(ChannelCondition.Error, ChannelIssue.Lost);
        }

        if (OutputMask.IsSet(output.Error, channel))
        {
            return new ChannelHealth(ChannelCondition.Error, ChannelIssue.WriteError, output.ErrorOf(channel));
        }

        return OutputMask.IsSet(output.Warning, channel)
            ? new ChannelHealth(ChannelCondition.Warning, ChannelIssue.ModuleWarning)
            : Normal;
    }
}
