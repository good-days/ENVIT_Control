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

    public byte[] Version { get; set; } = [0, 9, 14];

    public string FirmwareName { get; set; } = "PSU_MAIN_APP";

    public bool IsBootloader => FirmwareName == "PSU_MAIN_BL";

    /// <summary>False: an application older than v00.09.14.</summary>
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

            default:
                return No(0x01);
        }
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
