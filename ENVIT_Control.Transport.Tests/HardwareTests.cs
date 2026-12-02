using System.Globalization;
using System.Net;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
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

    // ---- Phase 3 (Instruction v00.02.04 section 6) ----

    /// <summary>Environment variable that allows the test which enables one Trigger Output for a few seconds: "1"
    /// or "2". Real pulses leave the connector of that output; the developer names an output that may pulse.</summary>
    public const string TriggerOutputVariable = "ENVIT_CTRL_TEST_TRIGGER_OUTPUT";

    /// <summary>Reads only: settings and counters of both Trigger Outputs and the frequency of the internal
    /// trigger.</summary>
    [HardwareFact(SerialVariable)]
    public void Serial_ReadsTheTriggerState() => ReadTriggerState(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));

    [HardwareFact(UdpVariable)]
    public void Udp_ReadsTheTriggerState() => ReadTriggerState(Ethernet(UdpVariable, EthernetProtocol.Udp));

    /// <summary>
    /// Changes the settings of both Trigger Outputs and the frequency in RAM and puts the old values back. The
    /// outputs stay off the whole time, so no pulse leaves the device; the test stops when an output is on.
    /// </summary>
    [HardwareFact(AllowSetVariable)]
    public void Serial_SetsAndRestoresTheTriggerSettings()
    {
        using IControlDevice device = _connector.Open(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));
        TriggerOutputSettings[] old = [device.GetTriggerOutput(0), device.GetTriggerOutput(1)];
        InternalTriggerFrequency oldFrequency = device.GetInternalTriggerFrequency();
        OperationMode oldMode = device.GetOperationMode();
        Assert.True(old.All(o => !o.On), "A Trigger Output is on; the test changes nothing then.");
        output.WriteLine($"before: {old[0]} / {old[1]} / {oldFrequency} / {oldMode}");
        try
        {
            // Every field, at its limits, with the output off.
            var low = new TriggerOutputSettings(0, false, TriggerOutputSettings.SourceInternal, RetriggerMode.Ignore, 0, 1, 1);
            var high = new TriggerOutputSettings(1, false, TriggerOutputSettings.SourceInternal, RetriggerMode.Restart, 65535, 65535, 65535);
            Assert.Equal(low, device.SetTriggerOutput(low));
            Assert.Equal(high, device.SetTriggerOutput(high));
            Assert.Equal(low, device.GetTriggerOutput(0));
            Assert.Equal(high, device.GetTriggerOutput(1));

            // What the device rejects (Instruction v00.02.01 section 2). Nothing changes.
            Rejected(RejectCode.Range, () => device.SetTriggerOutput(low with { Pulse = 0 }), "pulse 0");
            Rejected(RejectCode.Range, () => device.SetTriggerOutput(low with { Burst = 0 }), "burst 0");
            Rejected(RejectCode.Range, () => device.SetTriggerOutput(low with { Source = 33 }), "source 33");
            Rejected(RejectCode.Unsupported, () => device.SetTriggerOutput(low with { Source = 1 }), "source 1 (trigger input)");
            Assert.Equal(low, device.GetTriggerOutput(0));

            // Frequencies, low ones only (firmware Plan R26), and what the timer makes of them.
            foreach (int hz in new[] { 1, 7, 100, 999, 1000 })
            {
                InternalTriggerFrequency set = device.SetInternalTriggerFrequency(hz);
                output.WriteLine($"{hz} Hz: actual {set.ActualMilliHz} mHz");
                Assert.Equal(hz, set.Hz);
                Assert.InRange(set.ActualMilliHz, hz * 990L, hz * 1010L);
                Assert.Equal(set, device.GetInternalTriggerFrequency());
            }

            Rejected(RejectCode.Range, () => device.SetInternalTriggerFrequency(0), "0 Hz");
            Rejected(RejectCode.Range, () => device.SetInternalTriggerFrequency(100_001), "100001 Hz");
            Assert.Equal(1000, device.GetInternalTriggerFrequency().Hz);

            // A set of an output that is off stops no burst.
            Assert.All(new[] { 0, 1 }, o => Assert.False(device.GetTriggerCounters(o).Busy));
        }
        finally
        {
            device.SetTriggerOutput(old[0]);
            device.SetTriggerOutput(old[1]);
            device.SetInternalTriggerFrequency(oldFrequency.Hz);
        }

        Assert.Equal(old, new[] { device.GetTriggerOutput(0), device.GetTriggerOutput(1) });
        Assert.Equal(oldFrequency, device.GetInternalTriggerFrequency());
        Assert.Equal(oldMode, device.GetOperationMode());       // the trigger commands do not change the mode
    }

    /// <summary>
    /// Enables one Trigger Output with the internal trigger at 10 Hz for about 2 s and watches its counters, then
    /// makes a burst longer than the trigger period, clears the counters, switches the output off and puts
    /// everything back. Real pulses leave the connector: runs only for the output the developer named.
    /// </summary>
    [HardwareFact(TriggerOutputVariable)]
    public void Serial_RunsOneTriggerOutput()
    {
        int index = int.Parse(Environment.GetEnvironmentVariable(TriggerOutputVariable)!.Trim(), CultureInfo.InvariantCulture) - 1;
        using IControlDevice device = _connector.Open(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));
        TriggerOutputSettings old = device.GetTriggerOutput(index);
        InternalTriggerFrequency oldFrequency = device.GetInternalTriggerFrequency();
        Assert.False(old.On, "The Trigger Output is on already; the test changes nothing then.");
        try
        {
            // 10 Hz, 2 pulses of 100 us every 200 us: a burst of 400 us in a period of 100 ms.
            device.SetInternalTriggerFrequency(10);
            var burst = new TriggerOutputSettings(index, false, TriggerOutputSettings.SourceInternal, RetriggerMode.Restart, 1000, 1000, 2);
            Assert.Equal(burst, device.SetTriggerOutput(burst));
            Assert.Equal(TriggerOutputCounters.Zero(index), device.ClearTriggerCounters(index) with { Busy = false });
            Assert.True(device.SetTriggerOutputOn(index, true));
            Thread.Sleep(2000);
            TriggerOutputCounters run = device.GetTriggerCounters(index);
            output.WriteLine($"10 Hz for 2 s: {run}");
            Assert.InRange(run.Fire, 15u, 25u);
            Assert.InRange(run.Done, run.Fire - 1, run.Fire);
            Assert.Equal((0u, 0u, 0u), (run.Drop, run.Restart, run.Late));

            // A burst of 150 ms in the period of 100 ms, with times the program can set (1 ms, Plan D32): 75 pulses of
            // 1 ms every 2 ms. Restart: it starts again and never completes.
            TriggerOutputCounters afterSet = Counted(device, burst with { On = true, Delay = 10_000, Pulse = 10_000, Burst = 75 }, index);
            output.WriteLine($"long burst, Restart, 1 s: {afterSet}");
            Assert.True(afterSet.Restart >= 5, $"Restart {afterSet.Restart}");
            Assert.Equal(0u, afterSet.Done);

            // The same with Ignore: the triggers are dropped while it runs.
            TriggerOutputCounters ignored = Counted(
                device, burst with { On = true, Delay = 10_000, Pulse = 10_000, Burst = 75, Retrigger = RetriggerMode.Ignore }, index);
            output.WriteLine($"long burst, Ignore, 1 s: {ignored}");
            Assert.True(ignored.Drop >= 3, $"Drop {ignored.Drop}");
            Assert.Equal(0u, ignored.Restart);
        }
        finally
        {
            device.SetTriggerOutputOn(index, false);
            device.SetTriggerOutput(old with { On = false });
            device.SetInternalTriggerFrequency(oldFrequency.Hz);
        }

        TriggerOutputCounters end = device.GetTriggerCounters(index);
        output.WriteLine($"off: {end}");
        Assert.False(end.Busy);
        Assert.Equal(old, device.GetTriggerOutput(index));
        Assert.Equal(oldFrequency, device.GetInternalTriggerFrequency());
    }

    /// <summary>Sets the output, clears its counters and reads them after 1 s.</summary>
    private static TriggerOutputCounters Counted(IControlDevice device, TriggerOutputSettings settings, int index)
    {
        Assert.Equal(settings, device.SetTriggerOutput(settings));
        device.ClearTriggerCounters(index);
        Thread.Sleep(1000);
        return device.GetTriggerCounters(index);
    }

    private void Rejected(RejectCode code, Action request, string what)
    {
        var ex = Assert.Throws<DeviceException>(request);
        output.WriteLine($"{what}: {ex.Failure} {ex.RejectCode}");
        Assert.True(ex.IsRejected(code), $"{what}: {ex.Failure} {ex.RejectCode}, expected {code}");
    }

    private void ReadTriggerState(LinkSettings link)
    {
        using IControlDevice device = _connector.Open(link);
        DeviceInfo info = device.GetDeviceInfo();
        InternalTriggerFrequency frequency = device.GetInternalTriggerFrequency();

        output.WriteLine($"link: {device.LinkName}, firmware {device.GetVersion()}, trigger inputs {info.TriggerInputs}, trigger outputs {info.TriggerOutputs}");
        output.WriteLine($"internal trigger: {frequency.Hz} Hz, actual {frequency.ActualMilliHz} mHz");
        for (int o = 0; o < info.TriggerOutputs; o++)
        {
            TriggerOutputSettings settings = device.GetTriggerOutput(o);
            TriggerOutputCounters counters = device.GetTriggerCounters(o);
            output.WriteLine($"OUT {o + 1}: {settings}");
            output.WriteLine($"OUT {o + 1}: {counters}");
            Assert.Equal(o, settings.Output);
            Assert.Equal(o, counters.Output);
            Assert.True(settings.IsInRange);
        }

        Assert.Equal(2, info.TriggerOutputs);
        Assert.InRange(frequency.Hz, InternalTriggerFrequency.HzMin, InternalTriggerFrequency.HzMax);
        Assert.True(frequency.ActualMilliHz > 0);
    }

    // ---- Phase 4 (Instruction v00.03.04 section 7) ----

    /// <summary>Reads only: the network settings in RAM and the network state.</summary>
    [HardwareFact(SerialVariable)]
    public void Serial_ReadsTheNetworkState() => ReadNetworkState(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));

    [HardwareFact(UdpVariable)]
    public void Udp_ReadsTheNetworkState() => ReadNetworkState(Ethernet(UdpVariable, EthernetProtocol.Udp));

    /// <summary>
    /// Over the serial link: switches the device to TCP in RAM and applies it, connects over TCP, checks that a
    /// second TCP connection is refused (the checks held from Phase 1), and switches back to the settings of
    /// before. Nothing is saved: a reset brings the saved settings back in any case.
    /// </summary>
    [HardwareFact(AllowSetVariable)]
    public void Serial_SwitchesToTcpAndBack()
    {
        using IControlDevice serial = _connector.Open(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));
        NetworkSettings old = serial.GetNetworkSettings();
        NetworkStatus before = serial.GetNetworkStatus();
        output.WriteLine($"before: {old}, pending {before.Pending}, cable {before.LinkUp}");
        Assert.False(before.Pending, "Settings wait on the device; the test changes nothing then.");
        Assert.Equal(EthernetProtocol.Udp, old.Mode);
        Assert.True(before.LinkUp, "The Ethernet cable of the device has no link.");
        try
        {
            NetworkSettings tcp = old with { Mode = EthernetProtocol.Tcp };
            Assert.Equal(tcp, serial.SetNetworkSettings(tcp));
            Assert.True(serial.GetNetworkStatus().Pending);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            serial.ApplyNetworkSettings();

            // The serial link goes on, and tells when the device uses the new settings.
            NetworkStatus applied = WaitForNetwork(serial, s => !s.Pending && s.InUse == tcp, "the device to use TCP");
            output.WriteLine($"TCP in use after {watch.ElapsedMilliseconds} ms");

            using (IControlDevice first = OpenWhenReady(tcp.ToLink()))
            {
                output.WriteLine($"TCP {tcp.ToLink().DisplayName}: firmware {first.GetVersion()}, connected {watch.ElapsedMilliseconds} ms after the apply");
                Assert.True(first.GetVersion() >= DeviceInfo.MinimumFirmware);

                // The device takes one TCP connection (Plan section 4.3).
                var refused = Assert.Throws<LinkOpenException>(() => _connector.Open(tcp.ToLink()).Dispose());
                output.WriteLine($"second TCP connection: {refused.Failure} ({refused.Message})");
                Assert.Contains(refused.Failure, new[] { LinkOpenFailure.Refused, LinkOpenFailure.TimedOut });
                Assert.NotNull(first.GetVersion());         // the first connection goes on
            }

            Assert.Equal(applied.InUse, serial.GetNetworkStatus().InUse);
        }
        finally
        {
            serial.SetNetworkSettings(old);
            serial.ApplyNetworkSettings();
        }

        NetworkStatus end = WaitForNetwork(serial, s => !s.Pending && s.InUse == old, "the device to use the settings of before");
        output.WriteLine($"after: {end.InUse}");
        using IControlDevice udp = OpenWhenReady(old.ToLink());
        Assert.NotNull(udp.GetVersion());
    }

    /// <summary>
    /// The reconnect of the program (Instruction v00.03.02) on the device: connected over UDP, gives the device the
    /// next address in RAM, applies it and goes on over the new address; then the same back. The serial link puts
    /// the settings of before back when something fails. Nothing is saved.
    /// </summary>
    [HardwareFact(AllowSetVariable)]
    public async Task Udp_ChangesTheAddressAndReconnects()
    {
        EthernetLink link = Ethernet(UdpVariable, EthernetProtocol.Udp);
        NetworkSettings old;
        using (IControlDevice probe = _connector.Open(link))
        {
            old = probe.GetNetworkSettings();
            Assert.False(probe.GetNetworkStatus().Pending, "Settings wait on the device; the test changes nothing then.");
        }

        byte[] bytes = old.Address.GetAddressBytes();
        bytes[3] = (byte)(bytes[3] == 250 ? 249 : bytes[3] + 1);
        NetworkSettings moved = old with { Address = new System.Net.IPAddress(bytes) };
        output.WriteLine($"before: {old}; the test moves the device to {moved.Address} and back");
        DeviceSession? session = null;
        try
        {
            session = new SessionConnector(_connector).Connect(link, AccessMode.User).Session;
            Assert.NotNull(session);

            await session.SetNetworkSettingsAsync(moved);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            NetworkApplyResult there = await session.ApplyNetworkAsync(save: false);
            output.WriteLine($"to {moved.Address}: {there.Outcome} after {watch.ElapsedMilliseconds} ms, link {session.Link.DisplayName}");
            Assert.Equal(NetworkApplyOutcome.Reconnected, there.Outcome);
            Assert.Equal(moved.ToLink(), session.Link);
            Assert.Equal(moved, there.State.Status.InUse);
            Assert.NotNull(await session.RunAsync(d => d.GetVersion()));

            await session.SetNetworkSettingsAsync(old);
            watch.Restart();
            NetworkApplyResult back = await session.ApplyNetworkAsync(save: false);
            output.WriteLine($"back to {old.Address}: {back.Outcome} after {watch.ElapsedMilliseconds} ms, link {session.Link.DisplayName}");
            Assert.Equal(NetworkApplyOutcome.Reconnected, back.Outcome);
            Assert.Equal(old.ToLink(), session.Link);
            Assert.False(session.IsLinkLost);
        }
        finally
        {
            if (session is not null)
            {
                await session.CloseAsync();
            }

            // Whatever happened: the serial link puts the settings of before back.
            using IControlDevice serial = _connector.Open(new SerialLink(Environment.GetEnvironmentVariable(SerialVariable)!.Trim()));
            if (serial.GetNetworkSettings() != old || serial.GetNetworkStatus().Pending)
            {
                output.WriteLine("restoring the settings over the serial link");
                serial.SetNetworkSettings(old);
                serial.ApplyNetworkSettings();
                WaitForNetwork(serial, s => !s.Pending && s.InUse == old, "the device to use the settings of before");
            }
        }
    }

    private void ReadNetworkState(LinkSettings link)
    {
        using IControlDevice device = _connector.Open(link);
        NetworkSettings inRam = device.GetNetworkSettings();
        NetworkStatus status = device.GetNetworkStatus();

        output.WriteLine($"link: {device.LinkName}");
        output.WriteLine($"in RAM: {inRam.Mode} {inRam.Address}:{inRam.Port}, mask {inRam.SubnetMask}, gateway {inRam.Gateway}");
        output.WriteLine($"in use: {status.InUse.Mode} {status.InUse.Address}:{status.InUse.Port}, mask {status.InUse.SubnetMask}, gateway {status.InUse.Gateway}");
        output.WriteLine($"MAC {status.MacAddress} (set: {status.MacIsSet}), cable {status.LinkUp}, ready {status.Ready}, pending {status.Pending}");

        Assert.True(inRam.IsValid);
        Assert.True(status.InUse.IsValid);
        Assert.True(status.Ready);
        Assert.Equal(17, status.MacAddress.Length);
    }

    private static NetworkStatus WaitForNetwork(IControlDevice device, Func<NetworkStatus, bool> reached, string what)
    {
        DateTime end = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (true)
        {
            NetworkStatus status = device.GetNetworkStatus();
            if (reached(status))
            {
                return status;
            }

            Assert.True(DateTime.UtcNow < end, $"Waited 8 s for {what}.");
            Thread.Sleep(100);
        }
    }

    /// <summary>Opens the link and asks for the version until the device answers, for up to 10 s.</summary>
    private IControlDevice OpenWhenReady(LinkSettings link)
    {
        DateTime end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            IControlDevice? device = null;
            try
            {
                device = _connector.Open(link);
                device.GetVersion();
                return device;
            }
            catch (Exception ex) when (ex is DeviceException or LinkOpenException)
            {
                device?.Dispose();
                Assert.True(DateTime.UtcNow < end, $"The device did not answer at {link.DisplayName} within 10 s ({ex.Message}).");
                Thread.Sleep(300);
            }
        }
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
