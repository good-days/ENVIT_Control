namespace ENVIT_Control.Localization;

/// <summary>
/// Keys of Strings.resx used from C#. Keys used only in XAML are listed in <see cref="XamlOnly"/> so that the test
/// of the resource files covers them too.
/// </summary>
public static class StringKeys
{
    // Connection Window: status bar.
    public const string ConnStatusIdle = "Conn_Status_Idle";
    public const string ConnStatusConnecting = "Conn_Status_Connecting";
    public const string ConnStatusConnected = "Conn_Status_Connected";
    public const string ConnStatusRefused = "Conn_Status_Refused";

    // Connection Window: input checks.
    public const string ConnInvalidNoPort = "Conn_Invalid_NoPort";
    public const string ConnInvalidAddress = "Conn_Invalid_Address";
    public const string ConnInvalidPort = "Conn_Invalid_Port";

    // Connection Window: failures. {0} = link name.
    public const string ConnFailPortNotFound = "Conn_Fail_PortNotFound";
    public const string ConnFailPortInUse = "Conn_Fail_PortInUse";
    public const string ConnFailTcpRefused = "Conn_Fail_TcpRefused";
    public const string ConnFailTcpTimedOut = "Conn_Fail_TcpTimedOut";
    public const string ConnFailUnreachable = "Conn_Fail_Unreachable";
    public const string ConnFailOther = "Conn_Fail_Other";
    public const string ConnFailNoResponse = "Conn_Fail_NoResponse";
    public const string ConnFailCommunication = "Conn_Fail_Communication";

    // Connection Window: refusals (Plan section 6.3).
    public const string ConnRefusedTitle = "Conn_Refused_Title";
    public const string ConnRefusedNotProvisioned = "Conn_Refused_NotProvisioned";
    public const string ConnRefusedUnsupportedFirmware = "Conn_Refused_UnsupportedFirmware";
    public const string ConnRefusedFirmwareTooOld = "Conn_Refused_FirmwareTooOld";
    public const string ConnRefusedWrongKey = "Conn_Refused_WrongKey";

    // Key dialog.
    public const string KeyInvalid = "Key_Invalid";

    /// <summary>Keys bound in XAML with {l:Tr ...}.</summary>
    public static IReadOnlyList<string> XamlOnly { get; } =
    [
        "Conn_Serial", "Conn_Ethernet", "Conn_Udp", "Conn_Tcp", "Conn_RefreshToolTip", "Conn_Connect",
        "Key_Title", "Key_Message", "Key_Connect", "Key_Cancel",
    ];
}
