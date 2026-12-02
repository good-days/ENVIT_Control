using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.ViewModels;
using ENVIT_Control.Views;

namespace ENVIT_Control.Tests;

/// <summary>
/// One WPF application for the view tests: its own STA thread with the theme dictionaries. A process can hold
/// only one <see cref="Application"/>, so every view test goes through this object.
/// </summary>
public sealed class WpfHost : IDisposable
{
    private readonly Thread _thread;
    private readonly Dispatcher _dispatcher;

    public WpfHost()
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        _thread = new Thread(() =>
        {
            // A plain application with the dictionaries App.xaml merges. The App class itself would open the
            // Connection Window with the real serial ports and settings file.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (string dictionary in new[] { "Themes/Colors.xaml", "Themes/Controls.xaml" })
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"/ENVIT_Control;component/{dictionary}", UriKind.Relative),
                });
            }

            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WPF view tests",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        _dispatcher = dispatcher!;
    }

    /// <summary>Folder the pictures of the windows are written to, for a look by eye.</summary>
    public static string ShotFolder { get; } = Path.Combine(AppContext.BaseDirectory, "ViewShots");

    public void Run(Action action) => _dispatcher.Invoke(action);

    /// <summary>Shows the window off screen, lets the bindings settle, runs the checks, saves a picture and closes.</summary>
    public void Show(Func<Window> create, Action<Window> check, string shotName)
    {
        Run(() =>
        {
            Window window = create();
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                Settle();
                check(window);
                Settle();
                Save(window, shotName);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Runs what the dispatcher has queued: bindings, layout, rendering.</summary>
    public static void Settle() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Save(Window window, string name)
    {
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(ShotFolder);
        using FileStream file = File.Create(Path.Combine(ShotFolder, name + ".png"));
        encoder.Save(file);
    }

    public void Dispose()
    {
        _dispatcher.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(5));
    }
}

/// <summary>
/// The windows themselves (Instruction v00.00.06 section 6): the XAML loads with the resources of the program, and
/// the areas are enabled, dimmed or hidden as the session says.
/// </summary>
[Collection(ScreenCollection.Name)]
public sealed class ViewTests : IClassFixture<WpfHost>, IDisposable
{
    private readonly WpfHost _host;
    private readonly FakeDialogs _dialogs = new();
    private readonly TempSettings _temp = new();
    private readonly List<IDisposable> _cleanup = [];

    public ViewTests(WpfHost host)
    {
        _host = host;
    }

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
        {
            item.Dispose();
        }

        _temp.Dispose();
        _host.Run(() => Loc.Instance.SetLanguage(Loc.English));
    }

    private MainViewModel Session(SimulatedDevice device, AccessMode mode)
    {
        byte[]? key = mode == AccessMode.Admin ? device.MasterKey : null;
        DeviceSession session = new SessionConnector(new FakeConnector(device)).Connect(new SerialLink("COM10"), mode, key).Session!;
        var viewModel = new MainViewModel(session, _dialogs, action => action());
        _cleanup.Add(viewModel);
        _cleanup.Add(session);
        return viewModel;
    }

    [Fact]
    public void ConnectionWindow_Loads()
    {
        var connector = new FakeConnector(SimulatedDevice.Provisioned());
        var viewModel = new ConnectionViewModel(connector, new SessionConnector(connector), _temp.Store, _dialogs);

        _host.Show(
            () => new ConnectionWindow(viewModel),
            window =>
            {
                var view = (ConnectionWindow)window;
                Assert.Equal("Ready", view.StatusLine.Text);
                Assert.Equal(2, view.PortBox.Items.Count);
                Assert.Equal("COM3", view.PortBox.SelectedItem);
                Assert.True(view.AdminIcon.ActualHeight > 0);
                Assert.Equal(TimeSpan.FromSeconds(3), ConnectionWindow.AdminHoldTime);
            },
            "ConnectionWindow");
    }

    [Fact]
    public void AdminKeyDialog_Loads()
    {
        _host.Show(
            () => new AdminKeyDialog(),
            window =>
            {
                var view = (AdminKeyDialog)window;
                Assert.Equal("Admin Mode", view.Title);
                Assert.Equal(32, view.KeyBox.MaxLength);
                Assert.Null(view.Key);
            },
            "AdminKeyDialog");
    }

    [Fact]
    public void MainWindow_UserMode_DimsWhatTheDeviceDoesNotHave()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.Equal("EVSRC-SIM4 (v00.09.15)", view.DeviceTitleText.Text);
                Assert.Equal("LED Control (Continuous)", view.LedHeaderText.Text);

                // Firmware v00.09.15: no trigger input, Continuous only (Plan section 7.2, D23).
                Assert.False(view.TriggerInputArea.IsEnabled);
                Assert.True(view.TriggerOutputArea.IsEnabled);
                Assert.True(view.ContinuousArea.IsEnabled);
                Assert.False(view.StrobeArea.IsEnabled);
                Assert.False(view.SequentialArea.IsEnabled);

                // Continuous: a row for all channels and one row per LED channel (Plan D9, D27).
                Assert.Equal(4, view.ContinuousChannels.Items.Count);
                Assert.NotNull(view.ContinuousAll.Content);
                Assert.True(view.ContinuousAll.ActualHeight > 40);

                // The dimmed areas keep their place.
                Assert.True(view.TriggerInputArea.ActualWidth > 100);
                Assert.Equal(view.TriggerInputArea.ActualWidth, view.TriggerOutputArea.ActualWidth, 1.0);
                Assert.Equal(2.0, view.StrobeArea.ActualWidth / view.ContinuousArea.ActualWidth, 0.05);
                Assert.Equal(view.StrobeArea.ActualWidth, view.SequentialArea.ActualWidth, 1.0);

                // Admin parts are not shown (Plan section 6.1).
                Assert.NotEqual(Visibility.Visible, view.InternalTriggerText.Visibility);
                Assert.NotEqual(Visibility.Visible, ((TabItem)view.LogTabs.Items[1]).Visibility);
                Assert.NotEqual(Visibility.Visible, view.LogTabs.Visibility);
            },
            "MainWindow_User");
    }

    [Fact]
    public void MainWindow_AdminMode_ShowsTheAdminPartsAndTheLog()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.Equal(Visibility.Visible, view.InternalTriggerText.Visibility);
                Assert.Equal(Visibility.Visible, ((TabItem)view.LogTabs.Items[1]).Visibility);

                // Opening the log extends the window by the height of the log.
                double before = view.Height;
                viewModel.ToggleLogCommand.Execute(null);
                WpfHost.Settle();
                Assert.Equal(Visibility.Visible, view.LogTabs.Visibility);
                Assert.Equal(before + view.LogTabs.Height, view.Height, 0.5);
                Assert.Equal(4, view.MessageList.Items.Count);
                Assert.Equal(16, view.ProtocolList.Items.Count);

                view.LogTabs.SelectedIndex = 1;
            },
            "MainWindow_Admin_Log");
    }

    [Fact]
    public void MainWindow_FullDevice_EnablesEveryArea()
    {
        var device = SimulatedDevice.Provisioned();
        device.Info = SimulatedDevice.DefaultInfo with { ModelName = "EVSRC-FULL", LedChannels = 8, TriggerInputs = 4, ModeMask = 0x07 };
        MainViewModel viewModel = Session(device, AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.True(view.TriggerInputArea.IsEnabled);
                Assert.True(view.TriggerOutputArea.IsEnabled);
                Assert.True(view.ContinuousArea.IsEnabled);
                Assert.True(view.StrobeArea.IsEnabled);
                Assert.True(view.SequentialArea.IsEnabled);
            },
            "MainWindow_FullDevice");
    }

    [Fact]
    public void MainWindow_Bootloader_ShowsTheBannerAndNoControl()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Bootloader(), AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.Equal("Bootloader (v00.03.06)", view.DeviceTitleText.Text);
                Assert.False(view.TriggerOutputArea.IsEnabled);
                Assert.False(view.ContinuousArea.IsEnabled);
                Assert.NotEqual(Visibility.Visible, view.InternalTriggerText.Visibility);
            },
            "MainWindow_Bootloader");
    }

    [Fact]
    public void MainWindow_Korean_ChangesTheTextsInPlace()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                viewModel.IsKorean = true;
                WpfHost.Settle();
                Assert.Equal("지원하지 않음", viewModel.UnavailableText);
                Assert.Equal("LED Control (Continuous)", ((MainWindow)window).LedHeaderText.Text);
            },
            "MainWindow_Admin_Korean");
    }

    [Fact]
    public void MainWindow_Continuous_ShowsTheStateOfTheChannels()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(0, 800);
        device.Preset(1, 250);
        device.OutputsRequested = 0b0011;
        device.SwitchesOffDarkChannels = true;
        MainViewModel viewModel = Session(device, AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                var rows = Enumerable.Range(0, view.ContinuousChannels.Items.Count)
                    .Select(i => (FrameworkElement)view.ContinuousChannels.ItemContainerGenerator.ContainerFromIndex(i))
                    .ToList();
                Assert.Equal(4, rows.Count);

                Slider slider = Descendants<Slider>(rows[0]).Single();
                Assert.Equal(800, slider.Value);
                Assert.Equal(1023, slider.Maximum);
                Assert.Equal("800", Descendants<TextBox>(rows[0]).Single().Text);

                // Moving the slider on the screen reaches the view model.
                slider.Value = 400;
                Assert.Equal(400, viewModel.Continuous!.Channels[0].Brightness);
            },
            "MainWindow_Continuous");
    }

    [Fact]
    public void MainWindow_Continuous_MarksTheChannelsThatAreNotNormal()
    {
        var device = SimulatedDevice.Provisioned();
        device.Preset(0, 600);
        device.OutputsRequested = 0b0001;
        device.LostChannels = 0b0010;           // CH 2: error
        device.WarningChannels = 0b0100;        // CH 3: warning
        MainViewModel viewModel = Session(device, AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                string?[] marks = [.. Enumerable.Range(0, 4).Select(i =>
                {
                    var row = (FrameworkElement)view.ContinuousChannels.ItemContainerGenerator.ContainerFromIndex(i);
                    return Descendants<Border>(row).SingleOrDefault(b => b.IsVisible && b.ToolTip is string { Length: > 0 })?.ToolTip as string;
                })];

                // The mark is shown in User Mode too; it is a display only (Plan D11).
                Assert.Null(marks[0]);
                Assert.Equal("the PSU module does not answer", marks[1]);
                Assert.StartsWith("the PSU module reports a warning", marks[2]);
                Assert.Null(marks[3]);
                viewModel.ToggleLogCommand.Execute(null);
            },
            "MainWindow_ChannelMarks");
    }

    [Fact]
    public void MainWindow_WhileSaving_CoversTheAreas()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.NotEqual(Visibility.Visible, view.SavingOverlay.Visibility);
                Assert.True(viewModel.DataSaveCommand.CanExecute(null));

                viewModel.IsSaving = true;
                WpfHost.Settle();

                Assert.Equal(Visibility.Visible, view.SavingOverlay.Visibility);
                Assert.True(view.SavingOverlay.ActualWidth >= view.ContinuousArea.ActualWidth);
                Assert.True(view.ContinuousArea.IsEnabled);     // covered, not shown as "not supported"
            },
            "MainWindow_Saving");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (T deeper in Descendants<T>(child))
            {
                yield return deeper;
            }
        }
    }

    [Fact]
    public void MainWindow_ClosesWhenTheViewModelAsks()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.User);
        bool closed = false;

        _host.Run(() =>
        {
            var window = new MainWindow(viewModel) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false };
            window.Closed += (_, _) => closed = true;
            window.Show();
            viewModel.DisconnectCommand.Execute(null);
            WpfHost.Settle();
        });

        Assert.True(closed);
    }
}
