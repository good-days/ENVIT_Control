using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Connection;

/// <summary>
/// The requests of a connection and the judgement of the device (Plan section 6.3, Instruction v00.00.02 section 5).
/// The caller disposes the device when the result is not Connected.
/// </summary>
public static class ConnectionSequence
{
    public const string StepVersion = nameof(IControlDevice.GetVersion);
    public const string StepIsUnlocked = nameof(IControlDevice.IsUnlocked);
    public const string StepLock = nameof(IControlDevice.Lock);
    public const string StepUnlock = nameof(IControlDevice.Unlock);
    public const string StepFirmwareName = nameof(IControlDevice.GetFirmwareName);
    public const string StepDeviceInfo = nameof(IControlDevice.GetDeviceInfo);
    public const string StepOperationMode = nameof(IControlDevice.GetOperationMode);

    /// <summary>Runs the sequence. <paramref name="key"/> is needed in Admin Mode only and is not kept.</summary>
    /// <exception cref="ArgumentException">Admin Mode without a key of 4 to 32 bytes.</exception>
    public static ConnectResult Run(IControlDevice device, AccessMode mode, byte[]? key = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (mode == AccessMode.Admin
            && (key is null || key.Length is < AdminKeyText.MinLength or > AdminKeyText.MaxLength))
        {
            throw new ArgumentException("Admin Mode needs a key of 4 to 32 bytes.", nameof(key));
        }

        var result = new ConnectResult { Status = ConnectStatus.Failed, Mode = mode };
        string step = StepVersion;
        bool unlockedHere = false;
        try
        {
            result = result with { FirmwareVersion = device.GetVersion() };

            if (mode == AccessMode.User)
            {
                // An earlier admin connection may have left the area open: a serial link keeps it (Plan section 4.3).
                step = StepIsUnlocked;
                if (device.IsUnlocked())
                {
                    step = StepLock;
                    device.Lock();
                }
            }
            else
            {
                step = StepUnlock;
                try
                {
                    device.Unlock(key!);
                }
                catch (DeviceException ex) when (ex.IsRejected(RejectCode.Invalid))
                {
                    // The device locked the area itself.
                    return result with { Status = ConnectStatus.Refused, Refusal = RefusalReason.WrongKey };
                }

                unlockedHere = true;

                step = StepFirmwareName;
                string name = device.GetFirmwareName();
                result = result with { FirmwareName = name };
                if (name == FirmwareNames.Bootloader)
                {
                    return result with { Status = ConnectStatus.Connected, State = DeviceState.Bootloader };
                }
            }

            step = StepDeviceInfo;
            DeviceInfo info;
            try
            {
                info = device.GetDeviceInfo();
            }
            catch (DeviceException ex) when (ex.IsRejected(RejectCode.UnknownCommand))
            {
                return Refuse(device, result, unlockedHere,
                    mode == AccessMode.Admin ? RefusalReason.FirmwareTooOld : RefusalReason.UnsupportedFirmware);
            }

            result = result with { Info = info };

            // An application that knows the device information but is older than the program needs: its output
            // state has another length, which the protocol DLL does not read (Plan section 4.1).
            if (result.FirmwareVersion < DeviceInfo.MinimumFirmware)
            {
                return Refuse(device, result, unlockedHere,
                    mode == AccessMode.Admin ? RefusalReason.FirmwareTooOld : RefusalReason.UnsupportedFirmware);
            }

            if (!info.IsProvisioned)
            {
                return Refuse(device, result, unlockedHere, RefusalReason.NotProvisioned);
            }

            step = StepOperationMode;
            OperationMode operationMode = device.GetOperationMode();

            return result with { Status = ConnectStatus.Connected, State = DeviceState.Application, OperationMode = operationMode };
        }
        catch (DeviceException ex)
        {
            if (unlockedHere)
            {
                TryLock(device);
            }

            return result with { Status = ConnectStatus.Failed, FailedStep = step, Error = ex };
        }
    }

    private static ConnectResult Refuse(IControlDevice device, ConnectResult result, bool unlockedHere, RefusalReason reason)
    {
        if (unlockedHere)
        {
            TryLock(device);
        }

        return result with { Status = ConnectStatus.Refused, Refusal = reason };
    }

    /// <summary>Closes the administrator area before the link is given up. A failure does not change the result.</summary>
    public static void TryLock(IControlDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        try
        {
            device.Lock();
        }
        catch (DeviceException)
        {
        }
    }
}
