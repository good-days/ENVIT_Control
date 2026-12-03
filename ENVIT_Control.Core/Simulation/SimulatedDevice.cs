using System.Net;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;

namespace ENVIT_Control.Core.Simulation;

/// <summary>
/// A device without hardware, for tests and screen development (Instruction v00.00.02 section 6). It follows the
/// firmware where the connection judgement depends on it: the bootloader knows six commands, a locked
/// administrator command is an unknown command, and a wrong key locks the area. The program has no way to connect
/// to it from the screen. The keys here are made-up values of the simulation.
/// </summary>
public sealed class SimulatedDevice : IControlDevice
{
    public const byte CommandVersion = 0xF0;
    public const byte CommandDeviceInfo = 0xF3;
    public const byte CommandOperationMode = 0xF4;
    public const byte CommandAdmin = 0xFE;
    public const byte CommandFirmwareName = 0x71;
    public const byte CommandBrightness = 0xCC;
    public const byte CommandOutput = 0xCD;
    public const byte CommandOutputMask = 0x99;
    public const byte CommandOutputState = 0x9B;
    public const byte CommandPsuState = 0x97;
    public const byte CommandSave = 0xFF;
    public const byte CommandTriggerAll = 0xA3;
    public const byte CommandTriggerOnOff = 0xA4;
    public const byte CommandInternalTrigger = 0xA8;
    public const byte CommandTriggerCounters = 0xA9;

    private readonly int[] _brightness = new int[32];
    private readonly List<(int Channel, int Value)> _brightnessRequests = [];

    private readonly System.Threading.Lock _lock = new();
    private readonly List<string> _calls = [];

    public string LinkName { get; init; } = "SIM";

    public event EventHandler<DeviceTraceEventArgs>? Trace;

    /// <summary>"PSU_MAIN_APP" or "PSU_MAIN_BL".</summary>
    public string FirmwareName { get; set; } = FirmwareNames.Application;

    public Version FirmwareVersion { get; set; } = new(0, 9, 15);

    public DeviceInfo Info { get; set; } = DefaultInfo;

    public OperationMode OperationMode { get; set; } = OperationMode.Continuous;

    /// <summary>False: an application older than v00.09.14, which does not know the device information read.</summary>
    public bool SupportsDeviceInfo { get; set; } = true;

    /// <summary>Key the application and the bootloader accept.</summary>
    public byte[] MasterKey { get; set; } = "SIM-MASTER-KEY"u8.ToArray();

    /// <summary>Key of this device, accepted by the application only. Null when none is set.</summary>
    public byte[]? AdminKey { get; set; } = "SIM-ADMIN-KEY"u8.ToArray();

    /// <summary>State of the administrator area of the link.</summary>
    public bool Unlocked { get; set; }

    /// <summary>False: no response arrives (Timeout).</summary>
    public bool Responding { get; set; } = true;

    /// <summary>True: the port or socket fails (Link).</summary>
    public bool LinkBroken { get; set; }

    /// <summary>Called with the method name before every request; a returned exception is thrown instead of the
    /// answer.</summary>
    public Func<string, DeviceException?>? Fault { get; set; }

    public bool IsBootloader => FirmwareName == FirmwareNames.Bootloader;

    public bool IsDisposed { get; private set; }

    /// <summary>Names of the methods called so far, in order.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_lock)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Information of a provisioned board as the firmware v00.09.14 answers it: no trigger input, two
    /// trigger outputs, Continuous only.</summary>
    public static DeviceInfo DefaultInfo { get; } = new(
        ModelName: "EVSRC-SIM4",
        SerialNumber: "SIM000001",
        LedChannels: 4,
        TriggerInputs: 0,
        TriggerOutputs: 2,
        Motors: 0,
        ModeMask: 0x01,
        ModeDefined: 0x07,
        BrightnessMax: 1023);

    /// <summary>Information of a board without factory data.</summary>
    public static DeviceInfo NotProvisionedInfo { get; } = new(
        ModelName: string.Empty,
        SerialNumber: string.Empty,
        LedChannels: 0,
        TriggerInputs: 0,
        TriggerOutputs: 2,
        Motors: 0,
        ModeMask: 0x01,
        ModeDefined: 0x07,
        BrightnessMax: 1023);

    public static SimulatedDevice Provisioned() => new();

    public static SimulatedDevice NotProvisioned() => new() { Info = NotProvisionedInfo };

    /// <summary>A device in the bootloader (recovery mode).</summary>
    public static SimulatedDevice Bootloader() => new() { FirmwareName = FirmwareNames.Bootloader, FirmwareVersion = new(0, 3, 6) };

    /// <summary>The application v00.09.14: it knows the device information, and its output state has the old
    /// length the protocol DLL does not read.</summary>
    public static SimulatedDevice Application0914() => new() { FirmwareVersion = new(0, 9, 14), SwitchesOffDarkChannels = false };

    /// <summary>An application older than v00.09.14.</summary>
    public static SimulatedDevice OldApplication() => new() { FirmwareVersion = new(0, 9, 13), SupportsDeviceInfo = false };

    public Version GetVersion()
    {
        Enter(nameof(GetVersion), CommandVersion);
        return Leave(CommandVersion, FirmwareVersion);
    }

    public bool IsUnlocked()
    {
        Enter(nameof(IsUnlocked), CommandAdmin);
        return Leave(CommandAdmin, Unlocked);
    }

    public void Unlock(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Enter(nameof(Unlock), CommandAdmin);
        bool accepted = key.AsSpan().SequenceEqual(MasterKey)
            || (!IsBootloader && AdminKey is not null && key.AsSpan().SequenceEqual(AdminKey));
        Unlocked = accepted;
        if (!accepted)
        {
            throw Reject(CommandAdmin, RejectCode.Invalid);
        }

        Leave(CommandAdmin, true);
    }

    public void Lock()
    {
        Enter(nameof(Lock), CommandAdmin);
        Unlocked = false;
        Leave(CommandAdmin, true);
    }

    public DeviceInfo GetDeviceInfo()
    {
        Enter(nameof(GetDeviceInfo), CommandDeviceInfo);
        if (IsBootloader || !SupportsDeviceInfo)
        {
            throw Reject(CommandDeviceInfo, RejectCode.UnknownCommand);
        }

        return Leave(CommandDeviceInfo, Info);
    }

    public OperationMode GetOperationMode()
    {
        Enter(nameof(GetOperationMode), CommandOperationMode);
        if (IsBootloader)
        {
            throw Reject(CommandOperationMode, RejectCode.UnknownCommand);
        }

        return Leave(CommandOperationMode, OperationMode);
    }

    // ---- Continuous brightness, on / off, PSU state, save (Instruction v00.01.01 section 5) ----

    /// <summary>Brightness of the LED channels of the device, index = channel.</summary>
    public IReadOnlyList<int> Brightness => [.. _brightness.Take(Info.LedChannels)];

    /// <summary>Channels requested on, bit c = channel c.</summary>
    public uint OutputsRequested { get; set; }

    /// <summary>Channels that are on: requested, usable, not lost, the device operable, and with the rule of the
    /// firmware for brightness 0.</summary>
    public uint OutputsOn
    {
        get
        {
            if (Abnormal != PsuAbnormal.None || VerifyRunning)
            {
                return 0;
            }

            uint on = OutputsRequested & Usable & ~LostChannels;
            if (SwitchesOffDarkChannels)
            {
                for (int c = 0; c < 32; c++)
                {
                    if (_brightness[c] == 0)
                    {
                        on &= ~(1u << c);
                    }
                }
            }

            return on;
        }
    }

    /// <summary>True: firmware v00.09.15 and later, a channel with brightness 0 stays off while it is requested on.
    /// False: firmware v00.09.14.</summary>
    public bool SwitchesOffDarkChannels { get; set; } = true;

    /// <summary>Usable channels. Null: every LED channel of the device.</summary>
    public uint? UsableChannels { get; set; }

    public uint LostChannels { get; set; }

    public uint FaultChannels { get; set; }

    public PsuAbnormal Abnormal { get; set; }

    public bool VerifyRunning { get; set; }

    /// <summary>Number of saves the device accepted.</summary>
    public int SaveCount { get; private set; }

    /// <summary>True: the save is rejected as Fail.</summary>
    public bool SaveFails { get; set; }

    private uint Usable => UsableChannels ?? (Info.LedChannels >= 32 ? uint.MaxValue : (1u << Info.LedChannels) - 1);

    public IReadOnlyList<int> GetBrightnessAll()
    {
        Enter(nameof(GetBrightnessAll), CommandBrightness);
        RejectInBootloader(CommandBrightness);
        return Leave(CommandBrightness, Brightness);
    }

    /// <summary>Brightness requests the device received, as (channel, value); channel -1 = every channel.</summary>
    public IReadOnlyList<(int Channel, int Value)> BrightnessRequests
    {
        get
        {
            lock (_lock)
            {
                return [.. _brightnessRequests];
            }
        }
    }

    public int SetBrightness(int channel, int value)
    {
        lock (_lock)
        {
            _brightnessRequests.Add((channel, value));
        }

        Enter(nameof(SetBrightness), CommandBrightness);
        RejectInBootloader(CommandBrightness);

        // Range first: a rejected request leaves the mode unchanged. A channel without a module has no model.
        if (channel < 0 || channel >= Info.LedChannels || value < 0 || value > Info.BrightnessMax)
        {
            throw Reject(CommandBrightness, RejectCode.Range);
        }

        OperationMode = OperationMode.Continuous;
        RejectWhileNotOperable(CommandBrightness);
        _brightness[channel] = value;
        return Leave(CommandBrightness, value);
    }

    public IReadOnlyList<int> SetBrightnessAll(int value)
    {
        lock (_lock)
        {
            _brightnessRequests.Add((-1, value));
        }

        Enter(nameof(SetBrightnessAll), CommandBrightness);
        RejectInBootloader(CommandBrightness);
        if (value < 0 || value > Info.BrightnessMax)
        {
            throw Reject(CommandBrightness, RejectCode.Range);
        }

        OperationMode = OperationMode.Continuous;
        RejectWhileNotOperable(CommandBrightness);
        uint usable = Usable & ~LostChannels;
        if (usable == 0)
        {
            throw Reject(CommandBrightness, RejectCode.State);
        }

        for (int c = 0; c < Info.LedChannels; c++)
        {
            if ((usable & (1u << c)) != 0)
            {
                _brightness[c] = value;
            }
        }

        return Leave(CommandBrightness, Brightness);
    }

    public OutputSwitch SetOutput(int channel, bool on)
    {
        Enter(nameof(SetOutput), CommandOutput);
        RejectInBootloader(CommandOutput);
        if (channel is < 0 or > 31)
        {
            throw Reject(CommandOutput, RejectCode.Range);
        }

        OperationMode = OperationMode.Continuous;
        uint bit = 1u << channel;
        if (VerifyRunning || (on && (Abnormal != PsuAbnormal.None || (Usable & ~LostChannels & bit) == 0)))
        {
            // Switching off is accepted in every state once the verification has ended.
            throw Reject(CommandOutput, RejectCode.State);
        }

        OutputsRequested = on ? OutputsRequested | bit : OutputsRequested & ~bit;
        return Leave(CommandOutput, new OutputSwitch(channel, on, (OutputsOn & bit) != 0));
    }

    public OutputMask GetOutputMask()
    {
        Enter(nameof(GetOutputMask), CommandOutputMask);
        RejectInBootloader(CommandOutputMask);
        return Leave(CommandOutputMask, new OutputMask(OutputsRequested, OutputsOn));
    }

    /// <summary>Channels with a write that has not ended yet.</summary>
    public uint PendingChannels { get; set; }

    /// <summary>Channels whose module reports a warning.</summary>
    public uint WarningChannels { get; set; }

    /// <summary>Last write error per channel. A channel that is not listed has none.</summary>
    public Dictionary<int, OutputError> WriteErrors { get; } = [];

    public OutputState GetOutputState()
    {
        Enter(nameof(GetOutputState), CommandOutputState);
        RejectInBootloader(CommandOutputState);
        var errors = new OutputError[32];
        uint errorMask = 0;
        foreach ((int channel, OutputError error) in WriteErrors)
        {
            errors[channel] = error;
            if (error != OutputError.None)
            {
                errorMask |= 1u << channel;
            }
        }

        return Leave(CommandOutputState, new OutputState(OutputsRequested, OutputsOn, PendingChannels, errorMask, WarningChannels, errors));
    }

    public PsuState GetPsuState()
    {
        Enter(nameof(GetPsuState), CommandPsuState);
        RejectInBootloader(CommandPsuState);
        return Leave(CommandPsuState, new PsuState(
            VerifyRunning, Abnormal == PsuAbnormal.None && !VerifyRunning, Usable, LostChannels, FaultChannels, Abnormal));
    }

    public void SaveUserData()
    {
        Enter(nameof(SaveUserData), CommandSave);
        RejectInBootloader(CommandSave);
        if (SaveFails)
        {
            throw Reject(CommandSave, RejectCode.Fail);
        }

        SaveCount++;
        NetworkSaved = NetworkInRam;        // the whole user data is saved; the network settings are not applied by it
        Leave(CommandSave, true);
    }

    // ---- network settings (Instruction v00.03.01 section 4) ----

    public const byte CommandNetworkAll = 0xE0;
    public const byte CommandNetworkSave = 0xE7;
    public const byte CommandNetworkStatus = 0xE9;
    public const byte CommandNetworkApply = 0xEF;

    /// <summary>Settings of a device without saved user data: UDP 192.168.0.100:1000 (Plan section 4.3). The subnet
    /// mask and the gateway are made-up values of the simulation.</summary>
    public static NetworkSettings DefaultNetwork { get; } = new(
        EthernetProtocol.Udp, EthernetLink.DefaultPort, EthernetLink.DefaultAddress, new IPAddress([255, 255, 255, 0]), IPAddress.Any);

    /// <summary>Settings in RAM: what the set command changes.</summary>
    public NetworkSettings NetworkInRam { get; set; } = DefaultNetwork;

    /// <summary>Settings the device uses: they follow the ones in RAM at an apply or a save.</summary>
    public NetworkSettings NetworkInUse { get; set; } = DefaultNetwork;

    /// <summary>Settings in the saved user data: what a reset brings back.</summary>
    public NetworkSettings NetworkSaved { get; set; } = DefaultNetwork;

    /// <summary>A made-up MAC address.</summary>
    public string MacAddress { get; set; } = "02-00-00-51-4D-01";

    public bool MacIsSet { get; set; }

    public bool EthernetLinkUp { get; set; } = true;

    public bool EthernetReady { get; set; } = true;

    /// <summary>The link this object was opened over (<see cref="Open"/>). Null: not told, treated as serial.</summary>
    public LinkSettings? OpenedOver { get; private set; }

    /// <summary>How often the settings in use changed.</summary>
    public int NetworkApplyCount { get; private set; }

    /// <summary>
    /// Opens a link to this board, as a connector does. A serial link always answers. A UDP link opens in any
    /// case and answers only when it matches the settings in use; a TCP link that does not match is refused. A
    /// new Ethernet link starts with the administrator area locked (Plan section 4.3).
    /// </summary>
    public SimulatedDevice Open(LinkSettings link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (link is EthernetLink ethernet)
        {
            bool matches = EthernetReady && EthernetLinkUp && ethernet == NetworkInUse.ToLink();
            if (ethernet.Protocol == EthernetProtocol.Tcp && !matches)
            {
                throw new LinkOpenException(LinkOpenFailure.Refused, "Simulated: no TCP server at this address.");
            }

            Responding = matches;
            Unlocked = false;
        }
        else
        {
            Responding = true;
        }

        OpenedOver = link;
        IsDisposed = false;
        return this;
    }

    public NetworkSettings GetNetworkSettings()
    {
        Enter(nameof(GetNetworkSettings), CommandNetworkAll);
        RejectInBootloader(CommandNetworkAll);
        return Leave(CommandNetworkAll, NetworkInRam);
    }

    public NetworkSettings SetNetworkSettings(NetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Enter(nameof(SetNetworkSettings), CommandNetworkAll);
        RejectInBootloader(CommandNetworkAll);
        if (!settings.IsValid)
        {
            throw Reject(CommandNetworkAll, RejectCode.Range);
        }

        NetworkInRam = settings;
        return Leave(CommandNetworkAll, settings);
    }

    public NetworkStatus GetNetworkStatus()
    {
        Enter(nameof(GetNetworkStatus), CommandNetworkStatus);
        RejectInBootloader(CommandNetworkStatus);
        return Leave(CommandNetworkStatus, new NetworkStatus(
            EthernetLinkUp, EthernetReady, NetworkInUse, MacAddress, MacIsSet, Pending: NetworkInRam != NetworkInUse));
    }

    public void ApplyNetworkSettings()
    {
        Enter(nameof(ApplyNetworkSettings), CommandNetworkApply);
        RejectInBootloader(CommandNetworkApply);
        Leave(CommandNetworkApply, true);
        UseNetworkInRam();
    }

    public void SaveNetworkSettings()
    {
        Enter(nameof(SaveNetworkSettings), CommandNetworkSave);
        RejectInBootloader(CommandNetworkSave);
        if (SaveFails)
        {
            throw Reject(CommandNetworkSave, RejectCode.Fail);
        }

        SaveCount++;
        NetworkSaved = NetworkInRam;
        Leave(CommandNetworkSave, true);
        UseNetworkInRam();
    }

    /// <summary>After the response: the device starts to use the settings in RAM. When they differ, an Ethernet link
    /// gets no more answers and its administrator unlock is gone; a serial link goes on.</summary>
    private void UseNetworkInRam()
    {
        if (NetworkInRam == NetworkInUse)
        {
            return;
        }

        NetworkInUse = NetworkInRam;
        NetworkApplyCount++;
        if (OpenedOver is EthernetLink)
        {
            Responding = false;
            Unlocked = false;
        }
    }

    // ---- Trigger Outputs and the internal trigger source (Instruction v00.02.01 section 4) ----

    private readonly TriggerOutputSettings[] _triggerOutputs =
    [
        DefaultTriggerOutput(0), DefaultTriggerOutput(1),
    ];

    private readonly TriggerOutputCounters[] _triggerCounters =
    [
        TriggerOutputCounters.Zero(0), TriggerOutputCounters.Zero(1),
    ];

    private readonly List<TriggerOutputSettings> _triggerSets = [];

    /// <summary>Settings of a Trigger Output after a reset without saved user data (firmware defaults).</summary>
    public static TriggerOutputSettings DefaultTriggerOutput(int output) =>
        new(output, On: false, TriggerOutputSettings.SourceInternal, RetriggerMode.Restart, Delay: 10, Pulse: 10, Burst: 1);

    /// <summary>Settings of the Trigger Outputs, index = output.</summary>
    public IReadOnlyList<TriggerOutputSettings> TriggerOutputs => [.. _triggerOutputs];

    /// <summary>Every accepted set of all settings (0xA3), in order.</summary>
    public IReadOnlyList<TriggerOutputSettings> TriggerSets
    {
        get
        {
            lock (_lock)
            {
                return [.. _triggerSets];
            }
        }
    }

    /// <summary>Frequency set for the internal trigger source.</summary>
    public int InternalTriggerHz { get; set; } = 1;

    /// <summary>The clock the simulated timer divides. A made-up rule of the simulation: the device answers its
    /// own value.</summary>
    public const long InternalTriggerClockHz = 240_000_000;

    /// <summary>What the simulated timer makes of a frequency, in 1/1000 Hz.</summary>
    public static long ActualMilliHzOf(int hz)
    {
        long divider = (long)Math.Round((double)InternalTriggerClockHz / hz, MidpointRounding.AwayFromZero);
        // Rounded to the nearest mHz, as the device answers (999 Hz: 999001 mHz, measured 2026-12-02).
        return (InternalTriggerClockHz * 1000 + divider / 2) / divider;
    }

    /// <summary>Sets a Trigger Output as if it had been set before the connection.</summary>
    public void PresetTrigger(TriggerOutputSettings settings) => _triggerOutputs[settings.Output] = settings;

    /// <summary>Sets the counters of a Trigger Output as the device would have counted them.</summary>
    public void PresetCounters(TriggerOutputCounters counters) => _triggerCounters[counters.Output] = counters;

    public TriggerOutputSettings GetTriggerOutput(int output)
    {
        Enter(nameof(GetTriggerOutput), CommandTriggerAll);
        RejectInBootloader(CommandTriggerAll);
        CheckOutput(CommandTriggerAll, output);
        return Leave(CommandTriggerAll, _triggerOutputs[output]);
    }

    public TriggerOutputSettings SetTriggerOutput(TriggerOutputSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Enter(nameof(SetTriggerOutput), CommandTriggerAll);
        RejectInBootloader(CommandTriggerAll);
        CheckOutput(CommandTriggerAll, settings.Output);
        if (!settings.IsInRange)
        {
            throw Reject(CommandTriggerAll, RejectCode.Range);
        }

        // Range first, then the source the device does not have (firmware: check_fields).
        if (settings.Source != TriggerOutputSettings.SourceInternal && settings.Source > Info.TriggerInputs)
        {
            throw Reject(CommandTriggerAll, RejectCode.Unsupported);
        }

        Reprogram(settings.Output);
        _triggerOutputs[settings.Output] = settings;
        lock (_lock)
        {
            _triggerSets.Add(settings);
        }

        return Leave(CommandTriggerAll, settings);
    }

    public bool SetTriggerOutputOn(int output, bool on)
    {
        Enter(nameof(SetTriggerOutputOn), CommandTriggerOnOff);
        RejectInBootloader(CommandTriggerOnOff);
        CheckOutput(CommandTriggerOnOff, output);
        Reprogram(output);
        _triggerOutputs[output] = _triggerOutputs[output] with { On = on };
        return Leave(CommandTriggerOnOff, on);
    }

    public TriggerOutputCounters GetTriggerCounters(int output)
    {
        Enter(nameof(GetTriggerCounters), CommandTriggerCounters);
        RejectInBootloader(CommandTriggerCounters);
        CheckOutput(CommandTriggerCounters, output);
        return Leave(CommandTriggerCounters, _triggerCounters[output]);
    }

    public TriggerOutputCounters ClearTriggerCounters(int output)
    {
        Enter(nameof(ClearTriggerCounters), CommandTriggerCounters);
        RejectInBootloader(CommandTriggerCounters);
        CheckOutput(CommandTriggerCounters, output);

        // A running burst goes on: only the numbers go to 0.
        _triggerCounters[output] = TriggerOutputCounters.Zero(output) with { Busy = _triggerCounters[output].Busy };
        return Leave(CommandTriggerCounters, _triggerCounters[output]);
    }

    public InternalTriggerFrequency GetInternalTriggerFrequency()
    {
        Enter(nameof(GetInternalTriggerFrequency), CommandInternalTrigger);
        RejectInBootloader(CommandInternalTrigger);
        return Leave(CommandInternalTrigger, new InternalTriggerFrequency(InternalTriggerHz, ActualMilliHzOf(InternalTriggerHz)));
    }

    public InternalTriggerFrequency SetInternalTriggerFrequency(int hz)
    {
        Enter(nameof(SetInternalTriggerFrequency), CommandInternalTrigger);
        RejectInBootloader(CommandInternalTrigger);
        if (hz is < InternalTriggerFrequency.HzMin or > InternalTriggerFrequency.HzMax)
        {
            throw Reject(CommandInternalTrigger, RejectCode.Range);
        }

        InternalTriggerHz = hz;
        return Leave(CommandInternalTrigger, new InternalTriggerFrequency(hz, ActualMilliHzOf(hz)));
    }

    private void CheckOutput(byte command, int output)
    {
        if (output is < 0 or >= TriggerOutputSettings.MaxOutputs)
        {
            throw Reject(command, RejectCode.Range);
        }
    }

    /// <summary>Every accepted set reprograms the output: a burst that runs is stopped and counted as aborted.</summary>
    private void Reprogram(int output)
    {
        TriggerOutputCounters counters = _triggerCounters[output];
        if (counters.Busy)
        {
            _triggerCounters[output] = counters with { Busy = false, Abort = counters.Abort + 1 };
        }
    }

    /// <summary>Sets a brightness as if it had been set before the connection.</summary>
    public void Preset(int channel, int brightness) => _brightness[channel] = brightness;

    private void RejectInBootloader(byte command)
    {
        if (IsBootloader)
        {
            throw Reject(command, RejectCode.UnknownCommand);
        }
    }

    private void RejectWhileNotOperable(byte command)
    {
        if (VerifyRunning || Abnormal != PsuAbnormal.None)
        {
            throw Reject(command, RejectCode.State);
        }
    }

    public string GetFirmwareName()
    {
        Enter(nameof(GetFirmwareName), CommandFirmwareName);
        if (!Unlocked)
        {
            // The administrator area is hidden while it is locked.
            throw Reject(CommandFirmwareName, RejectCode.UnknownCommand);
        }

        return Leave(CommandFirmwareName, FirmwareName);
    }

    public void Dispose() => IsDisposed = true;

    private void Enter(string method, byte command)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        lock (_lock)
        {
            _calls.Add(method);
        }

        if (LinkBroken)
        {
            throw new DeviceException(DeviceFailure.Link, command, "Simulated link failure.");
        }

        // The request leaves the PC even when no response comes back. The data is the command code only.
        Trace?.Invoke(this, new DeviceTraceEventArgs(DeviceTraceKind.Sent, DateTime.UtcNow, [command]));

        if (!Responding)
        {
            throw new DeviceException(DeviceFailure.Timeout, command, "Simulated timeout.");
        }

        DeviceException? fault = Fault?.Invoke(method);
        if (fault is not null)
        {
            throw fault;
        }
    }

    private T Leave<T>(byte command, T value)
    {
        Trace?.Invoke(this, new DeviceTraceEventArgs(DeviceTraceKind.Received, DateTime.UtcNow, [command]));
        return value;
    }

    private DeviceException Reject(byte command, RejectCode code)
    {
        Trace?.Invoke(this, new DeviceTraceEventArgs(DeviceTraceKind.Received, DateTime.UtcNow, [command, (byte)code]));
        return new DeviceException(DeviceFailure.Rejected, command, $"Simulated NAK {code}.", null, code);
    }
}
