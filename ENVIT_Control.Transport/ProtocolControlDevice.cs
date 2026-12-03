using System.Net;
using System.Net.Sockets;
using System.Text;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Protocol;

namespace ENVIT_Control.Transport;

/// <summary>
/// The device behind the protocol DLL (Plan section 5.1, Instruction v00.00.03). Converts the DLL types to the
/// contract of ENVIT_Control.Core and the DLL exceptions to <see cref="DeviceException"/>. The DLL sends every
/// request once, waits with its own timeouts and serializes calls from several threads.
/// </summary>
public sealed class ProtocolControlDevice : IControlDevice
{
    private readonly IEnvitTransport _transport;
    private readonly EnvitDevice _device;
    private bool _disposed;

    /// <summary>Uses an open transport. It is closed with this object when it is disposable.</summary>
    public ProtocolControlDevice(IEnvitTransport transport, string linkName)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(linkName);
        _transport = transport;
        _device = new EnvitDevice(transport);
        _device.Trace += OnTrace;
        LinkName = linkName;
    }

    public string LinkName { get; }

    public event EventHandler<DeviceTraceEventArgs>? Trace;

    public Version GetVersion()
    {
        EnvitSysVersion v = Call(() => _device.Sys.GetVersion());
        return new Version(v.Major, v.Minor, v.Patch);
    }

    public bool IsUnlocked() => Call(() => _device.Admin.IsUnlocked());

    public void Unlock(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Call(() => _device.Admin.Unlock(key));
    }

    public void Lock() => Call(() => _device.Admin.Lock());

    public DeviceInfo GetDeviceInfo()
    {
        EnvitSysDevInfo info = Call(() => _device.Sys.GetDevInfo());
        return new DeviceInfo(
            ModelName: ToText(info.GetModelName()),
            SerialNumber: ToText(info.GetSerialNumber()),
            LedChannels: info.LedChNum,
            TriggerInputs: info.TriggerInNum,
            TriggerOutputs: info.TriggerOutNum,
            Motors: info.MotorNum,
            ModeMask: info.ModeMask,
            ModeDefined: info.ModeDefined,
            BrightnessMax: info.BrtMax);
    }

    public OperationMode GetOperationMode() => (OperationMode)(int)Call(() => _device.Sys.GetOperMode());

    public IReadOnlyList<int> GetBrightnessAll() => ToInts(Call(() => _device.Led.GetContBrightAll()));

    public int SetBrightness(int channel, int value)
    {
        byte ch = ToChannel(channel);
        ushort brt = ToBrightness(value);
        return Call(() => _device.Led.SetContBright(ch, brt));
    }

    public IReadOnlyList<int> SetBrightnessAll(int value)
    {
        ushort brt = ToBrightness(value);
        return ToInts(Call(() => _device.Led.SetContBrightAll(brt)));
    }

    public OutputSwitch SetOutput(int channel, bool on)
    {
        byte ch = ToChannel(channel);
        EnvitPsOnOffState state = Call(() => _device.Led.SetContOnOff(ch, on));
        return new OutputSwitch(state.Ch, state.OnReq, state.OnAct);
    }

    public OutputMask GetOutputMask()
    {
        EnvitPsOnOffMask mask = Call(() => _device.Ps.GetOnOffMask());
        return new OutputMask(mask.OnReq, mask.OnAct);
    }

    public OutputState GetOutputState()
    {
        EnvitPsOutputState state = Call(() => _device.Ps.GetOutputState());
        return new OutputState(
            Requested: state.OnReq,
            Actual: state.OnAct,
            Pending: state.Pending,
            Error: state.Error,
            Warning: state.Warn,
            Errors: [.. state.Errors.Select(e => (OutputError)(int)e)]);
    }

    public PsuState GetPsuState()
    {
        EnvitPsState state = Call(() => _device.Ps.GetState());
        return new PsuState(
            VerifyRunning: state.VerifyState == EnvitPsVerifyState.Running,
            OutputsReleased: state.Ginh,
            Usable: state.Usable,
            Lost: state.Lost,
            Fault: state.Fault,
            Abnormal: (PsuAbnormal)(int)state.Abnormal);
    }

    public void SaveUserData() => Call(() => _device.Sys.SaveUserData());

    public TriggerOutputSettings GetTriggerOutput(int output)
    {
        EnvitTrigOutSelect to = ToSelect(output);
        return ToSettings(Call(() => _device.TrigOut.GetAll(to)));
    }

    public TriggerOutputSettings SetTriggerOutput(TriggerOutputSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnvitTrigOutSelect to = ToSelect(settings.Output);
        byte source = ToByte(settings.Source);
        var retrig = (EnvitTrigOutRetrigMode)(int)settings.Retrigger;
        ushort delay = ToWord(settings.Delay);
        ushort pulse = ToWord(settings.Pulse);
        ushort burst = ToWord(settings.Burst);
        return ToSettings(Single(to, Call(() => _device.TrigOut.SetAll(to, settings.On, source, retrig, delay, pulse, burst))));
    }

    public bool SetTriggerOutputOn(int output, bool on)
    {
        EnvitTrigOutSelect to = ToSelect(output);
        return Single(to, Call(() => _device.TrigOut.SetOnOff(to, on))).On;
    }

    public TriggerOutputCounters GetTriggerCounters(int output)
    {
        EnvitTrigOutSelect to = ToSelect(output);
        return ToCounters(Call(() => _device.TrigOut.GetCounters(to)));
    }

    public TriggerOutputCounters ClearTriggerCounters(int output)
    {
        EnvitTrigOutSelect to = ToSelect(output);
        return ToCounters(Single(to, Call(() => _device.TrigOut.ClearCounters(to))));
    }

    public InternalTriggerFrequency GetInternalTriggerFrequency() => ToFrequency(Call(() => _device.IntTrig.GetFreq()));

    public InternalTriggerFrequency SetInternalTriggerFrequency(int hz)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hz);
        return ToFrequency(Call(() => _device.IntTrig.SetFreq((uint)hz)));
    }

    public NetworkSettings GetNetworkSettings()
    {
        EnvitEthAll all = Call(() => _device.Eth.GetAll());
        return ToNetwork(all.Mode, all.Port, all.GetIp(), all.GetSubnet(), all.GetGateway());
    }

    public NetworkSettings SetNetworkSettings(NetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.Port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(settings.Port, ushort.MaxValue);
        var all = new EnvitEthAll(
            settings.Mode == EthernetProtocol.Tcp ? EnvitEthMode.Tcp : EnvitEthMode.Udp, (ushort)settings.Port,
            ToBytes(settings.Address, nameof(settings)), ToBytes(settings.SubnetMask, nameof(settings)), ToBytes(settings.Gateway, nameof(settings)));
        EnvitEthAll applied = Call(() => _device.Eth.SetAll(all));
        return ToNetwork(applied.Mode, applied.Port, applied.GetIp(), applied.GetSubnet(), applied.GetGateway());
    }

    public NetworkStatus GetNetworkStatus()
    {
        EnvitEthStatus status = Call(() => _device.Eth.GetStatus());
        return new NetworkStatus(
            LinkUp: status.Link,
            Ready: status.Ready,
            InUse: ToNetwork(status.Mode, status.Port, status.GetIp(), status.GetSubnet(), status.GetGateway()),
            MacAddress: BitConverter.ToString(status.GetMac()),
            MacIsSet: status.MacSource == EnvitEthMacSource.User,
            Pending: status.Pending);
    }

    public void ApplyNetworkSettings() => Call(() => _device.Eth.Apply());

    public void SaveNetworkSettings() => Call(() => _device.Eth.Save());

    public string GetFirmwareName() => ToText(Call(() => _device.AdminSys.GetFwName()));

    private static NetworkSettings ToNetwork(EnvitEthMode mode, ushort port, byte[] ip, byte[] subnet, byte[] gateway) => new(
        mode == EnvitEthMode.Tcp ? EthernetProtocol.Tcp : EthernetProtocol.Udp, port, new IPAddress(ip), new IPAddress(subnet), new IPAddress(gateway));

    /// <summary>The wire carries 4 bytes in network order; the device checks the value.</summary>
    private static byte[] ToBytes(IPAddress address, string name)
    {
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("The network settings need IPv4 addresses.", name);
        }

        return address.GetAddressBytes();
    }

    /// <summary>The contract counts the Trigger Outputs from 0; the protocol names them To1 and To2.</summary>
    private static EnvitTrigOutSelect ToSelect(int output) => output switch
    {
        0 => EnvitTrigOutSelect.To1,
        1 => EnvitTrigOutSelect.To2,
        _ => throw new ArgumentOutOfRangeException(nameof(output), output, "A device has Trigger Output 0 and 1."),
    };

    private static int ToOutput(EnvitTrigOutSelect to) => to == EnvitTrigOutSelect.To2 ? 1 : 0;

    /// <summary>A set of one Trigger Output answers one entry.</summary>
    private static T Single<T>(EnvitTrigOutSelect to, IReadOnlyList<T> entries) =>
        entries.Count == 1
            ? entries[0]
            : throw new DeviceException(DeviceFailure.Response, 0, $"The device answered {entries.Count} entries for {to}.");

    private static TriggerOutputSettings ToSettings(EnvitTrigOutAll all) => new(
        Output: ToOutput(all.To),
        On: all.On,
        Source: all.Source,
        Retrigger: (RetriggerMode)(int)all.Retrig,
        Delay: all.Delay,
        Pulse: all.Pulse,
        Burst: all.Burst);

    private static TriggerOutputCounters ToCounters(EnvitTrigOutCounters c) => new(
        Output: ToOutput(c.To),
        Fire: c.Fire,
        Drop: c.Drop,
        Restart: c.Rst,
        Done: c.Done,
        Late: c.Late,
        Abort: c.Abort,
        Busy: c.Busy);

    private static InternalTriggerFrequency ToFrequency(EnvitIntTrigFreq f) => new((int)f.Hz, f.ActualMhz);

    /// <summary>The wire carries 8 bits; the device checks the value.</summary>
    private static byte ToByte(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, byte.MaxValue);
        return (byte)value;
    }

    /// <summary>The wire carries 16 bits; the device checks the value.</summary>
    private static ushort ToWord(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, ushort.MaxValue);
        return (ushort)value;
    }

    /// <summary>The protocol has channels 0 to 31; the device checks whether the channel exists.</summary>
    private static byte ToChannel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 31);
        return (byte)channel;
    }

    /// <summary>The wire carries 16 bits; the device checks the brightness maximum.</summary>
    private static ushort ToBrightness(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, ushort.MaxValue);
        return (ushort)value;
    }

    private static IReadOnlyList<int> ToInts(IReadOnlyList<ushort> values) => [.. values.Select(v => (int)v)];

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _device.Trace -= OnTrace;
        (_transport as IDisposable)?.Dispose();
    }

    /// <summary>Text of a device field: printable ASCII up to the first 0x00. Other bytes show as '?'.</summary>
    internal static string ToText(byte[] bytes)
    {
        int length = Array.IndexOf(bytes, (byte)0);
        if (length < 0)
        {
            length = bytes.Length;
        }

        var text = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            text.Append(bytes[i] is >= 0x20 and <= 0x7E ? (char)bytes[i] : '?');
        }

        return text.ToString().TrimEnd();
    }

    private void OnTrace(object? sender, EnvitTraceEventArgs e)
    {
        EventHandler<DeviceTraceEventArgs>? handler = Trace;
        if (handler is null)
        {
            return;
        }

        DeviceTraceKind kind = e.Kind switch
        {
            EnvitTraceKind.Sent => DeviceTraceKind.Sent,
            EnvitTraceKind.Received => DeviceTraceKind.Received,
            _ => DeviceTraceKind.Discarded,
        };
        handler(this, new DeviceTraceEventArgs(kind, e.Timestamp, e.GetData()));
    }

    private void Call(Action action) => Call(() =>
    {
        action();
        return true;
    });

    private T Call<T>(Func<T> request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return request();
        }
        catch (EnvitNakException ex)
        {
            throw new DeviceException(DeviceFailure.Rejected, ex.Command, ex.Message, ex, (RejectCode)(int)ex.Code);
        }
        catch (EnvitTimeoutException ex)
        {
            throw new DeviceException(DeviceFailure.Timeout, ex.Command, ex.Message, ex);
        }
        catch (EnvitTransportException ex)
        {
            throw new DeviceException(DeviceFailure.Link, ex.Command, ex.Message, ex);
        }
        catch (EnvitException ex)
        {
            // EnvitResponseException and any other protocol failure: a response arrived but cannot be used.
            throw new DeviceException(DeviceFailure.Response, ex.Command, ex.Message, ex);
        }
    }
}
