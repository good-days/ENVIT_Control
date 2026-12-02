using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using ENVIT_Control.Core.Link;

namespace ENVIT_Control.Core.Settings;

public enum LinkKind
{
    Serial,
    Udp,
    Tcp,
}

/// <summary>
/// What the Connection Window was set to at the last connection (Plan D24). No key and no mode. The values of the
/// link type that was not used are kept too, so both parts of the window come back as they were.
/// </summary>
public sealed record ConnectionSettings
{
    public LinkKind Kind { get; init; } = LinkKind.Serial;

    /// <summary>Serial port name, empty when none was chosen.</summary>
    public string SerialPort { get; init; } = string.Empty;

    /// <summary>IPv4 address as text.</summary>
    public string Address { get; init; } = EthernetLink.DefaultAddress.ToString();

    public int Port { get; init; } = EthernetLink.DefaultPort;

    public static ConnectionSettings Default { get; } = new();

    /// <summary>The settings with <paramref name="link"/> as the link in use.</summary>
    public ConnectionSettings With(LinkSettings link) => link switch
    {
        SerialLink serial => this with { Kind = LinkKind.Serial, SerialPort = serial.PortName },
        EthernetLink ethernet => this with
        {
            Kind = ethernet.Protocol == EthernetProtocol.Udp ? LinkKind.Udp : LinkKind.Tcp,
            Address = ethernet.Address.ToString(),
            Port = ethernet.Port,
        },
        _ => throw new ArgumentException($"Unknown link type {link.GetType().Name}.", nameof(link)),
    };

    /// <summary>True when the address is a dotted IPv4 address.</summary>
    public static bool TryParseAddress(string? text, out IPAddress address)
    {
        address = IPAddress.None;
        if (string.IsNullOrWhiteSpace(text) || text.Split('.').Length != 4
            || !IPAddress.TryParse(text, out IPAddress? parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        address = parsed;
        return true;
    }
}

public enum SettingsLoadStatus
{
    /// <summary>The file was read.</summary>
    Loaded,

    /// <summary>There is no file yet: defaults.</summary>
    Missing,

    /// <summary>The file could not be read or is not valid: defaults. Values that were valid are kept.</summary>
    Invalid,
}

/// <summary>
/// The settings file (Plan D24, Instruction v00.00.04 section 5). A missing or damaged file never stops the
/// program: it starts with defaults. Format: {"version":1,"link":{"kind":"udp","serialPort":"COM10",
/// "address":"192.168.0.100","port":1000}}.
/// </summary>
public sealed class ConnectionSettingsStore(string path)
{
    public const int FormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));

    /// <summary>%LOCALAPPDATA%\ENVIT_Control\settings.json.</summary>
    public static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ENVIT_Control", "settings.json");

    public ConnectionSettings Load(out SettingsLoadStatus status)
    {
        if (!File.Exists(Path))
        {
            status = SettingsLoadStatus.Missing;
            return ConnectionSettings.Default;
        }

        FileModel? file;
        try
        {
            file = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(Path), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            status = SettingsLoadStatus.Invalid;
            return ConnectionSettings.Default;
        }

        LinkModel? link = file?.Link;
        if (link is null)
        {
            status = SettingsLoadStatus.Invalid;
            return ConnectionSettings.Default;
        }

        // A value that is out of range falls back to its default; the others are kept.
        bool valid = true;
        ConnectionSettings settings = ConnectionSettings.Default;
        if (link.Kind is { } kind && Enum.IsDefined(kind))
        {
            settings = settings with { Kind = kind };
        }
        else
        {
            valid = false;
        }

        if (link.SerialPort is { } port && port.Length <= 32 && port.All(c => c is > ' ' and <= '~'))
        {
            settings = settings with { SerialPort = port };
        }
        else if (link.SerialPort is not null)
        {
            valid = false;
        }

        if (ConnectionSettings.TryParseAddress(link.Address, out IPAddress address))
        {
            settings = settings with { Address = address.ToString() };
        }
        else
        {
            valid = false;
        }

        if (link.Port is >= 1 and <= 65535)
        {
            settings = settings with { Port = link.Port.Value };
        }
        else
        {
            valid = false;
        }

        status = valid ? SettingsLoadStatus.Loaded : SettingsLoadStatus.Invalid;
        return settings;
    }

    /// <summary>
    /// Makes <paramref name="link"/> the link the Connection Window starts with: the program reached the device
    /// there after changed network settings (Plan D24, section 7.3). The other values of the file stay. Returns
    /// false when the file could not be written.
    /// </summary>
    public bool Remember(LinkSettings link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return Save(Load(out _).With(link));
    }

    /// <summary>Writes the file. Returns false when it could not be written; the program goes on without it.</summary>
    public bool Save(ConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var file = new FileModel
        {
            Version = FormatVersion,
            Link = new LinkModel { Kind = settings.Kind, SerialPort = settings.SerialPort, Address = settings.Address, Port = settings.Port },
        };
        string temp = Path + ".tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
            File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
            File.Move(temp, Path, overwrite: true);     // the old file stays whole until the new one is complete
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed class FileModel
    {
        public int Version { get; set; }

        public LinkModel? Link { get; set; }
    }

    private sealed class LinkModel
    {
        public LinkKind? Kind { get; set; }

        public string? SerialPort { get; set; }

        public string? Address { get; set; }

        public int? Port { get; set; }
    }
}
