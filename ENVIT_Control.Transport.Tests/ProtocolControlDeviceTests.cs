using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Transport.Tests.Simulation;

namespace ENVIT_Control.Transport.Tests;

/// <summary>The DLL wrapper against the virtual device (Instruction v00.00.03 sections 2, 4).</summary>
public class ProtocolControlDeviceTests
{
    private static (ProtocolControlDevice Device, VirtualDevice Board) Create()
    {
        var board = new VirtualDevice();
        return (new ProtocolControlDevice(board, "VIRTUAL"), board);
    }

    [Fact]
    public void GetVersion_ReadsTheFirmwareVersion()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Equal(new Version(0, 9, 15), device.GetVersion());
        Assert.Equal("VIRTUAL", device.LinkName);
        Assert.Equal([(byte)0xF0], board.Commands);
        Assert.Equal(VirtualDevice.Enq, board.Requests[0].Lead);
    }

    [Fact]
    public void GetDeviceInfo_ConvertsTheFields()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.LedChannels = 8;
        board.TriggerInputs = 3;
        board.Motors = 1;
        board.ModeMask = 0x05;

        DeviceInfo info = device.GetDeviceInfo();

        Assert.Equal("EVSRC-VIRTUAL", info.ModelName);
        Assert.Equal("VD0000001", info.SerialNumber);
        Assert.Equal(8, info.LedChannels);
        Assert.Equal(3, info.TriggerInputs);
        Assert.Equal(2, info.TriggerOutputs);
        Assert.Equal(1, info.Motors);
        Assert.Equal(0x05, info.ModeMask);
        Assert.Equal(0x07, info.ModeDefined);
        Assert.Equal(1023, info.BrightnessMax);
        Assert.True(info.Supports(OperationMode.Sequential));
        Assert.False(info.Supports(OperationMode.Strobe));
    }

    [Fact]
    public void GetDeviceInfo_OfABoardWithoutFactoryData_HasEmptyTextsAndNoChannel()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.ModelName = string.Empty;
        board.SerialNumber = string.Empty;
        board.LedChannels = 0;

        DeviceInfo info = device.GetDeviceInfo();

        Assert.Equal(string.Empty, info.ModelName);
        Assert.Equal(string.Empty, info.SerialNumber);
        Assert.False(info.IsProvisioned);
    }

    [Fact]
    public void GetDeviceInfo_InTheBootloader_IsRejectedAsUnknownCommand()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.FirmwareName = "PSU_MAIN_BL";

        var ex = Assert.Throws<DeviceException>(() => device.GetDeviceInfo());

        Assert.Equal(DeviceFailure.Rejected, ex.Failure);
        Assert.Equal(RejectCode.UnknownCommand, ex.RejectCode);
        Assert.Equal(0xF3, ex.Command);
    }

    [Theory]
    [InlineData(0, OperationMode.Continuous)]
    [InlineData(1, OperationMode.Strobe)]
    [InlineData(2, OperationMode.Sequential)]
    public void GetOperationMode_ConvertsTheValue(byte value, OperationMode expected)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.OperationMode = value;

        Assert.Equal(expected, device.GetOperationMode());
    }

    [Fact]
    public void Unlock_Lock_FollowTheAdministratorArea()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.False(device.IsUnlocked());
        device.Unlock(board.MasterKey);
        Assert.True(device.IsUnlocked());
        Assert.Equal("PSU_MAIN_APP", device.GetFirmwareName());
        device.Lock();
        Assert.False(device.IsUnlocked());
        Assert.False(board.Unlocked);
    }

    [Fact]
    public void Unlock_WithAWrongKey_IsRejectedAsInvalid()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.Unlocked = true;

        var ex = Assert.Throws<DeviceException>(() => device.Unlock("WRONG-KEY"u8.ToArray()));

        Assert.True(ex.IsRejected(RejectCode.Invalid));
        Assert.False(board.Unlocked);
    }

    [Fact]
    public void GetFirmwareName_WhileLocked_IsRejectedAsUnknownCommand()
    {
        (ProtocolControlDevice device, _) = Create();

        var ex = Assert.Throws<DeviceException>(() => device.GetFirmwareName());

        Assert.True(ex.IsRejected(RejectCode.UnknownCommand));
        Assert.Equal(0x71, ex.Command);
    }

    [Fact]
    public void NoResponse_IsATimeout()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.DropNextResponse = true;

        var ex = Assert.Throws<DeviceException>(() => device.GetVersion());

        Assert.Equal(DeviceFailure.Timeout, ex.Failure);
        Assert.True(ex.IsLinkLoss);
        Assert.Single(board.Requests);      // sent once, not repeated
    }

    [Fact]
    public void DamagedResponse_IsNotALinkLoss()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.DamageNextResponse = true;

        var ex = Assert.Throws<DeviceException>(() => device.GetVersion());

        // The DLL reports a frame with a wrong check byte at once; it does not wait for another one.
        Assert.Equal(DeviceFailure.Response, ex.Failure);
        Assert.False(ex.IsLinkLoss);
    }

    [Fact]
    public void FailingTransport_IsALinkFailure()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.WriteFault = new IOException("port closed");

        var ex = Assert.Throws<DeviceException>(() => device.GetVersion());

        Assert.Equal(DeviceFailure.Link, ex.Failure);
        Assert.True(ex.IsLinkLoss);
        Assert.IsType<IOException>(ex.InnerException?.InnerException ?? ex.InnerException);
    }

    [Fact]
    public void Trace_ReportsSentAndReceivedBytes()
    {
        (ProtocolControlDevice device, _) = Create();
        var traces = new List<DeviceTraceEventArgs>();
        device.Trace += (_, e) => traces.Add(e);

        device.GetVersion();

        Assert.Equal([DeviceTraceKind.Sent, DeviceTraceKind.Received], traces.Select(t => t.Kind));
        Assert.Equal(VirtualDevice.BuildFrame(VirtualDevice.Enq, 0xF0, []), traces[0].Data);
        Assert.Equal(VirtualDevice.BuildFrame(VirtualDevice.Ack, 0xF0, [0, 9, 15]), traces[1].Data);
    }

    [Fact]
    public void Trace_OfAnUnlock_DoesNotHoldTheKey()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        var traces = new List<DeviceTraceEventArgs>();
        device.Trace += (_, e) => traces.Add(e);

        device.Unlock(board.MasterKey);

        Assert.True(board.Unlocked);                                        // the device got the real key
        Assert.Equal(board.MasterKey, board.Requests[0].Payload[1..]);
        Assert.NotEmpty(traces);
        Assert.All(traces, t => Assert.False(Contains(t.Data, board.MasterKey)));  // the log did not
    }

    [Fact]
    public void ConnectionSequence_ThroughTheDll_Connects()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.Unlocked = true;      // left open by an earlier admin connection

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        Assert.True(result.IsConnected);
        Assert.Equal("EVSRC-VIRTUAL", result.Info?.ModelName);
        Assert.False(board.Unlocked);
        Assert.Equal([0xF0, 0xFE, 0xFE, 0xF3, 0xF4], board.Commands.Select(c => (int)c));
    }

    [Fact]
    public void ConnectionSequence_ThroughTheDll_FindsTheBootloaderInAdminMode()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.FirmwareName = "PSU_MAIN_BL";
        board.Version = [0, 3, 6];

        ConnectResult user = ConnectionSequence.Run(device, AccessMode.User);
        ConnectResult admin = ConnectionSequence.Run(device, AccessMode.Admin, board.MasterKey);

        Assert.Equal(RefusalReason.UnsupportedFirmware, user.Refusal);
        Assert.Equal(ConnectStatus.Connected, admin.Status);
        Assert.Equal(DeviceState.Bootloader, admin.State);
        Assert.Equal(new Version(0, 3, 6), admin.FirmwareVersion);
    }

    [Fact]
    public void Dispose_ClosesTheTransport()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        device.Dispose();
        device.Dispose();

        Assert.True(board.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => device.GetVersion());
    }

    [Theory]
    [InlineData(new byte[] { 0x41, 0x42, 0x00, 0x00 }, "AB")]
    [InlineData(new byte[] { 0x41, 0x20, 0x42 }, "A B")]
    [InlineData(new byte[] { 0x41, 0x00, 0x42 }, "A")]
    [InlineData(new byte[] { 0x00, 0x00 }, "")]
    [InlineData(new byte[] { 0x41, 0xFF, 0x1F }, "A??")]
    public void ToText_ReadsAsciiUpToTheFirstZero(byte[] bytes, string expected)
    {
        Assert.Equal(expected, ProtocolControlDevice.ToText(bytes));
    }

    private static bool Contains(byte[] data, byte[] part) =>
        data.AsSpan().IndexOf(part) >= 0;
}
