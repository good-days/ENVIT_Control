using ENVIT_Control.Core.Device;
using ENVIT_Control.Transport.Tests.Simulation;

namespace ENVIT_Control.Transport.Tests;

/// <summary>Brightness, on / off, PSU state and save through the DLL (Instruction v00.01.01 section 4).</summary>
public class ProtocolStateCommandTests
{
    private static (ProtocolControlDevice Device, VirtualDevice Board) Create()
    {
        var board = new VirtualDevice();
        return (new ProtocolControlDevice(board, "VIRTUAL"), board);
    }

    [Fact]
    public void GetBrightnessAll_ReadsOneValuePerLedChannel()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.Brightness[0] = 1;
        board.Brightness[3] = 1023;

        Assert.Equal([1, 0, 0, 1023], device.GetBrightnessAll());
        Assert.Equal((VirtualDevice.Enq, (byte)0xCC, 0), (board.Requests[0].Lead, board.Requests[0].Command, board.Requests[0].Payload.Length));
    }

    [Fact]
    public void SetBrightness_SendsChannelAndValueAndReturnsTheAnswer()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Equal(700, device.SetBrightness(2, 700));

        Assert.Equal(700, board.Brightness[2]);
        Assert.Equal((VirtualDevice.Soh, (byte)0xCC), (board.Requests[0].Lead, board.Requests[0].Command));
        Assert.Equal([0x02, 0xBC, 0x02], board.Requests[0].Payload);        // channel 2, 700 little endian
    }

    [Theory]
    [InlineData(2, 1024)]
    [InlineData(4, 100)]
    public void SetBrightness_TheDeviceRejects_IsARangeRejection(int channel, int value)
    {
        (ProtocolControlDevice device, _) = Create();

        var ex = Assert.Throws<DeviceException>(() => device.SetBrightness(channel, value));

        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal(0xCC, ex.Command);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(32, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 65536)]
    public void SetBrightness_WhatTheProtocolCannotCarry_IsNotSent(int channel, int value)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetBrightness(channel, value));
        Assert.Empty(board.Requests);
    }

    [Fact]
    public void SetBrightnessAll_ReturnsEveryChannel()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Equal([300, 300, 300, 300], device.SetBrightnessAll(300));
        Assert.Equal([0xFF, 0x2C, 0x01], board.Requests[0].Payload);        // channel 0xFF = every channel
    }

    [Fact]
    public void SetOutput_ReturnsRequestAndActualState()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.OnActualOverride = 0;         // requested, not on yet

        OutputSwitch state = device.SetOutput(1, true);

        Assert.Equal(new OutputSwitch(1, true, false), state);
        Assert.Equal((VirtualDevice.Soh, (byte)0xCD), (board.Requests[0].Lead, board.Requests[0].Command));
        Assert.Equal([0x01, 0x01], board.Requests[0].Payload);
        Assert.Equal(new OutputSwitch(1, false, false), device.SetOutput(1, false));
    }

    [Fact]
    public void SetOutput_OnWhileTheDeviceIsAbnormal_IsAStateRejection()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.Abnormal = 2;

        var ex = Assert.Throws<DeviceException>(() => device.SetOutput(0, true));

        Assert.True(ex.IsRejected(RejectCode.State));
        Assert.Equal(0xCD, ex.Command);
    }

    [Fact]
    public void GetOutputMask_ReadsBothMasks()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.OnRequested = 0x80000005;
        board.OnActualOverride = 0x00000001;

        Assert.Equal(new OutputMask(0x80000005, 0x00000001), device.GetOutputMask());
        Assert.Equal([(byte)0x99], board.Commands);
    }

    [Fact]
    public void GetOutputState_ConvertsTheFields()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.OnRequested = 0b0111;
        board.OnActualOverride = 0b0011;
        board.Pending = 0b0100;
        board.Warn = 0x80000002;
        board.WriteErrors[3] = 3;       // readback
        board.WriteErrors[31] = 7;      // CML

        OutputState state = device.GetOutputState();

        Assert.Equal(0b0111u, state.Requested);
        Assert.Equal(0b0011u, state.Actual);
        Assert.Equal(0b0100u, state.Pending);
        Assert.Equal(0x80000008u, state.Error);
        Assert.Equal(0x80000002u, state.Warning);
        Assert.Equal(32, state.Errors.Count);
        Assert.Equal(OutputError.Readback, state.ErrorOf(3));
        Assert.Equal(OutputError.Cml, state.ErrorOf(31));
        Assert.Equal(OutputError.None, state.ErrorOf(0));
        Assert.Equal([(byte)0x9B], board.Commands);
    }

    [Fact]
    public void GetOutputState_OfFirmware0914_CannotBeRead()
    {
        // 48 bytes without the warning mask: the DLL 0.10.2 reads 52 bytes only (Plan section 4.1).
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.OldOutputState = true;

        var ex = Assert.Throws<DeviceException>(() => device.GetOutputState());

        Assert.Equal(DeviceFailure.Response, ex.Failure);
        Assert.Equal(0x9B, ex.Command);
    }

    [Fact]
    public void GetPsuState_ConvertsTheFields()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.Lost = 0b0100;
        board.Fault = 0b0010;

        PsuState state = device.GetPsuState();

        Assert.False(state.VerifyRunning);
        Assert.True(state.OutputsReleased);
        Assert.Equal(0b1111u, state.Usable);
        Assert.Equal(0b0100u, state.Lost);
        Assert.Equal(0b0010u, state.Fault);
        Assert.Equal(PsuAbnormal.None, state.Abnormal);
        Assert.Equal([(byte)0x97], board.Commands);
    }

    [Theory]
    [InlineData(1, PsuAbnormal.Verify)]
    [InlineData(2, PsuAbnormal.EmergencyStop)]
    [InlineData(3, PsuAbnormal.Bus)]
    [InlineData(4, PsuAbnormal.Update)]
    public void GetPsuState_TellsWhyTheDeviceIsAbnormal(byte value, PsuAbnormal expected)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.Abnormal = value;
        board.VerifyState = 1;

        PsuState state = device.GetPsuState();

        Assert.Equal(expected, state.Abnormal);
        Assert.False(state.OutputsReleased);
        Assert.True(state.VerifyRunning);
    }

    [Fact]
    public void SaveUserData_SendsTheSaveOnce()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        device.SaveUserData();

        Assert.Equal(1, board.SaveCount);
        Assert.Equal((VirtualDevice.Soh, (byte)0xFF, 0), (board.Requests[0].Lead, board.Requests[0].Command, board.Requests[0].Payload.Length));
    }

    [Fact]
    public void SaveUserData_ThatFails_IsAFailRejection()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.SaveFault = 0x03;

        var ex = Assert.Throws<DeviceException>(() => device.SaveUserData());

        Assert.True(ex.IsRejected(RejectCode.Fail));
        Assert.Equal(0, board.SaveCount);
    }

    [Fact]
    public void Bootloader_KnowsNoneOfTheStateCommands()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.FirmwareName = "PSU_MAIN_BL";

        Assert.True(Assert.Throws<DeviceException>(() => device.GetBrightnessAll()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetOutputMask()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetPsuState()).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.SaveUserData()).IsRejected(RejectCode.UnknownCommand));
    }
}
