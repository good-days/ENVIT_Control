using System.Net;
using System.Net.Sockets;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;

namespace ENVIT_Control.Transport.Tests;

/// <summary>Opening links with the transports of the DLL (Instruction v00.00.03 section 3). No device is needed:
/// the Ethernet tests use the loopback address of this PC.</summary>
public class ProtocolDeviceConnectorTests
{
    private readonly ProtocolDeviceConnector _connector = new();

    [Fact]
    public void GetSerialPortNames_ReturnsAList()
    {
        IReadOnlyList<string> names = _connector.GetSerialPortNames();

        Assert.NotNull(names);
        Assert.All(names, name => Assert.StartsWith("COM", name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Open_SerialPortThatDoesNotExist_Fails()
    {
        const string port = "COM254";
        Assert.DoesNotContain(port, _connector.GetSerialPortNames());

        var ex = Assert.Throws<LinkOpenException>(() => _connector.Open(new SerialLink(port)));

        Assert.Equal(LinkOpenFailure.PortNotFound, ex.Failure);
        Assert.StartsWith("COM254:", ex.Message);
    }

    [Fact]
    public void Open_Udp_OpensWithoutADevice()
    {
        var link = new EthernetLink(EthernetProtocol.Udp, IPAddress.Loopback, FreeTcpPort());

        using IControlDevice device = _connector.Open(link);

        Assert.Equal(link.DisplayName, device.LinkName);
    }

    [Fact]
    public void Open_Tcp_ConnectsToAListener()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var link = new EthernetLink(EthernetProtocol.Tcp, IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);

        using IControlDevice device = _connector.Open(link);

        Assert.Equal(link.DisplayName, device.LinkName);
        using Socket accepted = listener.AcceptSocket();
        Assert.True(accepted.Connected);
    }

    [Fact]
    public void Open_Tcp_ToAClosedPort_IsRefused()
    {
        var link = new EthernetLink(EthernetProtocol.Tcp, IPAddress.Loopback, FreeTcpPort());

        var ex = Assert.Throws<LinkOpenException>(() => _connector.Open(link));

        Assert.Equal(LinkOpenFailure.Refused, ex.Failure);
        Assert.IsType<SocketException>(ex.InnerException);
    }

    [Fact]
    public void Open_Tcp_SilentDevice_AnswersATimeoutThroughTheDevice()
    {
        // A connected TCP peer that never answers: the open succeeds, the first request times out.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var link = new EthernetLink(EthernetProtocol.Tcp, IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using IControlDevice device = _connector.Open(link);
        using Socket accepted = listener.AcceptSocket();

        var ex = Assert.Throws<DeviceException>(() => device.GetVersion());

        Assert.Equal(DeviceFailure.Timeout, ex.Failure);
    }

    [Theory]
    [InlineData(SocketError.ConnectionRefused, LinkOpenFailure.Refused)]
    [InlineData(SocketError.TimedOut, LinkOpenFailure.TimedOut)]
    [InlineData(SocketError.HostUnreachable, LinkOpenFailure.Unreachable)]
    [InlineData(SocketError.NetworkUnreachable, LinkOpenFailure.Unreachable)]
    [InlineData(SocketError.AddressAlreadyInUse, LinkOpenFailure.Other)]
    public void Classify_SocketErrors(SocketError error, LinkOpenFailure expected)
    {
        Assert.Equal(expected, ProtocolDeviceConnector.Classify(new SocketException((int)error)));
    }

    [Fact]
    public void Classify_SerialErrors()
    {
        Assert.Equal(LinkOpenFailure.PortNotFound, ProtocolDeviceConnector.Classify(new IOException("no port")));
        Assert.Equal(LinkOpenFailure.PortInUse, ProtocolDeviceConnector.Classify(new UnauthorizedAccessException("in use")));
        Assert.Equal(LinkOpenFailure.Other, ProtocolDeviceConnector.Classify(new InvalidOperationException()));
    }

    /// <summary>A TCP port of the loopback address nothing listens on at the moment.</summary>
    private static int FreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
