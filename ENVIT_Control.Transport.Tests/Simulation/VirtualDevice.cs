using System.Buffers.Binary;
using System.Text;
using ENVIT_Protocol;

namespace ENVIT_Control.Transport.Tests.Simulation;

/// <summary>
/// A device for the transport tests (Instruction v00.00.03 section 4): an <see cref="IEnvitTransport"/> that
/// answers the requests of the protocol DLL with the frame of PSU_MAIN_APP v00.09.12 and later,
/// [SOH/ENQ][STX][CMD][LEN_L][LEN_H][payload][ETX][BCC]. It knows the commands of the connection: version (0xF0),
/// device information (0xF3), operation mode (0xF4), administrator lock (0xFE) and FW name (0x71).
/// <para>
/// Reduced from the virtual Main Board of ENVIT_Manufacture
/// (ENVIT_Manufacture.MainBoard.Transport.Tests/Simulation/VirtualMainBoard.cs). The frame handling is written here
/// because the DLL does not publish its frame layer. A Write is taken as one frame. The key is a made-up value.
/// </para>
/// </summary>
internal sealed class VirtualDevice : IEnvitTransport, IDisposable
{
    public const byte Soh = 0x01;
    public const byte Enq = 0x05;
    public const byte Ack = 0x06;
    public const byte Nak = 0x15;
    public const byte Stx = 0x02;
    public const byte Etx = 0x03;

    private const int ModelLength = 32;
    private const int SerialLength = 16;

    private readonly Queue<byte> _line = new();

    // ---- what the tests set ----

    public byte[] Version { get; set; } = [0, 9, 15];

    public string FirmwareName { get; set; } = "PSU_MAIN_APP";

    public bool IsBootloader => FirmwareName == "PSU_MAIN_BL";

    /// <summary>False: an application older than v00.09.15.</summary>
    public bool KnowsDeviceInfo { get; set; } = true;

    public string ModelName { get; set; } = "EVSRC-VIRTUAL";

    public string SerialNumber { get; set; } = "VD0000001";

    public byte LedChannels { get; set; } = 4;

    public byte TriggerInputs { get; set; }

    public byte TriggerOutputs { get; set; } = 2;

    public byte Motors { get; set; }

    public byte ModeMask { get; set; } = 0x01;

    public byte OperationMode { get; set; }

    public byte[] MasterKey { get; set; } = "VIRTUAL-KEY"u8.ToArray();

    public bool Unlocked { get; set; }

    /// <summary>Continuous brightness per channel.</summary>
    public ushort[] Brightness { get; } = new ushort[32];

    /// <summary>Channels requested on. The outputs follow at once here.</summary>
    public uint OnRequested { get; set; }

    /// <summary>Channels on. Null: the same as <see cref="OnRequested"/>.</summary>
    public uint? OnActualOverride { get; set; }

    public uint OnActual => OnActualOverride ?? OnRequested;

    /// <summary>0 idle, 1 running, 2 done.</summary>
    public byte VerifyState { get; set; } = 2;

    public uint Lost { get; set; }

    public uint Fault { get; set; }

    /// <summary>0 operable, 1 verify, 2 emergency stop, 3 bus, 4 update.</summary>
    public byte Abnormal { get; set; }

    /// <summary>Channels with a write that has not ended.</summary>
    public uint Pending { get; set; }

    /// <summary>Channels with a module warning.</summary>
    public uint Warn { get; set; }

    /// <summary>Last write error per channel (0 none, 1 nack, 2 bus, 3 readback, 4 stall, 5 lost, 7 CML).</summary>
    public byte[] WriteErrors { get; } = new byte[32];

    /// <summary>True: the 48 byte output state of firmware v00.09.14.</summary>
    public bool OldOutputState { get; set; }

    public int SaveCount { get; private set; }

    /// <summary>The save fails with this flash status (NAK 0x06 + status).</summary>
    public byte? SaveFault { get; set; }

    // Trigger Outputs (0xA3, 0xA4, 0xA9) and the internal trigger source (0xA8), firmware defaults.

    /// <summary>Settings of TO1 and TO2 as (on, source, retrig, delay, pulse, burst).</summary>
    public (byte On, byte Source, byte Retrig, ushort Delay, ushort Pulse, ushort Burst)[] TriggerSettings { get; } =
    [
        (0, 0, 1, 10, 10, 1), (0, 0, 1, 10, 10, 1),
    ];

    /// <summary>Counters of TO1 and TO2 as (fire, drop, rst, done, late, busy, abort).</summary>
    public (uint Fire, uint Drop, uint Rst, uint Done, uint Late, byte Busy, uint Abort)[] TriggerCounters { get; } = new (uint, uint, uint, uint, uint, byte, uint)[2];

    public uint InternalTriggerHz { get; set; } = 1;

    /// <summary>What the timer makes, in mHz. Null: the frequency set.</summary>
    public uint? InternalTriggerActualMhz { get; set; }

    /// <summary>True: a set or clear of one TO answers the packets of both, which no device does.</summary>
    public bool AnswersBothTriggerOutputs { get; set; }

    // Network (0xE0, 0xE7, 0xE9, 0xEF). Settings as the 15 bytes of 0xE0: [mode][port u16][ip 4][subnet 4][gateway 4].

    /// <summary>Settings in RAM. Default: UDP, port 1000, 192.168.0.100 / 255.255.255.0, no gateway.</summary>
    public byte[] NetworkInRam { get; set; } = [0, 0xE8, 0x03, 192, 168, 0, 100, 255, 255, 255, 0, 0, 0, 0, 0];

    /// <summary>Settings in use.</summary>
    public byte[] NetworkInUse { get; set; } = [0, 0xE8, 0x03, 192, 168, 0, 100, 255, 255, 255, 0, 0, 0, 0, 0];

    public byte[] Mac { get; set; } = [0x02, 0x00, 0x00, 0x56, 0x44, 0x01];

    /// <summary>0 = calculated from the unique ID, 1 = set.</summary>
    public byte MacSource { get; set; }

    public bool EthernetLink { get; set; } = true;

    public bool EthernetReady { get; set; } = true;

    public int NetworkApplyCount { get; private set; }

    /// <summary>The next request gets no response.</summary>
    public bool DropNextResponse { get; set; }

    /// <summary>The next response has a wrong check byte.</summary>
    public bool DamageNextResponse { get; set; }

    /// <summary>Thrown by the next Write, once: a broken link.</summary>
    public Exception? WriteFault { get; set; }

    // ---- what the tests read ----

    public bool IsDisposed { get; private set; }

    /// <summary>Requests as (lead, command, payload), in order.</summary>
    public List<(byte Lead, byte Command, byte[] Payload)> Requests { get; } = [];

    public IEnumerable<byte> Commands => Requests.Select(r => r.Command);

    // ---- IEnvitTransport ----

    public void Write(byte[] buffer, int offset, int count)
    {
        if (WriteFault is { } fault)
        {
            WriteFault = null;
            throw fault;
        }

        ReadOnlySpan<byte> frame = buffer.AsSpan(offset, count);
        if (frame.Length < 7 || frame[0] is not (Soh or Enq) || frame[1] != Stx)
        {
            return;     // not the start of a frame: no response
        }

        byte command = frame[2];
        int length = BinaryPrimitives.ReadUInt16LittleEndian(frame[3..]);
        if (frame.Length != length + 7 || frame[5 + length] != Etx || frame[6 + length] != Bcc(frame[..(6 + length)]))
        {
            Respond(Nak, command, []);      // frame error: NAK without payload
            return;
        }

        byte[] payload = frame.Slice(5, length).ToArray();
        Requests.Add((frame[0], command, payload));
        (bool ok, byte[] answer) = Handle(frame[0], command, payload);
        Respond(ok ? Ack : Nak, command, answer);
    }

    public int Read(byte[] buffer, int offset, int count, int timeoutMs)
    {
        if (_line.Count == 0)
        {
            if (timeoutMs > 0)
            {
                Thread.Sleep(Math.Min(timeoutMs, 10));      // let the DLL's own timeout run without spinning
            }

            return 0;
        }

        int n = Math.Min(count, _line.Count);
        for (int i = 0; i < n; i++)
        {
            buffer[offset + i] = _line.Dequeue();
        }

        return n;
    }

    public void Dispose() => IsDisposed = true;

    // ---- frames ----

    public static byte[] BuildFrame(byte lead, byte command, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[payload.Length + 7];
        frame[0] = lead;
        frame[1] = Stx;
        frame[2] = command;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3), (ushort)payload.Length);
        payload.CopyTo(frame.AsSpan(5));
        frame[5 + payload.Length] = Etx;
        frame[6 + payload.Length] = Bcc(frame.AsSpan(0, 6 + payload.Length));
        return frame;
    }

    private static byte Bcc(ReadOnlySpan<byte> bytes)
    {
        byte x = 0;
        foreach (byte b in bytes)
        {
            x ^= b;
        }

        return x;
    }

    private void Respond(byte lead, byte command, byte[] payload)
    {
        if (DropNextResponse)
        {
            DropNextResponse = false;
            return;
        }

        byte[] frame = BuildFrame(lead, command, payload);
        if (DamageNextResponse)
        {
            DamageNextResponse = false;
            frame[^1] ^= 0xFF;
        }

        foreach (byte b in frame)
        {
            _line.Enqueue(b);
        }
    }

    // ---- commands ----

    private static (bool, byte[]) Ok(params byte[] payload) => (true, payload);

    private static (bool, byte[]) No(byte code) => (false, [code]);

    private (bool Ok, byte[] Payload) Handle(byte lead, byte command, byte[] p)
    {
        bool read = lead == Enq;

        // Administrator area (bit 7 = 0): unknown while locked.
        if ((command & 0x80) == 0 && !Unlocked)
        {
            return No(0x01);
        }

        switch (command)
        {
            case 0xF0:
                return read ? Ok(Version) : No(0x02);

            case 0xF3:
                if (IsBootloader || !KnowsDeviceInfo)
                {
                    return No(0x01);
                }

                if (!read)
                {
                    return No(0x02);
                }

                return p.Length == 0 ? Ok(DeviceInfo()) : No(0x03);

            case 0xF4:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                return read ? Ok(OperationMode) : No(0x02);

            case 0xFE:
                if (read)
                {
                    return p.Length == 0 ? Ok((byte)(Unlocked ? 1 : 0)) : No(0x03);
                }

                if (p.Length == 0)
                {
                    return No(0x03);
                }

                if (p[0] == 0x00)
                {
                    if (p.Length != 1)
                    {
                        return No(0x03);
                    }

                    Unlocked = false;
                    return Ok();
                }

                if (p[0] == 0x01)
                {
                    Unlocked = p.AsSpan(1).SequenceEqual(MasterKey);
                    return Unlocked ? Ok() : No(0x07);
                }

                return No(0x07);

            case 0x71:
                return read ? Ok(Encoding.ASCII.GetBytes(FirmwareName)) : No(0x02);

            case 0xCC:
                return IsBootloader ? No(0x01) : ContBright(read, p);

            case 0xCD:
                return IsBootloader ? No(0x01) : ContOnOff(read, p);

            case 0x99:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                return read ? Ok(Masks(OnRequested, OnActual)) : No(0x02);

            case 0x9B:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                return read ? Ok(OutputState()) : No(0x02);

            case 0x97:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                return read ? Ok(PsState()) : No(0x02);

            case 0xA3:
                return IsBootloader ? No(0x01) : TriggerAll(read, p);

            case 0xA4:
                return IsBootloader ? No(0x01) : TriggerOnOff(read, p);

            case 0xA8:
                return IsBootloader ? No(0x01) : InternalTrigger(read, p);

            case 0xA9:
                return IsBootloader ? No(0x01) : TriggerCount(read, p);

            case 0xE0:
                return IsBootloader ? No(0x01) : NetworkAll(read, p);

            case 0xE9:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                return read ? Ok(NetworkStatus()) : No(0x02);

            case 0xE7:
            case 0xEF:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                if (read || p.Length != 0)
                {
                    return No(read ? (byte)0x02 : (byte)0x03);
                }

                if (command == 0xE7)
                {
                    if (SaveFault is { } saveFault)
                    {
                        return (false, [0x06, saveFault]);
                    }

                    SaveCount++;
                }

                // The settings are used after the response; the tests look at them after the call.
                if (!NetworkInRam.AsSpan().SequenceEqual(NetworkInUse))
                {
                    NetworkInUse = [.. NetworkInRam];
                    NetworkApplyCount++;
                }

                return Ok();

            case 0xFF:
                if (IsBootloader)
                {
                    return No(0x01);
                }

                if (read)
                {
                    return No(0x02);        // the status read is not used by the program yet
                }

                if (SaveFault is { } fault)
                {
                    return (false, [0x06, fault]);
                }

                SaveCount++;
                return Ok();

            default:
                return No(0x01);
        }
    }

    /// <summary>0xCC: ENQ without payload = brt u16 of every LED channel; ENQ [ch] = [ch][brt]; SOH [ch][brt] = the
    /// same answer after the change, channel 0xFF = every channel (firmware proto_app_led_handler.c).</summary>
    private (bool, byte[]) ContBright(bool read, byte[] p)
    {
        if (read)
        {
            if (p.Length == 0)
            {
                return Ok(BrightAll());
            }

            if (p.Length != 1)
            {
                return No(0x03);
            }

            return p[0] < 32 ? Ok(BrightOne(p[0])) : No(0x04);
        }

        if (p.Length != 3)
        {
            return No(0x03);
        }

        byte ch = p[0];
        ushort brt = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(1));
        if ((ch >= 32 && ch != 0xFF) || brt > 1023)
        {
            return No(0x04);
        }

        OperationMode = 0;
        if (ch == 0xFF)
        {
            if (LedChannels == 0)
            {
                return No(0x05);
            }

            for (int c = 0; c < LedChannels; c++)
            {
                Brightness[c] = brt;
            }

            return Ok(BrightAll());
        }

        if (ch >= LedChannels)
        {
            return No(0x04);        // no model known for the channel
        }

        Brightness[ch] = brt;
        return Ok(BrightOne(ch));
    }

    /// <summary>0xCD: ENQ [ch] and SOH [ch][on] answer [ch][on_req][on_act].</summary>
    private (bool, byte[]) ContOnOff(bool read, byte[] p)
    {
        if (read)
        {
            if (p.Length != 1)
            {
                return No(0x03);
            }

            return p[0] < 32 ? Ok(OnOff(p[0])) : No(0x04);
        }

        if (p.Length != 2)
        {
            return No(0x03);
        }

        if (p[0] >= 32 || p[1] > 1)
        {
            return No(0x04);
        }

        OperationMode = 0;
        uint bit = 1u << p[0];
        if (p[1] == 1 && (Abnormal != 0 || p[0] >= LedChannels))
        {
            return No(0x05);
        }

        OnRequested = p[1] == 1 ? OnRequested | bit : OnRequested & ~bit;
        return Ok(OnOff(p[0]));
    }

    // ---- Trigger Outputs. [to]: 1 = TO1, 2 = TO2, 3 = both (set and clear only). A set answers one packet per
    //      selected TO, TO1 first. ----

    /// <summary>The TO indexes a selection names, or null when the byte is no selection.</summary>
    private static int[]? Selected(byte to, bool read) => to switch
    {
        1 => [0],
        2 => [1],
        3 when !read => [0, 1],
        _ => null,
    };

    private byte[] Each(int[] selected, Func<int, byte[]> packet)
    {
        int[] answered = AnswersBothTriggerOutputs ? [0, 1] : selected;
        return [.. answered.SelectMany(packet)];
    }

    /// <summary>0xA3: [to][on][source][retrig][delay u16][pulse u16][burst u16], 10 bytes.</summary>
    private (bool, byte[]) TriggerAll(bool read, byte[] p)
    {
        if (p.Length != (read ? 1 : 10))
        {
            return No(0x03);
        }

        if (Selected(p[0], read) is not { } selected)
        {
            return No(0x04);
        }

        if (!read)
        {
            ushort delay = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(4));
            ushort pulse = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(6));
            ushort burst = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(8));
            if (p[1] > 1 || p[2] > 32 || p[3] > 1 || pulse == 0 || burst == 0)
            {
                return No(0x04);
            }

            if (p[2] != 0 && p[2] > TriggerInputs)
            {
                return No(0x08);
            }

            foreach (int k in selected)
            {
                TriggerSettings[k] = (p[1], p[2], p[3], delay, pulse, burst);
            }
        }

        return Ok(Each(selected, k =>
        {
            var packet = new byte[10];
            packet[0] = (byte)(k + 1);
            packet[1] = TriggerSettings[k].On;
            packet[2] = TriggerSettings[k].Source;
            packet[3] = TriggerSettings[k].Retrig;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), TriggerSettings[k].Delay);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), TriggerSettings[k].Pulse);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8), TriggerSettings[k].Burst);
            return packet;
        }));
    }

    /// <summary>0xA4: [to][on].</summary>
    private (bool, byte[]) TriggerOnOff(bool read, byte[] p)
    {
        if (p.Length != (read ? 1 : 2))
        {
            return No(0x03);
        }

        if (Selected(p[0], read) is not { } selected || (!read && p[1] > 1))
        {
            return No(0x04);
        }

        if (!read)
        {
            foreach (int k in selected)
            {
                TriggerSettings[k].On = p[1];
            }
        }

        return Ok(Each(selected, k => [(byte)(k + 1), TriggerSettings[k].On]));
    }

    /// <summary>0xA9: ENQ [to] = the counters; SOH [to] = clear, answered with the counters read after it.
    /// Packet: [to][fire][drop][rst][done][late] u32 each, [busy], [abort u32]: 26 bytes.</summary>
    private (bool, byte[]) TriggerCount(bool read, byte[] p)
    {
        if (p.Length != 1)
        {
            return No(0x03);
        }

        if (Selected(p[0], read) is not { } selected)
        {
            return No(0x04);
        }

        if (!read)
        {
            foreach (int k in selected)
            {
                TriggerCounters[k] = (0, 0, 0, 0, 0, TriggerCounters[k].Busy, 0);
            }
        }

        return Ok(Each(selected, k =>
        {
            var packet = new byte[26];
            packet[0] = (byte)(k + 1);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(1), TriggerCounters[k].Fire);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(5), TriggerCounters[k].Drop);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(9), TriggerCounters[k].Rst);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(13), TriggerCounters[k].Done);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(17), TriggerCounters[k].Late);
            packet[21] = TriggerCounters[k].Busy;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(22), TriggerCounters[k].Abort);
            return packet;
        }));
    }

    /// <summary>0xA8: ENQ without payload, SOH [hz u32]; answer [hz u32][actual mHz u32].</summary>
    private (bool, byte[]) InternalTrigger(bool read, byte[] p)
    {
        if (p.Length != (read ? 0 : 4))
        {
            return No(0x03);
        }

        if (!read)
        {
            uint hz = BinaryPrimitives.ReadUInt32LittleEndian(p);
            if (hz is 0 or > 100_000)
            {
                return No(0x04);
            }

            InternalTriggerHz = hz;
        }

        return Ok(Masks(InternalTriggerHz, InternalTriggerActualMhz ?? InternalTriggerHz * 1000));
    }

    /// <summary>0xE0: ENQ without payload = the settings in RAM; SOH with the 15 bytes sets them. Range (0x04) for a
    /// mode above 1, port 0, an address 0.0.0.0, 127.x or 224 and above, a mask that is not /1 to /30, a gateway
    /// that is neither 0.0.0.0 nor a host address.</summary>
    private (bool, byte[]) NetworkAll(bool read, byte[] p)
    {
        if (read)
        {
            return p.Length == 0 ? Ok([.. NetworkInRam]) : No(0x03);
        }

        if (p.Length != 15)
        {
            return No(0x03);
        }

        static bool Host(ReadOnlySpan<byte> a) => !(a[0] == 0 && a[1] == 0 && a[2] == 0 && a[3] == 0) && a[0] != 127 && a[0] < 224;
        uint mask = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(7));
        int ones = System.Numerics.BitOperations.LeadingZeroCount(~mask);
        bool maskValid = ones is >= 1 and <= 30 && (mask << ones) == 0;
        bool gatewayValid = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(11)) == 0 || Host(p.AsSpan(11, 4));
        if (p[0] > 1 || BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(1)) == 0 || !Host(p.AsSpan(3, 4)) || !maskValid || !gatewayValid)
        {
            return No(0x04);
        }

        NetworkInRam = [.. p];
        return Ok([.. NetworkInRam]);
    }

    /// <summary>0xE9, 57 bytes: [link][phy][sock][mode][ip 4][subnet 4][gateway 4][port u16][mac 6][mac source]
    /// [pending][ready][peer ip 4][peer port u16][rx][tx][tx err][link down][reinit][epoch] (u32 each).</summary>
    private byte[] NetworkStatus()
    {
        var p = new byte[57];
        byte[] use = NetworkInUse;
        p[0] = (byte)(EthernetLink ? 1 : 0);
        p[1] = (byte)(EthernetLink ? 0x07 : 0x00);
        p[2] = use[0] == 1 ? (byte)0x14 : (byte)0x22;
        p[3] = use[0];
        use.AsSpan(3, 12).CopyTo(p.AsSpan(4));
        use.AsSpan(1, 2).CopyTo(p.AsSpan(16));
        Mac.CopyTo(p.AsSpan(18));
        p[24] = MacSource;
        p[25] = (byte)(NetworkInRam.AsSpan().SequenceEqual(use) ? 0 : 1);
        p[26] = (byte)(EthernetReady ? 1 : 0);
        return p;
    }

    private byte[] BrightOne(byte ch)
    {
        var p = new byte[3];
        p[0] = ch;
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(1), Brightness[ch]);
        return p;
    }

    private byte[] BrightAll()
    {
        var p = new byte[LedChannels * 2];
        for (int c = 0; c < LedChannels; c++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(c * 2), Brightness[c]);
        }

        return p;
    }

    private byte[] OnOff(byte ch) =>
        [ch, (byte)((OnRequested >> ch) & 1), (byte)((OnActual >> ch) & 1)];

    private static byte[] Masks(uint first, uint second)
    {
        var p = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(p, first);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), second);
        return p;
    }

    /// <summary>0x9B answer: on_req, on_act, pending, error (u32 each), err[32], and warn u32 since firmware
    /// v00.09.15 (52 bytes). <see cref="OldOutputState"/> answers the 48 bytes of v00.09.14.</summary>
    private byte[] OutputState()
    {
        var p = new byte[OldOutputState ? 48 : 52];
        BinaryPrimitives.WriteUInt32LittleEndian(p, OnRequested);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), OnActual);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), Pending);
        uint error = 0;
        for (int c = 0; c < 32; c++)
        {
            p[16 + c] = WriteErrors[c];
            if (WriteErrors[c] != 0)
            {
                error |= 1u << c;
            }
        }

        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(12), error);
        if (!OldOutputState)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(48), Warn);
        }

        return p;
    }

    /// <summary>0x97 answer, 19 bytes (firmware ProtoAppPs_State_t).</summary>
    private byte[] PsState()
    {
        var p = new byte[19];
        p[0] = VerifyState;
        p[1] = 0;                                                   // result OK
        p[4] = (byte)(Abnormal == 0 ? 1 : 0);                       // ginh released
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(5), LedChannels >= 32 ? uint.MaxValue : (1u << LedChannels) - 1);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(9), Lost);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(13), Fault);
        p[17] = 0x03;                                               // SMPS configured and present
        p[18] = Abnormal;
        return p;
    }

    /// <summary>0xF3 answer, 56 bytes (firmware ProtoAppSys_DevInfo_t).</summary>
    private byte[] DeviceInfo()
    {
        var p = new byte[ModelLength + SerialLength + 8];
        Encoding.ASCII.GetBytes(ModelName).CopyTo(p, 0);
        Encoding.ASCII.GetBytes(SerialNumber).CopyTo(p, ModelLength);
        int i = ModelLength + SerialLength;
        p[i++] = LedChannels;
        p[i++] = TriggerInputs;
        p[i++] = TriggerOutputs;
        p[i++] = Motors;
        p[i++] = ModeMask;
        p[i++] = 0x07;
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(i), 1023);
        return p;
    }
}
