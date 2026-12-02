using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>Connection order and judgement of the device (Plan section 6.3, Instruction v00.00.02 section 5).</summary>
public class ConnectionSequenceTests
{
    private static readonly byte[] WrongKey = "NOT-THE-KEY"u8.ToArray();

    // ---- User Mode ----

    [Fact]
    public void User_ProvisionedDevice_Connects()
    {
        var device = SimulatedDevice.Provisioned();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Connected, result.Status);
        Assert.True(result.IsConnected);
        Assert.Equal(AccessMode.User, result.Mode);
        Assert.Equal(DeviceState.Application, result.State);
        Assert.Equal(new Version(0, 9, 15), result.FirmwareVersion);
        Assert.Equal(SimulatedDevice.DefaultInfo, result.Info);
        Assert.Equal(OperationMode.Continuous, result.OperationMode);
        Assert.Null(result.FirmwareName);
        Assert.Equal(["GetVersion", "IsUnlocked", "GetDeviceInfo", "GetOperationMode"], device.Calls);
        Assert.False(device.Unlocked);
    }

    [Fact]
    public void User_ClosesAnAdministratorAreaLeftOpen()
    {
        var device = SimulatedDevice.Provisioned();
        device.Unlocked = true;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.True(result.IsConnected);
        Assert.False(device.Unlocked);
        Assert.Equal(["GetVersion", "IsUnlocked", "Lock", "GetDeviceInfo", "GetOperationMode"], device.Calls);
    }

    [Fact]
    public void User_DeviceWithoutFactoryData_IsRefused()
    {
        var device = SimulatedDevice.NotProvisioned();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.NotProvisioned, result.Refusal);
        Assert.DoesNotContain("GetOperationMode", device.Calls);
        Assert.DoesNotContain("Lock", device.Calls);
    }

    [Fact]
    public void User_Bootloader_IsRefused()
    {
        var device = SimulatedDevice.Bootloader();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.UnsupportedFirmware, result.Refusal);
        Assert.Equal(new Version(0, 3, 6), result.FirmwareVersion);
        Assert.Null(result.Info);
    }

    [Fact]
    public void User_ApplicationOlderThanTheDeviceInformationRead_IsRefusedLikeTheBootloader()
    {
        var device = SimulatedDevice.OldApplication();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.UnsupportedFirmware, result.Refusal);
    }

    [Fact]
    public void User_NoResponse_Fails()
    {
        var device = SimulatedDevice.Provisioned();
        device.Responding = false;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Failed, result.Status);
        Assert.Equal(ConnectionSequence.StepVersion, result.FailedStep);
        Assert.Equal(DeviceFailure.Timeout, result.Error?.Failure);
        Assert.Equal(["GetVersion"], device.Calls);
    }

    [Fact]
    public void User_FailureInTheMiddle_TellsTheStep()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "GetOperationMode"
            ? new DeviceException(DeviceFailure.Response, SimulatedDevice.CommandOperationMode, "bad payload")
            : null;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Failed, result.Status);
        Assert.Equal(ConnectionSequence.StepOperationMode, result.FailedStep);
        Assert.Equal(DeviceFailure.Response, result.Error?.Failure);
        Assert.DoesNotContain("Lock", device.Calls);
    }

    [Fact]
    public void User_AnotherRejectionOfTheDeviceInformation_IsAFailureNotARefusal()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "GetDeviceInfo"
            ? new DeviceException(DeviceFailure.Rejected, SimulatedDevice.CommandDeviceInfo, "NAK", null, RejectCode.Fail)
            : null;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.Equal(ConnectStatus.Failed, result.Status);
        Assert.Equal(ConnectionSequence.StepDeviceInfo, result.FailedStep);
    }

    // ---- Admin Mode ----

    [Fact]
    public void Admin_MasterKey_ConnectsAndStaysUnlocked()
    {
        var device = SimulatedDevice.Provisioned();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Connected, result.Status);
        Assert.Equal(AccessMode.Admin, result.Mode);
        Assert.Equal(DeviceState.Application, result.State);
        Assert.Equal(FirmwareNames.Application, result.FirmwareName);
        Assert.Equal(SimulatedDevice.DefaultInfo, result.Info);
        Assert.True(device.Unlocked);
        Assert.Equal(["GetVersion", "Unlock", "GetFirmwareName", "GetDeviceInfo", "GetOperationMode"], device.Calls);
    }

    [Fact]
    public void Admin_KeyOfTheDevice_Connects()
    {
        var device = SimulatedDevice.Provisioned();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.AdminKey);

        Assert.True(result.IsConnected);
        Assert.True(device.Unlocked);
    }

    [Fact]
    public void Admin_WrongKey_IsRefusedAndNothingElseIsSent()
    {
        var device = SimulatedDevice.Provisioned();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, WrongKey);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.WrongKey, result.Refusal);
        Assert.False(device.Unlocked);
        Assert.Equal(["GetVersion", "Unlock"], device.Calls);
    }

    [Fact]
    public void Admin_Bootloader_ConnectsForTheUpdateOnly()
    {
        var device = SimulatedDevice.Bootloader();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Connected, result.Status);
        Assert.Equal(DeviceState.Bootloader, result.State);
        Assert.Equal(FirmwareNames.Bootloader, result.FirmwareName);
        Assert.Null(result.Info);
        Assert.Null(result.OperationMode);
        Assert.True(device.Unlocked);
        Assert.Equal(["GetVersion", "Unlock", "GetFirmwareName"], device.Calls);
    }

    [Fact]
    public void Admin_Bootloader_AcceptsTheMasterKeyOnly()
    {
        var device = SimulatedDevice.Bootloader();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.AdminKey);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.WrongKey, result.Refusal);
    }

    [Fact]
    public void Admin_OldApplication_IsRefusedAndLocked()
    {
        var device = SimulatedDevice.OldApplication();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.FirmwareTooOld, result.Refusal);
        Assert.Equal(new Version(0, 9, 13), result.FirmwareVersion);
        Assert.False(device.Unlocked);
        Assert.Equal("Lock", device.Calls[^1]);
    }

    [Fact]
    public void Admin_DeviceWithoutFactoryData_IsRefusedAndLocked()
    {
        var device = SimulatedDevice.NotProvisioned();

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.NotProvisioned, result.Refusal);
        Assert.False(device.Unlocked);
        Assert.Equal("Lock", device.Calls[^1]);
    }

    [Fact]
    public void Admin_FailureAfterTheUnlock_TriesToLock()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "GetDeviceInfo"
            ? new DeviceException(DeviceFailure.Timeout, SimulatedDevice.CommandDeviceInfo, "timeout")
            : null;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Failed, result.Status);
        Assert.Equal(ConnectionSequence.StepDeviceInfo, result.FailedStep);
        Assert.Equal("Lock", device.Calls[^1]);
        Assert.False(device.Unlocked);
    }

    [Fact]
    public void Admin_FailureOfTheClosingLock_DoesNotChangeTheResult()
    {
        var device = SimulatedDevice.NotProvisioned();
        device.Fault = method => method == "Lock"
            ? new DeviceException(DeviceFailure.Timeout, SimulatedDevice.CommandAdmin, "timeout")
            : null;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Refused, result.Status);
        Assert.Equal(RefusalReason.NotProvisioned, result.Refusal);
    }

    [Fact]
    public void Admin_UnlockThatTimesOut_FailsWithoutALock()
    {
        var device = SimulatedDevice.Provisioned();
        device.Fault = method => method == "Unlock"
            ? new DeviceException(DeviceFailure.Timeout, SimulatedDevice.CommandAdmin, "timeout")
            : null;

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.Admin, device.MasterKey);

        Assert.Equal(ConnectStatus.Failed, result.Status);
        Assert.Equal(ConnectionSequence.StepUnlock, result.FailedStep);
        Assert.DoesNotContain("Lock", device.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    [InlineData(33)]
    public void Admin_NeedsAKeyOf4To32Bytes(int? length)
    {
        var device = SimulatedDevice.Provisioned();
        byte[]? key = length is null ? null : new byte[length.Value];

        Assert.Throws<ArgumentException>(() => ConnectionSequence.Run(device, AccessMode.Admin, key));
        Assert.Empty(device.Calls);
    }
}
