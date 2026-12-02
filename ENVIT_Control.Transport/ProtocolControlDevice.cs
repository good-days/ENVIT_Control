using System.Text;
using ENVIT_Control.Core.Device;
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

    public string GetFirmwareName() => ToText(Call(() => _device.AdminSys.GetFwName()));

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
