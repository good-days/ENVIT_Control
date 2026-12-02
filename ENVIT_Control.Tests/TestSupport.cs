using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Settings;
using ENVIT_Control.Services;

namespace ENVIT_Control.Tests;

/// <summary>
/// Tests that read screen strings share <see cref="Localization.Loc"/>, which is one object for the program. They
/// run one after another in this collection so a language switch of one test does not reach another.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ScreenCollection
{
    public const string Name = "Screen";
}

/// <summary>A connector that hands out a prepared device, or fails to open.</summary>
internal sealed class FakeConnector(Func<LinkSettings, IControlDevice> open) : IDeviceConnector
{
    public FakeConnector(IControlDevice device)
        : this(_ => device)
    {
    }

    public List<LinkSettings> Opened { get; } = [];

    public List<string> PortNames { get; } = ["COM3", "COM10"];

    public IReadOnlyList<string> GetSerialPortNames() => [.. PortNames];

    public IControlDevice Open(LinkSettings link)
    {
        Opened.Add(link);
        return open(link);
    }
}

/// <summary>Dialogs that answer without a window.</summary>
internal sealed class FakeDialogs : IConnectionDialogs
{
    /// <summary>What the key dialog returns: null is Cancel.</summary>
    public string? KeyText { get; set; }

    public int KeyAsked { get; private set; }

    public List<(string Title, string Message)> Notices { get; } = [];

    public string? AskAdminKey()
    {
        KeyAsked++;
        return KeyText;
    }

    public void ShowNotice(string title, string message) => Notices.Add((title, message));

    /// <summary>What a confirmation answers.</summary>
    public bool ConfirmAnswer { get; set; } = true;

    public List<(string Title, string Message)> Confirmations { get; } = [];

    public bool Confirm(string title, string message)
    {
        Confirmations.Add((title, message));
        return ConfirmAnswer;
    }
}

/// <summary>A settings file in a folder of its own, removed afterwards.</summary>
internal sealed class TempSettings : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ENVIT_Control.Tests", Guid.NewGuid().ToString("N"));

    public TempSettings()
    {
        Store = new ConnectionSettingsStore(Path.Combine(_folder, "settings.json"));
    }

    public ConnectionSettingsStore Store { get; }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
