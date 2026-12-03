using System.Net;
using System.Net.Sockets;
using ENVIT_Control.Core.Link;

namespace ENVIT_Control.Core.Device;

/// <summary>What is wrong with network settings, in the order the fields are checked.</summary>
public enum NetworkIssue
{
    None,
    Port,
    Address,
    SubnetMask,
    Gateway,
}

/// <summary>
/// The rules the device applies to network settings (protocol DLL documentation of the Ethernet commands). The
/// program checks with the same rules before it sends, so that a value the device would reject is told at the
/// field (Plan section 7.3).
/// </summary>
public static class NetworkRules
{
    public const int PortMin = 1;

    public const int PortMax = 65535;

    /// <summary>An address a device can have: IPv4, not 0.0.0.0, not 127.x.x.x, below 224.0.0.0.</summary>
    public static bool IsHostAddress(IPAddress? address)
    {
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        byte[] b = address.GetAddressBytes();
        return !(b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0) && b[0] != 127 && b[0] < 224;
    }

    /// <summary>A subnet mask: ones from the left without a gap, /1 to /30.</summary>
    public static bool IsSubnetMask(IPAddress? mask) => PrefixLength(mask) is >= 1 and <= 30;

    /// <summary>A gateway: 0.0.0.0 (none) or an address like a host address.</summary>
    public static bool IsGateway(IPAddress? gateway) => IsNone(gateway) || IsHostAddress(gateway);

    /// <summary>0.0.0.0: no gateway.</summary>
    public static bool IsNone(IPAddress? address) =>
        address is not null && address.AddressFamily == AddressFamily.InterNetwork && ToUInt32(address) == 0;

    /// <summary>Number of leading ones of a mask, or -1 when the ones have a gap or it is no IPv4 mask.</summary>
    public static int PrefixLength(IPAddress? mask)
    {
        if (mask is null || mask.AddressFamily != AddressFamily.InterNetwork)
        {
            return -1;
        }

        uint value = ToUInt32(mask);
        int ones = 0;
        while (ones < 32 && (value & (0x8000_0000u >> ones)) != 0)
        {
            ones++;
        }

        return ones == 32 || (value << ones) == 0 ? ones : -1;
    }

    /// <summary>True when both addresses are in the same subnet of the mask.</summary>
    public static bool SameSubnet(IPAddress a, IPAddress b, IPAddress mask)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(mask);
        uint m = ToUInt32(mask);
        return (ToUInt32(a) & m) == (ToUInt32(b) & m);
    }

    private static uint ToUInt32(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }
}

/// <summary>
/// Network settings of the device (0xE0): mode, port, address, subnet mask and gateway. Read, they are the
/// settings in RAM; the device uses them after an apply or a save. The MAC address is not part of them.
/// </summary>
/// <param name="Gateway">0.0.0.0: no gateway.</param>
public sealed record NetworkSettings(EthernetProtocol Mode, int Port, IPAddress Address, IPAddress SubnetMask, IPAddress Gateway)
{
    /// <summary>The first field the device would reject, or None.</summary>
    public NetworkIssue Check() =>
        Port is < NetworkRules.PortMin or > NetworkRules.PortMax ? NetworkIssue.Port
        : !NetworkRules.IsHostAddress(Address) ? NetworkIssue.Address
        : !NetworkRules.IsSubnetMask(SubnetMask) ? NetworkIssue.SubnetMask
        : !NetworkRules.IsGateway(Gateway) ? NetworkIssue.Gateway
        : NetworkIssue.None;

    public bool IsValid => Check() == NetworkIssue.None;

    /// <summary>The link a host uses to reach a device with these settings.</summary>
    public EthernetLink ToLink() => new(Mode, Address, Port);

    /// <summary>True when a host with this address reaches the device without a gateway: same subnet.</summary>
    public bool IsReachableFrom(IPAddress hostAddress, IPAddress hostMask) =>
        NetworkRules.SameSubnet(hostAddress, Address, hostMask) && NetworkRules.SameSubnet(hostAddress, Address, SubnetMask);
}

/// <summary>
/// Network state of the device (0xE9): the settings in use, which can differ from the ones in RAM, and the state
/// of the Ethernet link.
/// </summary>
/// <param name="LinkUp">The Ethernet cable has a link partner.</param>
/// <param name="Ready">The Ethernet controller of the device works. False: Ethernet cannot be used.</param>
/// <param name="InUse">The settings the device uses at this moment.</param>
/// <param name="MacAddress">The MAC address in use, "00-08-DC-12-34-56".</param>
/// <param name="MacIsSet">True: a MAC address was set. False: the device calculates it from its unique ID.</param>
/// <param name="Pending">The settings in RAM differ from the ones in use: applying them breaks an Ethernet link.</param>
public sealed record NetworkStatus(bool LinkUp, bool Ready, NetworkSettings InUse, string MacAddress, bool MacIsSet, bool Pending);
