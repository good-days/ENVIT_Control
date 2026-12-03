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

    // Main Window: texts made in C#.
    public const string MainModeUser = "Main_ModeUser";
    public const string MainModeAdmin = "Main_ModeAdmin";
    public const string MainBootloader = "Main_Bootloader";
    public const string MainDeviceTitle = "Main_DeviceTitle";
    public const string MainLedControl = "Main_LedControl";
    public const string MainContinuous = "Main_Continuous";
    public const string MainStrobe = "Main_Strobe";
    public const string MainSequential = "Main_Sequential";
    public const string MainNotSupported = "Main_NotSupported";
    public const string MainNotAvailableInRecovery = "Main_NotAvailableInRecovery";
    public const string MainChannelIn = "Main_ChannelIn";
    public const string MainChannelOut = "Main_ChannelOut";
    public const string MainChannelLed = "Main_ChannelLed";
    public const string MainLinkLostTitle = "Main_LinkLostTitle";

    // Message Log lines.
    public const string MsgConnected = "Msg_Connected";
    public const string MsgDevice = "Msg_Device";
    public const string MsgChannels = "Msg_Channels";
    public const string MsgBootloader = "Msg_Bootloader";
    public const string MsgProtocol = "Msg_Protocol";
    public const string MsgModeChanged = "Msg_ModeChanged";
    public const string MsgLinkLost = "Msg_LinkLost";

    // Continuous area (v00.01.02).
    public const string MainAll = "Main_All";
    public const string MsgBrightnessInvalid = "Msg_BrightnessInvalid";
    public const string MsgBrightnessRejected = "Msg_BrightnessRejected";
    public const string MsgOutputOnRejected = "Msg_OutputOnRejected";
    public const string MsgOutputOffRejected = "Msg_OutputOffRejected";
    public const string MsgAllOnPartly = "Msg_AllOnPartly";
    public const string MsgAllOffPartly = "Msg_AllOffPartly";

    // Data Save (v00.01.03).
    public const string SaveConfirmTitle = "Save_ConfirmTitle";
    public const string SaveConfirmMessage = "Save_ConfirmMessage";
    public const string MsgSaved = "Msg_Saved";
    public const string MsgSaveFailed = "Msg_SaveFailed";
    public const string ReasonFail = "Reason_Fail";

    // PSU state of the channels (v00.01.04).
    public const string HealthAbnormalVerify = "Health_Abnormal_Verify";
    public const string HealthAbnormalEmergencyStop = "Health_Abnormal_EmergencyStop";
    public const string HealthAbnormalBus = "Health_Abnormal_Bus";
    public const string HealthAbnormalUpdate = "Health_Abnormal_Update";
    public const string HealthNotUsable = "Health_NotUsable";
    public const string HealthLost = "Health_Lost";
    public const string HealthWriteError = "Health_WriteError";
    public const string HealthVerifyRunning = "Health_VerifyRunning";
    public const string HealthModuleWarning = "Health_ModuleWarning";
    public const string MsgChannelError = "Msg_ChannelError";
    public const string MsgChannelWarning = "Msg_ChannelWarning";
    public const string MsgChannelNormal = "Msg_ChannelNormal";
    public const string MsgDeviceAbnormal = "Msg_DeviceAbnormal";
    public const string MsgDeviceVerifying = "Msg_DeviceVerifying";
    public const string MsgDeviceNormal = "Msg_DeviceNormal";

    // Why a request did not work.
    public const string ReasonRange = "Reason_Range";
    public const string ReasonState = "Reason_State";
    public const string ReasonUnsupported = "Reason_Unsupported";
    public const string ReasonRejected = "Reason_Rejected";
    public const string ReasonNoAnswer = "Reason_NoAnswer";
    public const string ReasonBadAnswer = "Reason_BadAnswer";

    // Trigger Output area (v00.02.02). {0} = output name.
    public const string TrigSourceInternal = "Trig_SourceInternal";
    public const string TrigRetriggerRestart = "Trig_RetriggerRestart";
    public const string TrigRetriggerIgnore = "Trig_RetriggerIgnore";
    public const string MsgTriggerApplied = "Msg_TriggerApplied";
    public const string MsgTriggerRejected = "Msg_TriggerRejected";

    // {0} = burst length in us, {1} = trigger period in us.
    public const string TrigOutlastsRestart = "Trig_OutlastsRestart";
    public const string TrigOutlastsIgnore = "Trig_OutlastsIgnore";

    // Trigger Output counters (v00.02.03). {0} = output name.
    public const string MsgCountersClearFailed = "Msg_CountersClearFailed";
    public const string MsgCountersLate = "Msg_CountersLate";

    // Internal trigger (v00.02.04). {0} = frequency in Hz.
    public const string TrigActual = "Trig_Actual";
    public const string MsgFrequencyApplied = "Msg_FrequencyApplied";
    public const string MsgFrequencyRejected = "Msg_FrequencyRejected";

    // Read button of a Trigger Output (v00.02.06). {0} = output name.
    public const string MsgTriggerRead = "Msg_TriggerRead";
    public const string MsgTriggerReadFailed = "Msg_TriggerReadFailed";

    // Reconnect after changed network settings (v00.03.02). {0} = link name.
    public const string MsgReconnected = "Msg_Reconnected";

    // Configuration Window (v00.03.03): names of the tabs.
    public const string CfgTabNetwork = "Cfg_TabNetwork";
    public const string CfgTabCalibration = "Cfg_TabCalibration";
    public const string CfgTabUpdate = "Cfg_TabUpdate";
    public const string CfgTabFactory = "Cfg_TabFactory";
    public const string CfgTabPsu = "Cfg_TabPsu";
    public const string CfgTabSystem = "Cfg_TabSystem";

    // Network tab. {0} = MAC address.
    public const string NetMacSet = "Net_MacSet";
    public const string NetMacFromId = "Net_MacFromId";

    // {0} = UDP / TCP, {1} = address, {2} = port, {3} = subnet mask, {4} = gateway.
    public const string NetInUse = "Net_InUse";
    public const string NetGatewayNone = "Net_GatewayNone";
    public const string NetCableUp = "Net_CableUp";
    public const string NetCableDown = "Net_CableDown";
    public const string NetNotReady = "Net_NotReady";
    public const string NetLoadFailed = "Net_LoadFailed";
    public const string MsgNetworkRead = "Msg_NetworkRead";

    // {0} = reason.
    public const string MsgNetworkReadFailed = "Msg_NetworkReadFailed";

    // Network tab: Apply and Save (v00.03.04).
    public const string NetConfirmTitle = "Net_ConfirmTitle";

    // {0} = new link name.
    public const string NetConfirmBreak = "Net_ConfirmBreak";

    // {0} = new address, {1} = addresses of this PC.
    public const string NetConfirmUnreachable = "Net_ConfirmUnreachable";
    public const string NetConfirmSave = "Net_ConfirmSave";
    public const string NetConfirmContinue = "Net_ConfirmContinue";
    public const string NetBusyApplying = "Net_BusyApplying";
    public const string NetBusySaving = "Net_BusySaving";
    public const string NetBusyReconnecting = "Net_BusyReconnecting";
    public const string NetReconnectFailed = "Net_ReconnectFailed";
    public const string MsgNetworkApplied = "Msg_NetworkApplied";
    public const string MsgNetworkSaved = "Msg_NetworkSaved";

    // {0} = reason.
    public const string MsgNetworkSetRejected = "Msg_NetworkSetRejected";
    public const string MsgNetworkApplyFailed = "Msg_NetworkApplyFailed";
    public const string MsgNetworkSaveFailed = "Msg_NetworkSaveFailed";

    /// <summary>Keys bound in XAML with {l:Tr ...}.</summary>
    public static IReadOnlyList<string> XamlOnly { get; } =
    [
        "Conn_Serial", "Conn_Ethernet", "Conn_Udp", "Conn_Tcp", "Conn_RefreshToolTip", "Conn_Connect",
        "Key_Title", "Key_Message", "Key_Connect", "Key_Cancel",
        "Main_DataSave", "Main_Configuration", "Main_Disconnect", "Main_LangKorean", "Main_LangToolTip", "Main_RecoveryBanner",
        "Main_Trigger", "Main_InternalTrigger", "Main_TriggerInput", "Main_TriggerOutput",
        "Main_Continuous", "Main_Strobe", "Main_Sequential",
        "Main_Log", "Main_LogToggleToolTip", "Main_MessageLog", "Main_ProtocolLog",
        "Main_All", "Main_AllOn", "Main_AllOff", "Main_OutputOn", "Main_OutputLampToolTip", "Main_Saving",
        "Trig_Source", "Trig_Retrigger", "Trig_Delay", "Trig_Pulse", "Trig_Burst", "Trig_Apply", "Trig_Revert", "Trig_ApplyToolTip", "Trig_RevertToolTip", "Trig_DelayToolTip", "Trig_PulseToolTip", "Trig_BurstToolTip",
        "Trig_Fire", "Trig_Done", "Trig_Drop", "Trig_Restart", "Trig_Abort", "Trig_Late", "Trig_Clear", "Trig_ClearToolTip", "Trig_BusyToolTip", "Trig_FireToolTip", "Trig_DoneToolTip", "Trig_DropToolTip", "Trig_RestartToolTip", "Trig_AbortToolTip", "Trig_LateToolTip",
        "Trig_Hz", "Trig_FrequencyToolTip", "Trig_FrequencyApplyToolTip", "Trig_ActualToolTip",
        "Trig_Output", "Trig_OnOff",
        "Trig_Read", "Trig_ReadToolTip",
        "Cfg_Title", "Cfg_Close", "Net_Mode", "Net_Address", "Net_SubnetMask", "Net_Gateway", "Net_Port", "Net_Mac", "Net_Pending", "Net_AddressToolTip", "Net_SubnetMaskToolTip", "Net_GatewayToolTip", "Net_PortToolTip", "Net_ReadToolTip", "Net_RevertToolTip",
        "Net_Save", "Net_ApplyToolTip", "Net_SaveToolTip",
    ];
}
