using System.Globalization;
using System.Net;
using System.Net.Sockets;
using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Link;

/// <summary>How the program reaches the device (Plan section 7.1).</summary>
public abstract record LinkSettings
{
    /// <summary>Name for the screen and the log, for example "COM10" or "UDP 192.168.0.100:1000".</summary>
    public abstract string DisplayName { get; }
}

/// <summary>RS-232. The speed is fixed (Plan D7).</summary>
public sealed record SerialLink : LinkSettings
{
    public const int BaudRate = 115200;

    public SerialLink(string portName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);
        PortName = portName;
    }

    public string PortName { get; }

    public override string DisplayName => PortName;
}

public enum EthernetProtocol
{
    Udp,
    Tcp,
}

/// <summary>Ethernet, UDP or TCP, to an IPv4 address.</summary>
public sealed record EthernetLink : LinkSettings
{
    /// <summary>Address of a device with default settings, and of the recovery mode (Plan section 4.3).</summary>
    public static IPAddress DefaultAddress { get; } = new([192, 168, 0, 100]);

    public const int DefaultPort = 1000;

    public EthernetLink(EthernetProtocol protocol, IPAddress address, int port)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("The address must be an IPv4 address.", nameof(address));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        Protocol = protocol;
        Address = address;
        Port = port;
    }

    public EthernetProtocol Protocol { get; }

    public IPAddress Address { get; }

    public int Port { get; }

    public override string DisplayName =>
        string.Create(CultureInfo.InvariantCulture, $"{(Protocol == EthernetProtocol.Udp ? "UDP" : "TCP")} {Address}:{Port}");
}

/// <summary>Why a link could not be opened (Plan section 7.1).</summary>
public enum LinkOpenFailure
{
    /// <summary>Serial: the port does not exist or could not be set up.</summary>
    PortNotFound,

    /// <summary>Serial: the port is in use.</summary>
    PortInUse,

    /// <summary>TCP: the device has a connection already.</summary>
    Refused,

    /// <summary>TCP: no answer. No device at the address, or it is in UDP mode or uses another port.</summary>
    TimedOut,

    /// <summary>TCP: the address cannot be reached.</summary>
    Unreachable,

    Other,
}

/// <summary>A link could not be opened. Nothing was sent to the device.</summary>
public sealed class LinkOpenException(LinkOpenFailure failure, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public LinkOpenFailure Failure { get; } = failure;
}

/// <summary>Opens links (implemented by ENVIT_Control.Transport with the protocol DLL).</summary>
public interface IDeviceConnector
{
    /// <summary>Serial port names of this PC.</summary>
    IReadOnlyList<string> GetSerialPortNames();

    /// <summary>Opens the link. Nothing is sent. The caller disposes the device.</summary>
    /// <exception cref="LinkOpenException">The link could not be opened.</exception>
    IControlDevice Open(LinkSettings link);
}
