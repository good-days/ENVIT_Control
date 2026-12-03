using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Localization;
using ENVIT_Control.Services;

namespace ENVIT_Control.ViewModels;

/// <summary>
/// A tab of the Configuration Window. Every tab the mode shows has its name; a tab that is not built yet cannot
/// be opened (Plan D12, D35).
/// </summary>
public sealed class ConfigurationTabViewModel(ConfigurationTab tab, Func<string> header, object? content) : ObservableObject
{
    public ConfigurationTab Tab { get; } = tab;

    public string Header => header();

    /// <summary>The view model of the tab. Null: not built yet.</summary>
    public object? Content { get; } = content;

    /// <summary>False: the name is shown and the tab cannot be opened (Plan D35).</summary>
    public bool IsAvailable => Content is not null;

    internal void Refresh() => OnPropertyChanged(nameof(Header));
}

/// <summary>
/// Configuration Window (Plan section 7.3, D12, D34, D35; Instruction v00.03.03): the tabs the connection offers
/// (<see cref="SessionFeatures.ConfigurationTabs"/>). The window is used together with the Main Window.
/// </summary>
public sealed partial class ConfigurationViewModel : ObservableObject, IDisposable
{
    private readonly Loc _loc = Loc.Instance;
    private bool _disposed;

    /// <param name="session">The connected device.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="log">Writes a line to the Message Log of the Main Window.</param>
    /// <param name="dialogs">Confirmations of the tabs.</param>
    public ConfigurationViewModel(DeviceSession session, Action<Action> post, Action<MessageLevel, string> log, IConnectionDialogs dialogs)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Features.ConfigurationTabs.Contains(ConfigurationTab.Network))
        {
            Network = new NetworkTabViewModel(session, post, log, dialogs);
            Network.ConnectionEnded += OnConnectionEnded;
        }

        Tabs = [.. session.Features.ConfigurationTabs.Select(tab => new ConfigurationTabViewModel(
            tab, () => _loc[HeaderKey(tab)], tab == ConfigurationTab.Network ? Network : null))];
        _selectedTab = Tabs.FirstOrDefault(t => t.IsAvailable);
        _loc.PropertyChanged += OnLanguageChanged;
    }

    /// <summary>The tabs of the mode, in the order of the screen.</summary>
    public IReadOnlyList<ConfigurationTabViewModel> Tabs { get; }

    /// <summary>Network tab. Null when the connection does not offer it.</summary>
    public NetworkTabViewModel? Network { get; }

    /// <summary>True when at least one tab can be opened: the Configuration button of the Main Window works.</summary>
    public bool HasAvailableTab => Tabs.Any(t => t.IsAvailable);

    [ObservableProperty]
    private ConfigurationTabViewModel? _selectedTab;

    /// <summary>Raised when the window should close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Raised when a tab ended the connection: the device was given new network settings and could not be
    /// reached again. The argument is the link the device should answer at now.</summary>
    public event EventHandler<LinkSettings>? ConnectionEnded;

    /// <summary>The window was opened: the tab in front reads its values when it has none yet.</summary>
    public Task OpenedAsync() => SelectedTab?.Content is NetworkTabViewModel network ? network.LoadAsync() : Task.CompletedTask;

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.PropertyChanged -= OnLanguageChanged;
        if (Network is not null)
        {
            Network.ConnectionEnded -= OnConnectionEnded;
            Network.Dispose();
        }
    }

    private void OnConnectionEnded(object? sender, LinkSettings newLink) => ConnectionEnded?.Invoke(this, newLink);

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Loc.IndexerName)
        {
            return;
        }

        foreach (ConfigurationTabViewModel tab in Tabs)
        {
            tab.Refresh();
        }
    }

    private static string HeaderKey(ConfigurationTab tab) => tab switch
    {
        ConfigurationTab.Network => StringKeys.CfgTabNetwork,
        ConfigurationTab.Calibration => StringKeys.CfgTabCalibration,
        ConfigurationTab.Update => StringKeys.CfgTabUpdate,
        ConfigurationTab.Factory => StringKeys.CfgTabFactory,
        ConfigurationTab.Psu => StringKeys.CfgTabPsu,
        _ => StringKeys.CfgTabSystem,
    };
}
