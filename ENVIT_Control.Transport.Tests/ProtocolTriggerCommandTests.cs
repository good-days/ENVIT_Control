using ENVIT_Control.Core.Device;
using ENVIT_Control.Transport.Tests.Simulation;

namespace ENVIT_Control.Transport.Tests;

/// <summary>Trigger Outputs and the internal trigger source through the DLL (Instruction v00.02.01 section 5).</summary>
public class ProtocolTriggerCommandTests
{
    private static (ProtocolControlDevice Device, VirtualDevice Board) Create()
    {
        var board = new VirtualDevice();
        return (new ProtocolControlDevice(board, "VIRTUAL"), board);
    }

    private static TriggerOutputSettings Settings(int output = 0, bool on = true, int source = 0, int delay = 100, int pulse = 513, int burst = 3) =>
        new(output, on, source, RetriggerMode.Ignore, delay, pulse, burst);

    [Fact]
    public void GetTriggerOutput_ReadsTheSettingsOfOneOutput()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.TriggerSettings[1] = (1, 0, 0, 65535, 1, 65535);

        Assert.Equal(new TriggerOutputSettings(0, false, 0, RetriggerMode.Restart, 10, 10, 1), device.GetTriggerOutput(0));
        Assert.Equal(new TriggerOutputSettings(1, true, 0, RetriggerMode.Ignore, 65535, 1, 65535), device.GetTriggerOutput(1));

        Assert.Equal((VirtualDevice.Enq, (byte)0xA3), (board.Requests[0].Lead, board.Requests[0].Command));
        Assert.Equal([0x01], board.Requests[0].Payload);        // TO1
        Assert.Equal([0x02], board.Requests[1].Payload);        // TO2
    }

    [Fact]
    public void SetTriggerOutput_SendsEveryValueAndReturnsTheAnswer()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        TriggerOutputSettings applied = device.SetTriggerOutput(Settings(output: 1));

        Assert.Equal(Settings(output: 1), applied);
        Assert.Equal((byte)1, board.TriggerSettings[1].On);
        Assert.Equal((ushort)513, board.TriggerSettings[1].Pulse);
        Assert.Equal((byte)0, board.TriggerSettings[0].On);      // TO1 untouched
        Assert.Equal((VirtualDevice.Soh, (byte)0xA3), (board.Requests[0].Lead, board.Requests[0].Command));

        // to 2, on, source 0, retrig Ignore, delay 100, pulse 513, burst 3 (little endian)
        Assert.Equal([0x02, 0x01, 0x00, 0x00, 0x64, 0x00, 0x01, 0x02, 0x03, 0x00], board.Requests[0].Payload);
    }

    [Theory]
    [InlineData(0, 0, 1, RejectCode.Range)]             // a pulse of 0
    [InlineData(0, 10, 0, RejectCode.Range)]            // a burst of 0
    [InlineData(33, 10, 1, RejectCode.Range)]           // no such source
    [InlineData(1, 10, 1, RejectCode.Unsupported)]      // a trigger input the device does not have
    public void SetTriggerOutput_TheDeviceRejects(int source, int pulse, int burst, RejectCode code)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        var ex = Assert.Throws<DeviceException>(() => device.SetTriggerOutput(Settings(source: source, pulse: pulse, burst: burst)));

        Assert.True(ex.IsRejected(code));
        Assert.Equal(0xA3, ex.Command);
        Assert.Equal((ushort)10, board.TriggerSettings[0].Pulse);
    }

    [Fact]
    public void SetTriggerOutput_ADeviceWithTriggerInputs_TakesAnInputAsSource()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.TriggerInputs = 8;

        Assert.Equal(8, device.SetTriggerOutput(Settings(source: 8)).Source);
    }

    [Theory]
    [InlineData(2, 0, 10, 10, 1)]
    [InlineData(-1, 0, 10, 10, 1)]
    [InlineData(0, 256, 10, 10, 1)]
    [InlineData(0, -1, 10, 10, 1)]
    [InlineData(0, 0, 65536, 10, 1)]
    [InlineData(0, 0, 10, 65536, 1)]
    [InlineData(0, 0, 10, 10, 65536)]
    [InlineData(0, 0, 10, 10, -1)]
    public void SetTriggerOutput_WhatTheProtocolCannotCarry_IsNotSent(int output, int source, int delay, int pulse, int burst)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetTriggerOutput(Settings(output, true, source, delay, pulse, burst)));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetTriggerOutput(Settings() with { Retrigger = (RetriggerMode)2 }));
        Assert.Empty(board.Requests);
    }

    [Fact]
    public void SetTriggerOutputOn_SendsTheSwitchOnly()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.TriggerSettings[0] = (0, 0, 1, 7, 8, 9);

        Assert.True(device.SetTriggerOutputOn(0, true));
        Assert.False(device.SetTriggerOutputOn(0, false));

        Assert.Equal((VirtualDevice.Soh, (byte)0xA4), (board.Requests[0].Lead, board.Requests[0].Command));
        Assert.Equal([0x01, 0x01], board.Requests[0].Payload);
        Assert.Equal([0x01, 0x00], board.Requests[1].Payload);
        Assert.Equal(((byte)0, (byte)0, (byte)1, (ushort)7, (ushort)8, (ushort)9), board.TriggerSettings[0]);
    }

    [Fact]
    public void GetTriggerCounters_ReadsEveryCounter()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.TriggerCounters[1] = (0x01020304, 2, 3, 4, 5, 1, 0xFFFFFFFF);

        TriggerOutputCounters counters = device.GetTriggerCounters(1);

        Assert.Equal(new TriggerOutputCounters(1, Fire: 0x01020304, Drop: 2, Restart: 3, Done: 4, Late: 5, Abort: 0xFFFFFFFF, Busy: true), counters);
        Assert.Equal(TriggerOutputCounters.Zero(0), device.GetTriggerCounters(0));
        Assert.Equal((VirtualDevice.Enq, (byte)0xA9), (board.Requests[0].Lead, board.Requests[0].Command));
        Assert.Equal([0x02], board.Requests[0].Payload);
    }

    [Fact]
    public void ClearTriggerCounters_ReturnsTheCountersReadAfterTheClear()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.TriggerCounters[0] = (9, 8, 7, 6, 5, 1, 4);
        board.TriggerCounters[1] = (1, 1, 1, 1, 1, 0, 1);

        TriggerOutputCounters cleared = device.ClearTriggerCounters(0);

        Assert.Equal(TriggerOutputCounters.Zero(0) with { Busy = true }, cleared);     // a running burst goes on
        Assert.Equal(1u, board.TriggerCounters[1].Fire);                               // TO2 untouched
        Assert.Equal((VirtualDevice.Soh, (byte)0xA9), (board.Requests[0].Lead, board.Requests[0].Command));
        Assert.Equal([0x01], board.Requests[0].Payload);
    }

    [Fact]
    public void InternalTriggerFrequency_ReadsAndSetsTheFrequency()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Equal(new InternalTriggerFrequency(1, 1000), device.GetInternalTriggerFrequency());

        board.InternalTriggerActualMhz = 69_991_251;
        Assert.Equal(new InternalTriggerFrequency(70_000, 69_991_251), device.SetInternalTriggerFrequency(70_000));

        Assert.Equal((VirtualDevice.Enq, (byte)0xA8, 0), (board.Requests[0].Lead, board.Requests[0].Command, board.Requests[0].Payload.Length));
        Assert.Equal((VirtualDevice.Soh, (byte)0xA8), (board.Requests[1].Lead, board.Requests[1].Command));
        Assert.Equal([0x70, 0x11, 0x01, 0x00], board.Requests[1].Payload);     // 70000 little endian
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public void SetInternalTriggerFrequency_TheDeviceRejects_IsARangeRejection(int hz)
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        var ex = Assert.Throws<DeviceException>(() => device.SetInternalTriggerFrequency(hz));

        Assert.True(ex.IsRejected(RejectCode.Range));
        Assert.Equal(0xA8, ex.Command);
        Assert.Equal(1u, board.InternalTriggerHz);
    }

    [Fact]
    public void SetInternalTriggerFrequency_ANegativeValue_IsNotSent()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetInternalTriggerFrequency(-1));
        Assert.Empty(board.Requests);
    }

    [Fact]
    public void ASetAnsweredWithTwoPackets_IsAResponseFailure()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.AnswersBothTriggerOutputs = true;

        var ex = Assert.Throws<DeviceException>(() => device.SetTriggerOutputOn(0, true));

        Assert.Equal(DeviceFailure.Response, ex.Failure);
    }

    [Fact]
    public void Bootloader_KnowsNoTriggerCommand()
    {
        (ProtocolControlDevice device, VirtualDevice board) = Create();
        board.FirmwareName = "PSU_MAIN_BL";

        Assert.True(Assert.Throws<DeviceException>(() => device.GetTriggerOutput(0)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetTriggerCounters(0)).IsRejected(RejectCode.UnknownCommand));
        Assert.True(Assert.Throws<DeviceException>(() => device.GetInternalTriggerFrequency()).IsRejected(RejectCode.UnknownCommand));
    }
}
