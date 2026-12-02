using System.Globalization;
using System.Text;
using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Logging;

/// <summary>
/// The newest entries of a log, up to a fixed number (Instruction v00.00.04 section 4). Safe to use from any
/// thread. <see cref="Added"/> is raised on the thread that added the entry.
/// </summary>
public sealed class LogBuffer<T>(int capacity)
{
    private readonly object _gate = new();
    private readonly Queue<T> _entries = new();

    /// <summary>Largest number of entries kept. The oldest entry is dropped first.</summary>
    public int Capacity { get; } = capacity >= 1 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public event EventHandler<T>? Added;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public void Add(T entry)
    {
        lock (_gate)
        {
            if (_entries.Count == Capacity)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
        }

        Added?.Invoke(this, entry);
    }

    /// <summary>A copy of the entries, oldest first.</summary>
    public IReadOnlyList<T> Snapshot()
    {
        lock (_gate)
        {
            return [.. _entries];
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }
}

public enum MessageLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>A line of the Message Log. The text is in the language of the screen at the time it was written.</summary>
public sealed record MessageLogEntry(DateTime Time, MessageLevel Level, string Text);

/// <summary>A line of the Protocol Log: bytes as the protocol DLL reported them, an unlock key already masked.</summary>
public sealed record ProtocolLogEntry(DateTime Time, DeviceTraceKind Kind, byte[] Data)
{
    /// <summary>"TX", "RX" or "--" for dropped bytes.</summary>
    public string Direction => Kind switch
    {
        DeviceTraceKind.Sent => "TX",
        DeviceTraceKind.Received => "RX",
        _ => "--",
    };

    /// <summary>The bytes as upper case hex separated by spaces, for example "05 02 F0".</summary>
    public string HexText
    {
        get
        {
            var text = new StringBuilder(Data.Length * 3);
            foreach (byte b in Data)
            {
                if (text.Length > 0)
                {
                    text.Append(' ');
                }

                text.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }
    }
}
