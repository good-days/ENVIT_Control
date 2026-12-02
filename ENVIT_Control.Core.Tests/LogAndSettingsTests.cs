using System.Net;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Settings;

namespace ENVIT_Control.Core.Tests;

/// <summary>Log buffers and the settings file (Plan D24; Instruction v00.00.04 sections 4, 5).</summary>
public sealed class LogAndSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ENVIT_Control.Tests", Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_folder, "sub", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // ---- logs ----

    [Fact]
    public void LogBuffer_KeepsTheNewestEntries()
    {
        var log = new LogBuffer<int>(3);
        var added = new List<int>();
        log.Added += (_, e) => added.Add(e);

        for (int i = 1; i <= 5; i++)
        {
            log.Add(i);
        }

        Assert.Equal([3, 4, 5], log.Snapshot());
        Assert.Equal(3, log.Count);
        Assert.Equal([1, 2, 3, 4, 5], added);
        log.Clear();
        Assert.Equal(0, log.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogBuffer<int>(0));
    }

    [Fact]
    public void ProtocolLogEntry_ShowsDirectionAndHex()
    {
        var sent = new ProtocolLogEntry(DateTime.UtcNow, DeviceTraceKind.Sent, [0x05, 0x02, 0xF0, 0x00, 0x00, 0x03, 0xF4]);
        var received = new ProtocolLogEntry(DateTime.UtcNow, DeviceTraceKind.Received, [0x06]);
        var dropped = new ProtocolLogEntry(DateTime.UtcNow, DeviceTraceKind.Discarded, []);

        Assert.Equal("TX", sent.Direction);
        Assert.Equal("05 02 F0 00 00 03 F4", sent.HexText);
        Assert.Equal("RX", received.Direction);
        Assert.Equal("06", received.HexText);
        Assert.Equal("--", dropped.Direction);
        Assert.Equal(string.Empty, dropped.HexText);
    }

    // ---- settings ----

    [Fact]
    public void Settings_Remember_MakesTheLinkTheOneToStartWithAndKeepsTheRest()
    {
        var store = new ConnectionSettingsStore(SettingsPath);
        Assert.True(store.Save(new ConnectionSettings { Kind = LinkKind.Udp, SerialPort = "COM3", Address = "192.168.0.100", Port = 1000 }));

        // The program reached the device again at another address and in TCP mode (Instruction v00.03.02).
        Assert.True(store.Remember(new EthernetLink(EthernetProtocol.Tcp, System.Net.IPAddress.Parse("10.0.0.5"), 5000)));

        ConnectionSettings read = store.Load(out SettingsLoadStatus status);
        Assert.Equal(SettingsLoadStatus.Loaded, status);
        Assert.Equal(new ConnectionSettings { Kind = LinkKind.Tcp, SerialPort = "COM3", Address = "10.0.0.5", Port = 5000 }, read);
    }

    [Fact]
    public void Settings_Remember_WithoutAFile_WritesOne()
    {
        var store = new ConnectionSettingsStore(SettingsPath);

        Assert.True(store.Remember(new EthernetLink(EthernetProtocol.Udp, System.Net.IPAddress.Parse("192.168.0.101"), 1001)));

        ConnectionSettings read = store.Load(out SettingsLoadStatus status);
        Assert.Equal(SettingsLoadStatus.Loaded, status);
        Assert.Equal((LinkKind.Udp, "192.168.0.101", 1001, string.Empty), (read.Kind, read.Address, read.Port, read.SerialPort));
    }

    [Fact]
    public void Settings_Defaults()
    {
        ConnectionSettings d = ConnectionSettings.Default;

        Assert.Equal(LinkKind.Serial, d.Kind);
        Assert.Equal(string.Empty, d.SerialPort);
        Assert.Equal("192.168.0.100", d.Address);
        Assert.Equal(1000, d.Port);
    }

    [Fact]
    public void Settings_With_KeepsTheValuesOfTheOtherLinkType()
    {
        ConnectionSettings s = ConnectionSettings.Default
            .With(new EthernetLink(EthernetProtocol.Tcp, IPAddress.Parse("10.0.0.7"), 5000))
            .With(new SerialLink("COM10"));

        Assert.Equal(LinkKind.Serial, s.Kind);
        Assert.Equal("COM10", s.SerialPort);
        Assert.Equal("10.0.0.7", s.Address);
        Assert.Equal(5000, s.Port);
        Assert.Equal(LinkKind.Udp, s.With(new EthernetLink(EthernetProtocol.Udp, IPAddress.Parse("10.0.0.7"), 5000)).Kind);
    }

    [Theory]
    [InlineData("192.168.0.100", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("192.168.0", false)]
    [InlineData("192.168.0.256", false)]
    [InlineData("::1", false)]
    [InlineData("device", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Settings_TryParseAddress_TakesDottedIpv4Only(string? text, bool expected)
    {
        Assert.Equal(expected, ConnectionSettings.TryParseAddress(text, out _));
    }

    [Fact]
    public void Store_WithoutAFile_GivesDefaults()
    {
        var store = new ConnectionSettingsStore(SettingsPath);

        ConnectionSettings settings = store.Load(out SettingsLoadStatus status);

        Assert.Equal(SettingsLoadStatus.Missing, status);
        Assert.Equal(ConnectionSettings.Default, settings);
    }

    [Fact]
    public void Store_SavesAndLoads()
    {
        var store = new ConnectionSettingsStore(SettingsPath);
        var saved = new ConnectionSettings { Kind = LinkKind.Tcp, SerialPort = "COM10", Address = "10.1.2.3", Port = 5000 };

        Assert.True(store.Save(saved));
        ConnectionSettings loaded = store.Load(out SettingsLoadStatus status);

        Assert.Equal(SettingsLoadStatus.Loaded, status);
        Assert.Equal(saved, loaded);
        string text = File.ReadAllText(SettingsPath);
        Assert.Contains("\"version\": 1", text);
        Assert.Contains("\"kind\": \"tcp\"", text);
        Assert.False(File.Exists(SettingsPath + ".tmp"));
        Assert.True(store.Save(saved with { Kind = LinkKind.Udp }));     // replaces the existing file
        Assert.Equal(LinkKind.Udp, store.Load(out _).Kind);
    }

    [Fact]
    public void Store_FileHoldsNoKeyAndNoMode()
    {
        var store = new ConnectionSettingsStore(SettingsPath);
        store.Save(new ConnectionSettings { Kind = LinkKind.Udp, SerialPort = "COM3" });

        string text = File.ReadAllText(SettingsPath).ToLowerInvariant();

        Assert.DoesNotContain("key", text);
        Assert.DoesNotContain("admin", text);
        Assert.DoesNotContain("mode", text);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"version\":1,\"link\":{\"kind\":\"usb\",\"address\":\"192.168.0.100\",\"port\":1000}}")]
    public void Store_DamagedFile_GivesDefaults(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, content);

        ConnectionSettings settings = new ConnectionSettingsStore(SettingsPath).Load(out SettingsLoadStatus status);

        Assert.Equal(SettingsLoadStatus.Invalid, status);
        Assert.Equal(ConnectionSettings.Default, settings);
    }

    [Fact]
    public void Store_ValueOutOfRange_FallsBackAloneAndKeepsTheOthers()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath,
            "{\"version\":1,\"link\":{\"kind\":\"tcp\",\"serialPort\":\"COM7\",\"address\":\"300.1.1.1\",\"port\":70000}}");

        ConnectionSettings settings = new ConnectionSettingsStore(SettingsPath).Load(out SettingsLoadStatus status);

        Assert.Equal(SettingsLoadStatus.Invalid, status);
        Assert.Equal(LinkKind.Tcp, settings.Kind);
        Assert.Equal("COM7", settings.SerialPort);
        Assert.Equal("192.168.0.100", settings.Address);
        Assert.Equal(1000, settings.Port);
    }

    [Fact]
    public void Store_PathThatCannotBeWritten_ReturnsFalse()
    {
        // A file where the folder should be.
        Directory.CreateDirectory(_folder);
        string blocker = Path.Combine(_folder, "blocker");
        File.WriteAllText(blocker, "x");

        Assert.False(new ConnectionSettingsStore(Path.Combine(blocker, "settings.json")).Save(ConnectionSettings.Default));
    }

    [Fact]
    public void Store_DefaultPath_IsInTheLocalApplicationDataFolder()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.Equal(Path.Combine(local, "ENVIT_Control", "settings.json"), ConnectionSettingsStore.DefaultPath);
    }
}
