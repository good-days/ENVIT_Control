namespace ENVIT_Control.Core.Device;

/// <summary>Why a request to the device failed.</summary>
public enum DeviceFailure
{
    /// <summary>The device answered with a NAK. <see cref="DeviceException.RejectCode"/> tells why.</summary>
    Rejected,

    /// <summary>No response arrived in time. The device may still have executed the request.</summary>
    Timeout,

    /// <summary>The port or the socket failed.</summary>
    Link,

    /// <summary>A response arrived but cannot be used.</summary>
    Response,
}

/// <summary>Code of a NAK. The values are those of the protocol (DLL: EnvitNakCode).</summary>
public enum RejectCode
{
    /// <summary>NAK without a code: the device received a damaged request frame.</summary>
    FrameError = -1,

    /// <summary>Not a NAK.</summary>
    None = 0,

    /// <summary>The device does not know the command, or the command is locked.</summary>
    UnknownCommand = 1,
    Access = 2,
    Length = 3,
    Range = 4,

    /// <summary>The command cannot be executed in the present state of the device.</summary>
    State = 5,
    Fail = 6,

    /// <summary>The content of the request is not valid, for example a wrong key.</summary>
    Invalid = 7,
    Unsupported = 8,
}

/// <summary>A request to the device failed (Instruction v00.00.02 section 2).</summary>
public sealed class DeviceException : Exception
{
    public DeviceException(
        DeviceFailure failure, byte command, string message, Exception? innerException = null, RejectCode rejectCode = RejectCode.None)
        : base(message, innerException)
    {
        Failure = failure;
        Command = command;
        RejectCode = failure == DeviceFailure.Rejected ? rejectCode : RejectCode.None;
    }

    public DeviceFailure Failure { get; }

    /// <summary>Command code of the request, 0 when it is not known.</summary>
    public byte Command { get; }

    /// <summary>The NAK code when <see cref="Failure"/> is Rejected, otherwise None.</summary>
    public RejectCode RejectCode { get; }

    /// <summary>True when the device rejected the request with <paramref name="code"/>.</summary>
    public bool IsRejected(RejectCode code) => Failure == DeviceFailure.Rejected && RejectCode == code;

    /// <summary>True when the request got no usable answer because of the link: a timeout or a link failure.</summary>
    public bool IsLinkLoss => Failure is DeviceFailure.Timeout or DeviceFailure.Link;
}
