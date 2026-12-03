using System.Windows;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Settings;
using ENVIT_Control.Localization;
using ENVIT_Control.Services;
using ENVIT_Control.Transport;
using ENVIT_Control.ViewModels;
using ENVIT_Control.Views;

namespace ENVIT_Control;

/// <summary>
/// Start-up and the flow between the two windows (Instruction v00.00.05 section 5): the Connection Window first; a
/// connection opens the Main Window; when the Main Window closes, the connection ends and the Connection Window
/// comes back. Closing the Connection Window ends the program.
/// </summary>
public partial class App : Application
{
    private readonly ProtocolDeviceConnector _links = new();
    private readonly ConnectionSettingsStore _settings = new(ConnectionSettingsStore.DefaultPath);
    private readonly ConnectionDialogs _dialogs = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        TextDragDrop.Disable();         // every text box of the program (Plan D39)
        ShowConnectionWindow();
    }

    private void ShowConnectionWindow()
    {
        // Always English here: the language switch belongs to an Admin Mode connection (Plan D17).
        Loc.Instance.SetLanguage(Loc.English);

        var viewModel = new ConnectionViewModel(_links, new SessionConnector(_links), _settings, _dialogs);
        var window = new ConnectionWindow(viewModel);
        bool connected = false;
        viewModel.Connected += (_, session) =>
        {
            connected = true;
            ShowMainWindow(session);
            window.Close();
        };
        window.Closed += (_, _) =>
        {
            if (!connected)
            {
                Shutdown();
            }
        };
        MainWindow = window;
        window.Show();
    }

    private void ShowMainWindow(DeviceSession session)
    {
        // Events of the session come from the worker thread: the view model gets a way to the UI thread.
        var viewModel = new MainViewModel(session, _dialogs, action => Dispatcher.BeginInvoke(action));
        var window = new MainWindow(viewModel);

        // The Connection Window starts with the link that works now (Plan D24). Worker thread; a file that cannot
        // be written does not stop the program.
        EventHandler remember = (_, _) => _settings.Remember(session.Link);
        session.LinkChanged += remember;
        window.Closed += async (_, _) =>
        {
            session.LinkChanged -= remember;
            if (viewModel.NextLink is { } next)
            {
                _settings.Remember(next);       // the device has new settings and did not answer: start there
            }

            viewModel.Dispose();
            try
            {
                // Admin Mode: the administrator area is locked before the link closes (Plan section 6.2).
                await session.CloseAsync();
            }
            finally
            {
                ShowConnectionWindow();
            }
        };
        MainWindow = window;
        window.Show();
        viewModel.Start();
    }
}
