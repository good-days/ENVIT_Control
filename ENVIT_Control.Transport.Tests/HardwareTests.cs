using System.Globalization;
using System.Net;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using Xunit.Abstractions;

namespace ENVIT_Control.Transport.Tests;

/// <summary>A test that needs a real device. It is skipped unless the environment variable names the link.</summary>
public sealed class HardwareFactAttribute : FactAttribute
{
    public HardwareFactAttribute(string variable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
        {
            Skip = $"Device test: set {variable} to run it.";
        }
    }
}

/// <summary>
/// Device tests of Phase 1 (Plan section 11, Instruction v00.00.06 section 8). They connect in User Mode only:
/// reads, and one Lock when an earlier admin connection left the area open. Nothing is saved on the device and no
/// key is used. Links: ENVIT_CTRL_TEST_SERIAL = "COM7", ENVIT_CTRL_TEST_UDP and ENVIT_CTRL_TEST_TCP =
/// "192.168.0.100:1000".
/// </summary>
public class HardwareTests(ITestOutputHelper output)
{
    public const string SerialVariable = "ENVIT_CTRL_TEST_SERIAL";
    public const string UdpVariable = "ENVIT_CTRL_TEST_UDP";
    public const string TcpVariable = "ENVIT_CTRL_TEST_TCP";

    private readonly ProtocolDeviceConnector _connector = new();

    [HardwareFact(SerialVariable)]
    public void Serial_UserModeConnection() => Connect(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));

    [HardwareFact(UdpVariable)]
    public void Udp_UserModeConnection() => Connect(Ethernet(UdpVariable, EthernetProtocol.Udp));

    [HardwareFact(TcpVariable)]
    public void Tcp_UserModeConnection() => Connect(Ethernet(TcpVariable, EthernetProtocol.Tcp));

    [HardwareFact(TcpVariable)]
    public void Tcp_SecondConnection_IsRefused()
    {
        EthernetLink link = Ethernet(TcpVariable, EthernetProtocol.Tcp);
        using IControlDevice first = _connector.Open(link);
        output.WriteLine($"first connection: firmware {first.GetVersion()}");

        var ex = Assert.Throws<LinkOpenException>(() => _connector.Open(link));

        output.WriteLine($"second connection: {ex.Failure} ({ex.Message})");
        Assert.Equal(LinkOpenFailure.Refused, ex.Failure);
        Assert.Equal(first.GetVersion(), first.GetVersion());       // the first connection still works
    }

    [HardwareFact(TcpVariable)]
    // Measured 2026-12-02 on PSU_MAIN_APP v00.09.15: a closed TCP port of the device, and the device in UDP mode,
    // answer Refused after about 2 s. TimedOut stays allowed for a host that drops the request.
    public void Tcp_WrongPort_TimesOutOrIsRefused()
    {
        EthernetLink link = Ethernet(TcpVariable, EthernetProtocol.Tcp);
        var wrong = new EthernetLink(EthernetProtocol.Tcp, link.Address, link.Port == 65535 ? 65534 : link.Port + 1);

        var ex = Assert.Throws<LinkOpenException>(() => _connector.Open(wrong));

        output.WriteLine($"wrong port {wrong.Port}: {ex.Failure} ({ex.Message})");
        Assert.Contains(ex.Failure, new[] { LinkOpenFailure.TimedOut, LinkOpenFailure.Refused });
    }

    // ---- Phase 2 (Instruction v00.01.04 section 8) ----

    /// <summary>Environment variable that allows tests which change values in the RAM of the device with every
    /// output off. Set it to 1.</summary>
    public const string AllowSetVariable = "ENVIT_CTRL_TEST_ALLOW_SET";

    /// <summary>Environment variable that allows the test which switches a real output on: the 1 based number of
    /// the LED channel to use, for example "3". The developer names a channel that is safe to switch on.</summary>
    public const string OutputChannelVariable = "ENVIT_CTRL_TEST_OUTPUT_CHANNEL";

    /// <summary>Reads only: brightness, output state and PSU state of the device.</summary>
    [HardwareFact(SerialVariable)]
    public void Serial_ReadsTheState() => ReadState(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));

    [HardwareFact(UdpVariable)]
    public void Udp_ReadsTheState() => ReadState(Ethernet(UdpVariable, EthernetProtocol.Udp));

    /// <summary>Changes the brightness of every LED channel in RAM and puts the old values back. No output is
    /// switched; the test stops when an output is requested on.</summary>
    [HardwareFact(AllowSetVariable)]
    public void Serial_SetsAndRestoresTheBrightness()
    {
        using IControlDevice device = _connector.Open(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));
        OutputState before = device.GetOutputState();
        Assert.True(before.Requested == 0, $"An output is requested on (0x{before.Requested:X8}); the test changes nothing then.");
        IReadOnlyList<int> old = device.GetBrightnessAll();
        output.WriteLine($"brightness before: {string.Join(", ", old)}");
        try
        {
            for (int channel = 0; channel < old.Count; channel++)
            {
                int value = 100 + channel;
                Assert.Equal(value, device.SetBrightness(channel, value));
            }

            Assert.Equal(Enumerable.Range(0, old.Count).Select(c => 100 + c), device.GetBrightnessAll());
            Assert.Equal(OperationMode.Continuous, device.GetOperationMode());

            var tooBright = Assert.Throws<DeviceException>(() => device.SetBrightness(0, 1024));
            Assert.True(tooBright.IsRejected(RejectCode.Range));
            var noChannel = Assert.Throws<DeviceException>(() => device.SetBrightness(old.Count, 1));
            output.WriteLine($"channel {old.Count + 1} (not on the device): {noChannel.Failure} {noChannel.RejectCode}");
            Assert.Equal(DeviceFailure.Rejected, noChannel.Failure);
        }
        finally
        {
            for (int channel = 0; channel < old.Count; channel++)
            {
                device.SetBrightness(channel, old[channel]);
            }
        }

        Assert.Equal(old, device.GetBrightnessAll());
        Assert.Equal(0u, device.GetOutputState().Requested);
    }

    /// <summary>Switches one output on at a low brightness, takes the brightness to 0 and back, and switches it off
    /// again (Plan D20, D25). Runs only for the channel the developer named.</summary>
    [HardwareFact(OutputChannelVariable)]
    public void Serial_SwitchesOneOutputOnAndOff()
    {
        int channel = int.Parse(Environment.GetEnvironmentVariable(OutputChannelVariable)!.Trim(), CultureInfo.InvariantCulture) - 1;
        using IControlDevice device = _connector.Open(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));
        int old = device.GetBrightnessAll()[channel];
        uint bit = 1u << channel;
        try
        {
            Assert.Equal(50, device.SetBrightness(channel, 50));
            OutputSwitch asked = device.SetOutput(channel, true);
            output.WriteLine($"on asked: requested {asked.Requested}, actual {asked.Actual}");
            Assert.True(asked.Requested);

            OutputState on = WaitForState(device, s => (s.Pending & bit) == 0, "the write to end");
            Report("on, brightness 50", on, channel);
            Assert.True((on.Requested & bit) != 0);

            device.SetBrightness(channel, 0);
            OutputState dark = WaitForState(device, s => (s.Pending & bit) == 0 && (s.Actual & bit) == 0, "the dark channel to switch off");
            Report("brightness 0", dark, channel);
            Assert.True((dark.Requested & bit) != 0);       // the request stays (firmware v00.09.15)

            device.SetBrightness(channel, 50);
            OutputState again = WaitForState(device, s => (s.Pending & bit) == 0, "the write to end");
            Report("brightness 50 again", again, channel);
        }
        finally
        {
            OutputSwitch off = device.SetOutput(channel, false);
            output.WriteLine($"off: requested {off.Requested}, actual {off.Actual}");
            device.SetBrightness(channel, old);
        }

        OutputState end = WaitForState(device, s => (s.Pending & bit) == 0 && (s.Actual & bit) == 0, "the output to switch off");
        Report("off", end, channel);
        Assert.Equal(0u, end.Requested & bit);
    }

    private void ReadState(LinkSettings link)
    {
        using IControlDevice device = _connector.Open(link);

        IReadOnlyList<int> brightness = device.GetBrightnessAll();
        OutputState state = device.GetOutputState();
        PsuState psu = device.GetPsuState();
        DeviceInfo info = device.GetDeviceInfo();

        output.WriteLine($"link: {device.LinkName}, firmware {device.GetVersion()}");
        output.WriteLine($"brightness: {string.Join(", ", brightness)}");
        output.WriteLine($"output: requested 0x{state.Requested:X8}, actual 0x{state.Actual:X8}, pending 0x{state.Pending:X8}, "
            + $"error 0x{state.Error:X8}, warning 0x{state.Warning:X8}");
        output.WriteLine($"errors: {string.Join(", ", state.Errors.Take(info.LedChannels))}");
        output.WriteLine($"psu: verify running {psu.VerifyRunning}, released {psu.OutputsReleased}, usable 0x{psu.Usable:X8}, "
            + $"lost 0x{psu.Lost:X8}, fault 0x{psu.Fault:X8}, abnormal {psu.Abnormal}");
        var status = new DeviceStatus(device.GetOperationMode(), state, psu);
        for (int c = 0; c < info.LedChannels; c++)
        {
            ChannelHealth health = ChannelHealth.Of(status, c);
            output.WriteLine($"CH {c + 1}: {health.Condition} {health.Issue} {health.Error}");
        }

        Assert.Equal(info.LedChannels, brightness.Count);
        Assert.Equal(32, state.Errors.Count);
        Assert.All(brightness, b => Assert.InRange(b, 0, info.BrightnessMax));
    }

    private void Report(string step, OutputState state, int channel)
    {
        uint bit = 1u << channel;
        output.WriteLine($"{step}: requested {(state.Requested & bit) != 0}, actual {(state.Actual & bit) != 0}, "
            + $"pending {(state.Pending & bit) != 0}, error {state.ErrorOf(channel)}, warning {(state.Warning & bit) != 0}");
    }

    private static OutputState WaitForState(IControlDevice device, Func<OutputState, bool> reached, string what)
    {
        DateTime end = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (true)
        {
            OutputState state = device.GetOutputState();
            if (reached(state))
            {
                return state;
            }

            Assert.True(DateTime.UtcNow < end, $"Waited 3 s for {what}.");
            Thread.Sleep(100);
        }
    }

    /// <summary>Runs the User Mode connection and writes what the device answered. A refusal is a valid answer of
    /// a device (not provisioned, bootloader); only a failed request fails the test.</summary>
    private void Connect(LinkSettings link)
    {
        using IControlDevice device = _connector.Open(link);
        var frames = new List<DeviceTraceEventArgs>();
        device.Trace += (_, e) => frames.Add(e);

        ConnectResult result = ConnectionSequence.Run(device, AccessMode.User);

        output.WriteLine($"link: {device.LinkName}");
        output.WriteLine($"status: {result.Status}, refusal: {result.Refusal}, failed step: {result.FailedStep}, error: {result.Error?.Message}");
        output.WriteLine($"firmware: {result.FirmwareVersion}");
        if (result.Info is { } info)
        {
            output.WriteLine($"model '{info.ModelName}', S/N '{info.SerialNumber}', LED {info.LedChannels}, trigger in {info.TriggerInputs}, "
                + $"trigger out {info.TriggerOutputs}, motors {info.Motors}, mode mask 0x{info.ModeMask:X2}/0x{info.ModeDefined:X2}, "
                + $"brightness max {info.BrightnessMax}");
        }

        output.WriteLine($"operation mode: {result.OperationMode}");
        foreach (DeviceTraceEventArgs frame in frames)
        {
            output.WriteLine($"{frame.Kind,-9} {Convert.ToHexString(frame.Data)}");
        }

        Assert.NotEqual(ConnectStatus.Failed, result.Status);
        Assert.NotNull(result.FirmwareVersion);
        Assert.False(device.IsUnlocked());      // User Mode leaves the administrator area closed
        if (result.IsConnected)
        {
            Assert.True(result.Info!.IsProvisioned);
            Assert.InRange(result.Info.LedChannels, 1, 32);
            Assert.Equal(2, result.Info.TriggerOutputs);
            Assert.Equal(1023, result.Info.BrightnessMax);
            Assert.True(result.Info.Supports(OperationMode.Continuous));
            Assert.True(result.FirmwareVersion >= DeviceInfo.MinimumFirmware);
        }
    }

    private static EthernetLink Ethernet(string variable, EthernetProtocol protocol)
    {
        string[] parts = Environment.GetEnvironmentVariable(variable)!.Trim().Split(':');
        Assert.True(parts.Length == 2, $"{variable} must be address:port.");
        return new EthernetLink(protocol, IPAddress.Parse(parts[0]), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
