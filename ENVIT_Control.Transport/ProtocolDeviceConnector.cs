using System.Net.Sockets;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Protocol;
using ENVIT_Protocol.Transport;

namespace ENVIT_Control.Transport;

/// <summary>
/// Opens the links with the transports of the protocol DLL (Plan R1, section 7.1, Instruction v00.00.03). Nothing
/// is sent when a link is opened; a UDP link opens even when no device is at the address.
/// </summary>
public sealed class ProtocolDeviceConnector : IDeviceConnector
{
    /// <summary>Longest wait for a TCP connection, in milliseconds (DLL default, Plan section 4.4).</summary>
    public int TcpConnectTimeoutMs { get; init; } = EnvitTcpTransport.DefaultConnectTimeoutMs;

    public IReadOnlyList<string> GetSerialPortNames() => EnvitSerialTransport.GetPortNames();

    public IControlDevice Open(LinkSettings link)
    {
        ArgumentNullException.ThrowIfNull(link);
        IEnvitTransport transport;
        try
        {
            transport = link switch
            {
                SerialLink serial => new EnvitSerialTransport(serial.PortName),
                EthernetLink { Protocol: EthernetProtocol.Udp } udp => new EnvitUdpTransport(udp.Address, udp.Port),
                EthernetLink tcp => new EnvitTcpTransport(tcp.Address, tcp.Port, TcpConnectTimeoutMs),
                _ => throw new ArgumentException($"Unknown link type {link.GetType().Name}.", nameof(link)),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SocketException)
        {
            throw new LinkOpenException(Classify(ex), $"{link.DisplayName}: {ex.Message}", ex);
        }

        return new ProtocolControlDevice(transport, link.DisplayName);
    }

    /// <summary>Why the transport of the DLL could not be opened (DLL .xml, constructors of the transports).</summary>
    internal static LinkOpenFailure Classify(Exception exception) => exception switch
    {
        UnauthorizedAccessException => LinkOpenFailure.PortInUse,
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => LinkOpenFailure.Refused,
        SocketException { SocketErrorCode: SocketError.TimedOut } => LinkOpenFailure.TimedOut,
        SocketException { SocketErrorCode: SocketError.HostUnreachable or SocketError.NetworkUnreachable } => LinkOpenFailure.Unreachable,
        SocketException => LinkOpenFailure.Other,
        IOException => LinkOpenFailure.PortNotFound,
        _ => LinkOpenFailure.Other,
    };
}
