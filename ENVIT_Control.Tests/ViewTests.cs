using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Link;
using ENVIT_Control.Core.Logging;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;
using ENVIT_Control.Localization;
using ENVIT_Control.Services;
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
            TextDragDrop.Disable();         // as App.OnStartup does (Plan D39)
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

    /// <summary>Queues an action for the UI thread, as the program does with the events of a session.</summary>
    public void Post(Action action) => _dispatcher.BeginInvoke(action);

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
                Assert.All(TextInputs(window), box => Assert.False(box.AllowDrop));     // Plan D39, every window
                Save(window, shotName);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>The text boxes and password boxes the window holds.</summary>
    public static List<UIElement> TextInputs(DependencyObject root)
    {
        var found = new List<UIElement>();
        Walk(root);
        return found;

        void Walk(DependencyObject node)
        {
            if (node is TextBoxBase or PasswordBox)
            {
                found.Add((UIElement)node);
            }

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                Walk(VisualTreeHelper.GetChild(node, i));
            }
        }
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

    /// <param name="onUiThread">True for a test that lets the device answer while the window is shown: the events
    /// of the session reach the view model on the UI thread, as in the program.</param>
    private MainViewModel Session(SimulatedDevice device, AccessMode mode, bool onUiThread = false)
    {
        byte[]? key = mode == AccessMode.Admin ? device.MasterKey : null;
        DeviceSession session = new SessionConnector(new FakeConnector(device)).Connect(new SerialLink("COM10"), mode, key).Session!;
        var viewModel = new MainViewModel(session, _dialogs, onUiThread ? _host.Post : action => action());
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

                // The four boxes of the address and the port: no text is dropped into them (Plan D39).
                List<UIElement> boxes = WpfHost.TextInputs(view);
                Assert.Equal(5, boxes.Count);
                Assert.All(boxes, box => Assert.False(box.AllowDrop));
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
                Assert.Same(view.KeyBox, Assert.Single(WpfHost.TextInputs(view)));
                Assert.False(view.KeyBox.AllowDrop);
            },
            "AdminKeyDialog");
    }

    [Fact]
    public void TextBox_TextIsNotDraggedOrDropped_AndCopyStays()
    {
        TextBox box = null!;
        TextBox other = null!;
        _host.Show(
            () =>
            {
                box = new TextBox { Text = "192168", Width = 120 };
                other = new TextBox { Text = "777", Width = 120 };
                var panel = new StackPanel();
                panel.Children.Add(box);
                panel.Children.Add(other);
                return new Window { Width = 200, Height = 120, Content = panel };
            },
            _ =>
            {
                // The default style of WPF lets a text box take dropped text: the value on the box turns it off.
                Assert.False(box.AllowDrop);
                Assert.Equal(BaseValueSource.Local, DependencyPropertyHelper.GetValueSource(box, UIElement.AllowDropProperty).BaseValueSource);

                // Copy by key or menu asks for the data in the same way and is not refused.
                box.SelectAll();
                var copy = new DataObjectCopyingEventArgs(new DataObject(), isDragDrop: false);
                box.RaiseEvent(copy);
                Assert.False(copy.CommandCancelled);
                Assert.Equal(6, box.SelectionLength);

                // A drag is refused. The caret goes to where the button went down: before the character under
                // the left half ...
                Rect left = box.GetRectFromCharacterIndex(3);
                Rect right = box.GetRectFromCharacterIndex(3, trailingEdge: true);
                Assert.True(right.X - left.X > 4);
                double y = left.Y + (left.Height / 2);
                TextDragDrop.RememberPress(box, new Point(left.X + 1, y));
                var drag = new DataObjectCopyingEventArgs(new DataObject(), isDragDrop: true);
                box.RaiseEvent(drag);
                Assert.True(drag.CommandCancelled);
                Assert.Equal("192168", box.Text);
                Assert.Equal((3, 0), (box.SelectionStart, box.SelectionLength));

                // ... and after it under the right half.
                box.SelectAll();
                TextDragDrop.RememberPress(box, new Point(right.X - 1, y));
                drag = new DataObjectCopyingEventArgs(new DataObject(), isDragDrop: true);
                box.RaiseEvent(drag);
                Assert.True(drag.CommandCancelled);
                Assert.Equal((4, 0), (box.SelectionStart, box.SelectionLength));

                // The button went down on another box: the drag is refused and the selection is left alone.
                box.SelectAll();
                TextDragDrop.RememberPress(other, new Point(2, 2));
                drag = new DataObjectCopyingEventArgs(new DataObject(), isDragDrop: true);
                box.RaiseEvent(drag);
                Assert.True(drag.CommandCancelled);
                Assert.Equal((0, 6), (box.SelectionStart, box.SelectionLength));
                Assert.Equal("777", other.Text);
            },
            "TextBox_NoDragDrop");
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

                // The internal trigger is shown in User Mode too (Plan D10 as changed 2026-12-02).
                Assert.Equal(Visibility.Visible, view.InternalTriggerPanel.Visibility);

                // Admin parts are not shown (Plan section 6.1).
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
                Assert.Equal(Visibility.Visible, view.InternalTriggerPanel.Visibility);
                Assert.Equal(Visibility.Visible, ((TabItem)view.LogTabs.Items[1]).Visibility);

                // Opening the log extends the window by the height of the log.
                double before = view.Height;
                viewModel.ToggleLogCommand.Execute(null);
                WpfHost.Settle();
                Assert.Equal(Visibility.Visible, view.LogTabs.Visibility);
                Assert.Equal(before + view.LogTabs.Height, view.Height, 0.5);
                Assert.Equal(4, view.MessageList.Items.Count);
                Assert.Equal(26, view.ProtocolList.Items.Count);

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
                Assert.NotEqual(Visibility.Visible, view.InternalTriggerPanel.Visibility);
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

    // ---- Configuration Window and its Network tab (Plan section 7.3, D34 to D36; Instruction v00.03.03) ----

    [Theory]
    [InlineData(AccessMode.User, 1)]
    [InlineData(AccessMode.Admin, 6)]
    public void ConfigurationWindow_ShowsTheTabsOfTheModeAndTheNetworkSettings(AccessMode mode, int tabs)
    {
        var device = SimulatedDevice.Provisioned();
        device.NetworkInRam = new NetworkSettings(
            EthernetProtocol.Tcp, 2000, System.Net.IPAddress.Parse("192.168.0.100"), System.Net.IPAddress.Parse("255.255.255.0"),
            System.Net.IPAddress.Any);                                  // set before and not applied: TCP, port 2000
        MainViewModel viewModel = Session(device, mode, onUiThread: true);

        _host.Show(
            () => new ConfigurationWindow(viewModel.Configuration!),
            window =>
            {
                var view = (ConfigurationWindow)window;
                Assert.Equal("Configuration", view.Title);
                for (int i = 0; i < 500 && viewModel.Configuration!.Network!.IsBusy; i++)
                {
                    WpfHost.Settle();
                    Thread.Sleep(10);
                }

                WpfHost.Settle();
                Assert.True(viewModel.Configuration!.Network!.IsLoaded);

                // Every tab of the mode has its name; only the ones that are built can be opened (Plan D35).
                List<TabItem> items = [.. Enumerable.Range(0, view.Tabs.Items.Count)
                    .Select(i => (TabItem)view.Tabs.ItemContainerGenerator.ContainerFromIndex(i))];
                Assert.Equal(tabs, items.Count);
                Assert.True(items[0].IsEnabled);
                Assert.True(items[0].IsSelected);
                Assert.All(items.Skip(1), item => Assert.False(item.IsEnabled));
                Assert.Equal("Network", Descendants<TextBlock>(items[0]).First().Text);

                // The fields of the Network tab with the settings in the RAM of the device.
                // Every address has four boxes, as in the Connection Window (Plan D37); the port has one.
                List<TextBox> boxes = [.. Descendants<TextBox>(view.Tabs)];
                Assert.Equal(
                    ["192", "168", "0", "100", "255", "255", "255", "0", "0", "0", "0", "0", "2000"],
                    boxes.Select(b => b.Text));
                Assert.All(boxes.Take(12), b => Assert.Equal(3, b.MaxLength));
                for (int row = 0; row < 3; row++)
                {
                    List<TextBox> line = [.. boxes.Skip(row * 4).Take(4)];
                    Assert.Single(line.Select(b => Math.Round(b.TranslatePoint(new Point(0, 0), view).Y)).Distinct());
                    Assert.Equal(line.Select(b => Left(b, view)).Order(), line.Select(b => Left(b, view)));
                    Assert.All(line, b => Assert.Equal(Left(boxes[line.IndexOf(b)], view), Left(b, view), 0.5));    // the rows line up
                    Assert.All(line, b => Assert.True(b.ActualWidth >= 40, $"A box is {b.ActualWidth} wide."));
                }

                Assert.Equal("TCP", ((dynamic)Descendants<ComboBox>(view.Tabs).Single().SelectedItem).Label as string);
                List<string> texts = [.. Descendants<TextBlock>(view.Tabs).Where(t => t.IsVisible).Select(t => t.Text)];
                Assert.Contains("02-00-00-51-4D-01 (from the device ID)", texts);
                Assert.Contains("These settings are not in use yet. The device uses them after Apply or Save.", texts);

                // What the device uses now and the state of the cable: Admin Mode only (Plan D38).
                const string inUse = "In use now: UDP 192.168.0.100:1000, subnet mask 255.255.255.0, gateway none";
                if (mode == AccessMode.Admin)
                {
                    Assert.Contains(inUse, texts);
                    Assert.Contains("Ethernet cable: connected", texts);
                }
                else
                {
                    Assert.DoesNotContain(inUse, texts);
                    Assert.DoesNotContain("Ethernet cable: connected", texts);
                }

                Assert.All(boxes, b => Assert.Equal(EditState.Same, b.Tag));

                // Typing marks the box; an address the device would reject shows at once on its four boxes.
                // Nothing is sent.
                int calls = device.Calls.Count;
                boxes[3].Text = "101";              // 192.168.0.101
                boxes[5].Text = "0";                // 255.0.255.0
                WpfHost.Settle();
                Assert.Equal(
                    [
                        EditState.Same, EditState.Same, EditState.Same, EditState.Edited,
                        EditState.Invalid, EditState.Invalid, EditState.Invalid, EditState.Invalid,
                        EditState.Same, EditState.Same, EditState.Same, EditState.Same,
                        EditState.Same,
                    ],
                    boxes.Select(b => b.Tag));
                Assert.Same(view.FindResource("Brush.Edited"), boxes[3].Background);
                Assert.NotSame(view.FindResource("Brush.Edited"), boxes[2].Background);
                Assert.All(boxes.Skip(4).Take(4), b => Assert.Same(view.FindResource("Brush.Danger"), b.BorderBrush));
                List<Button> buttons = [.. Descendants<Button>(view.Tabs).Where(b => b.IsVisible)];
                Assert.Equal(["Apply", "Save", "Read", "Revert", "Close"], buttons.Select(b => b.Content as string));     // Plan D36
                Assert.Equal([false, false, true, true, true], buttons.Select(b => b.IsEnabled));       // a field is not valid
                boxes[6].Text = "0";                // 255.0.0.0
                WpfHost.Settle();
                Assert.Equal([EditState.Same, EditState.Edited, EditState.Edited, EditState.Same], boxes.Skip(4).Take(4).Select(b => b.Tag));
                Assert.All(buttons, b => Assert.True(b.IsEnabled));
                Assert.Equal(calls, device.Calls.Count);

                // While an apply or a save runs the tab is covered.
                Assert.NotEqual(Visibility.Visible, Descendants<Border>(view.Tabs).Single(b => b.Name == "WorkingCover").Visibility);
            },
            "ConfigurationWindow_" + mode);
    }

    [Fact]
    public void MainWindow_ConfigurationButton_OpensOneWindowThatClosesWithIt()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.User, onUiThread: true);
        ConfigurationWindow? first = null;
        bool closedWithMain = false;

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.Null(view.ConfigurationWindow);

                viewModel.OpenConfigurationCommand.Execute(null);
                WpfHost.Settle();
                first = view.ConfigurationWindow;
                Assert.NotNull(first);
                Assert.Same(view, first.Owner);         // in front of the Main Window, used together with it (Plan D34)
                Assert.True(first.IsVisible);
                Assert.True(view.IsEnabled);
                first.Closed += (_, _) => closedWithMain = true;

                // Asked again: the same window.
                viewModel.OpenConfigurationCommand.Execute(null);
                WpfHost.Settle();
                Assert.Same(first, view.ConfigurationWindow);

                // The Close button of the tab closes it; the next request opens a new one.
                viewModel.Configuration!.CloseCommand.Execute(null);
                WpfHost.Settle();
                Assert.Null(view.ConfigurationWindow);
                closedWithMain = false;
                viewModel.OpenConfigurationCommand.Execute(null);
                WpfHost.Settle();
                Assert.NotSame(first, view.ConfigurationWindow);
                view.ConfigurationWindow!.Closed += (_, _) => closedWithMain = true;
            },
            "MainWindow_WithConfiguration");

        Assert.True(closedWithMain);        // an owned window goes with its owner
    }

    // ---- internal trigger of the Trigger header (Plan D10, Instruction v00.02.04) ----

    [Theory]
    [InlineData(AccessMode.User)]
    [InlineData(AccessMode.Admin)]
    public void MainWindow_InternalTrigger_IsSetWithApplyInBothModes(AccessMode mode)
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 70_000;
        MainViewModel viewModel = Session(device, mode, onUiThread: true);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.Equal(Visibility.Visible, view.InternalTriggerPanel.Visibility);
                Assert.Equal("Internal Trigger", view.InternalTriggerText.Text);
                Assert.Equal("70000", view.InternalTriggerBox.Text);
                Assert.Equal("actual 69991.251 Hz", view.InternalTriggerActualText.Text);
                Assert.False(view.InternalTriggerApply.IsEnabled);

                // Typing marks the box and enables Apply; nothing is sent.
                int calls = device.Calls.Count;
                view.InternalTriggerBox.Text = "250";
                WpfHost.Settle();
                Assert.Equal(EditState.Edited, view.InternalTriggerBox.Tag);
                Assert.Same(view.FindResource("Brush.Edited"), view.InternalTriggerBox.Background);
                Assert.True(view.InternalTriggerApply.IsEnabled);
                Assert.Equal(calls, device.Calls.Count);

                view.InternalTriggerBox.Text = "0";
                WpfHost.Settle();
                Assert.Equal(EditState.Invalid, view.InternalTriggerBox.Tag);
                Assert.False(view.InternalTriggerApply.IsEnabled);

                // Apply.
                view.InternalTriggerBox.Text = "250";
                WpfHost.Settle();
                // The answer comes back on this thread: keep the dispatcher running instead of waiting on the task.
                viewModel.InternalTrigger!.ApplyCommand.Execute(null);
                for (int i = 0; i < 500 && (device.InternalTriggerHz != 250 || viewModel.InternalTrigger.IsBusy); i++)
                {
                    WpfHost.Settle();
                    Thread.Sleep(10);
                }

                WpfHost.Settle();
                Assert.Equal(250, device.InternalTriggerHz);
                Assert.Equal("actual 250 Hz", view.InternalTriggerActualText.Text);
                Assert.Equal("Internal Trigger: 250 Hz (actual 250 Hz).", viewModel.Messages[^1].Text);
                Assert.Equal("Internal Trigger: 250 Hz (actual 250 Hz).", viewModel.LastMessage);
                Assert.Equal(EditState.Same, view.InternalTriggerBox.Tag);
                Assert.False(view.InternalTriggerApply.IsEnabled);

                // The header with the box leaves the Trigger Output area without a scroll bar.
                Assert.Equal(0, Descendants<ScrollViewer>(view.TriggerOutputArea).First().ScrollableHeight);
                Assert.Equal(0, Descendants<ScrollViewer>(view.ContinuousArea).First().ScrollableHeight);       // four LED channels fit too
            },
            "MainWindow_InternalTrigger_" + mode);
    }

    // ---- Trigger Output area: a table, one row per output (Plan D30 to D33, Instruction v00.02.05) ----

    private static List<FrameworkElement> TriggerRows(MainWindow view) =>
        [.. Enumerable.Range(0, view.TriggerOutputChannels.Items.Count)
            .Select(i => (FrameworkElement)view.TriggerOutputChannels.ItemContainerGenerator.ContainerFromIndex(i))];

    /// <summary>What a row shows: a part that is collapsed for the mode is in the tree and not on the screen.</summary>
    private static List<T> Shown<T>(DependencyObject root)
        where T : UIElement => [.. Descendants<T>(root).Where(e => e.IsVisible)];

    private static double Left(FrameworkElement element, FrameworkElement relativeTo) =>
        element.TranslatePoint(new Point(0, 0), relativeTo).X;

    [Fact]
    public void MainWindow_TriggerOutput_UserMode_IsATableWithoutRetriggerAndState()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(new TriggerOutputSettings(1, true, 0, RetriggerMode.Ignore, 255, 1000, 7));
        device.PresetCounters(new TriggerOutputCounters(1, Fire: 1200, Drop: 3, Restart: 4, Done: 1190, Late: 2, Abort: 5, Busy: true));
        MainViewModel viewModel = Session(device, AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                Assert.True(view.TriggerOutputArea.IsEnabled);

                // The header row and one row per output.
                List<TextBlock> heads = [.. Descendants<TextBlock>(view.TriggerOutputHeader)];
                Assert.Equal(["CH", "On / Off", "Source", "Delay (µs)", "Pulse (µs)", "Burst"], heads.Select(h => h.Text));
                List<FrameworkElement> rows = TriggerRows(view);
                Assert.Equal(2, rows.Count);
                Assert.True(rows[1].TranslatePoint(new Point(0, 0), view).Y > rows[0].TranslatePoint(new Point(0, 0), view).Y);

                // OUT 2 as the device has it. Retrigger and the Trigger State are not on the screen (Plan D33).
                List<TextBox> boxes = Shown<TextBox>(rows[1]);
                Assert.Equal(["25.5", "100.0", "7"], boxes.Select(b => b.Text));
                List<ComboBox> choices = Shown<ComboBox>(rows[1]);
                Assert.Equal(["Internal"], choices.Select(c => ((dynamic)c.SelectedItem).Label as string));
                List<Button> buttons = Shown<Button>(rows[1]);
                Assert.Equal(["On", "Apply", "Read", "Revert"], buttons.Select(b => b.Content as string));
                Assert.Equal([true, false, true, false], buttons.Select(b => b.IsEnabled));     // nothing to apply or to revert yet
                Assert.Empty(Shown<WrapPanel>(rows[1]));
                Assert.Empty(Shown<Ellipse>(rows[1]));
                Assert.All(boxes, b => Assert.Equal(EditState.Same, b.Tag));
                Assert.DoesNotContain("GetTriggerCounters", device.Calls);

                // The cells of a row stand under their header.
                var cells = new FrameworkElement[] { buttons[0], choices[0], boxes[0], boxes[1], boxes[2] };
                for (int i = 0; i < cells.Length; i++)
                {
                    var head = (FrameworkElement)VisualTreeHelper.GetParent(heads[i + 1]);
                    Assert.InRange(Left(cells[i], view) - Left(head, view), -1.0, 3.0);
                    Assert.Equal(Left(cells[i], view), Left(i == 0 ? Shown<Button>(rows[0])[0] : i == 1 ? Shown<ComboBox>(rows[0])[0] : Shown<TextBox>(rows[0])[i - 2], view), 0.5);
                }

                // Typing in a box marks it and enables Apply and Revert; the device is not asked.
                int calls = device.Calls.Count;
                boxes[0].Text = "30";
                boxes[2].Text = "0";
                WpfHost.Settle();
                TriggerOutputChannelViewModel output = viewModel.TriggerOutput!.Outputs[1];
                Assert.Equal("30", output.DelayText);
                Assert.Equal([EditState.Edited, EditState.Same, EditState.Invalid], boxes.Select(b => b.Tag));
                Assert.Same(view.FindResource("Brush.Edited"), boxes[0].Background);
                Assert.Same(view.FindResource("Brush.Danger"), boxes[2].BorderBrush);
                Assert.Equal([true, false, true, true], buttons.Select(b => b.IsEnabled));  // a value that is not valid: no Apply
                boxes[2].Text = "7";
                WpfHost.Settle();
                Assert.Equal([true, true, true, true], buttons.Select(b => b.IsEnabled));

                // More than 1 ms is not a value to set (Plan D32).
                boxes[1].Text = "1000.1";
                WpfHost.Settle();
                Assert.Equal(EditState.Invalid, boxes[1].Tag);
                Assert.False(buttons[1].IsEnabled);
                boxes[1].Text = "1000";
                WpfHost.Settle();
                Assert.Equal(EditState.Edited, boxes[1].Tag);
                Assert.True(buttons[1].IsEnabled);

                // The buttons stand in a row behind the burst box, in the order Apply, Read, Revert.
                Assert.True(Left(buttons[1], view) > Left(boxes[2], view));
                Assert.True(Left(buttons[2], view) > Left(buttons[1], view));
                Assert.True(Left(buttons[3], view) > Left(buttons[2], view));
                Assert.Equal(Left(buttons[3], view), Left(Shown<Button>(rows[0])[3], view), 0.5);
                Assert.Equal(calls, device.Calls.Count);

                // The area fits without a scroll bar in the window as it opens.
                Assert.Equal(0, Descendants<ScrollViewer>(view.TriggerOutputArea).First().ScrollableHeight);
                Assert.Equal(0, Descendants<ScrollViewer>(view.ContinuousArea).First().ScrollableHeight);       // four LED channels fit too
            },
            "MainWindow_TriggerOutput_User");
    }

    [Fact]
    public void MainWindow_TriggerOutput_AdminMode_AddsRetriggerAndTheTriggerState()
    {
        var device = SimulatedDevice.Provisioned();
        device.PresetTrigger(new TriggerOutputSettings(1, true, 0, RetriggerMode.Ignore, 255, 1000, 7));
        device.PresetCounters(new TriggerOutputCounters(1, Fire: 1200, Drop: 3, Restart: 4, Done: 1190, Late: 2, Abort: 5, Busy: true));
        MainViewModel viewModel = Session(device, AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                List<FrameworkElement> rows = TriggerRows(view);
                Assert.Equal(2, rows.Count);

                // The row itself is the one of User Mode; under it stand the retrigger setting and the state.
                Assert.Equal(["25.5", "100.0", "7"], Shown<TextBox>(rows[1]).Select(b => b.Text));
                List<ComboBox> choices = Shown<ComboBox>(rows[1]);
                Assert.Equal(["Internal", "Ignore"], choices.Select(c => ((dynamic)c.SelectedItem).Label as string));
                Assert.True(choices[1].TranslatePoint(new Point(0, 0), view).Y > choices[0].TranslatePoint(new Point(0, 0), view).Y);
                List<Button> buttons = Shown<Button>(rows[1]);
                Assert.Equal(["On", "Apply", "Read", "Revert", "Clear"], buttons.Select(b => b.Content as string));
                Assert.Equal([true, false, true, false, true], buttons.Select(b => b.IsEnabled));

                // Counters of the device: name and number, Late in red when it is not 0, the lamp while a burst runs.
                string CountersOf(int row) => string.Join(" | ", Shown<WrapPanel>(rows[row]).Single().Children
                    .OfType<TextBlock>().Select(t => string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text))));
                Assert.Equal("Fire 0 | Done 0 | Drop 0 | Restart 0 | Abort 0 | Late 0", CountersOf(0));
                Assert.Equal("Fire 1200 | Done 1190 | Drop 3 | Restart 4 | Abort 5 | Late 2", CountersOf(1));
                TextBlock late = Shown<WrapPanel>(rows[1]).Single().Children.OfType<TextBlock>().Last();
                Assert.Same(view.FindResource("Brush.Danger"), late.Foreground);
                Assert.Same(view.FindResource("Brush.Ok"), Shown<Ellipse>(rows[1]).Single().Fill);
                Assert.Same(view.FindResource("Brush.Disabled"), Shown<Ellipse>(rows[0]).Single().Fill);

                // Changing the retrigger setting waits for Apply like the settings of the row.
                TriggerOutputChannelViewModel output = viewModel.TriggerOutput!.Outputs[1];
                choices[1].SelectedItem = output.Retriggers[0];
                WpfHost.Settle();
                Assert.Equal(EditState.Edited, output.RetriggerState);
                Assert.True(buttons[1].IsEnabled);
                Assert.Empty(device.TriggerSets);

                Assert.Equal(0, Descendants<ScrollViewer>(view.TriggerOutputArea).First().ScrollableHeight);
                Assert.Equal(0, Descendants<ScrollViewer>(view.ContinuousArea).First().ScrollableHeight);       // four LED channels fit too
            },
            "MainWindow_TriggerOutput_Admin");
    }

    /// <summary>The answers of the device arrive on the UI thread in the order of the program or in the other
    /// order; either way the screen and the log end the same (Instruction v00.02.04 section 7).</summary>
    [Fact]
    public void MainWindow_TriggerOutput_Apply_ShowsTheAnswerOfTheDevice()
    {
        var device = SimulatedDevice.Provisioned();
        device.InternalTriggerHz = 1000;
        device.PresetTrigger(new TriggerOutputSettings(0, true, 0, RetriggerMode.Restart, 10, 10, 1));
        device.PresetCounters(new TriggerOutputCounters(0, Fire: 8, Drop: 0, Restart: 0, Done: 7, Late: 0, Abort: 0, Busy: true));
        MainViewModel viewModel = Session(device, AccessMode.Admin, onUiThread: true);     // Admin Mode: the counters are read

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                List<TextBox> boxes = Shown<TextBox>(TriggerRows(view)[0]);
                TriggerOutputChannelViewModel output = viewModel.TriggerOutput!.Outputs[0];
                int before = viewModel.Messages.Count;

                boxes[0].Text = "100";          // delay 100 us
                boxes[1].Text = "100";          // pulse 100 us
                boxes[2].Text = "5";            // 5 x 200 us = the trigger period of 1 kHz
                WpfHost.Settle();
                output.ApplyCommand.Execute(null);
                for (int i = 0; i < 500 && (device.TriggerSets.Count == 0 || output.IsBusy || output.Counters.Abort == 0); i++)
                {
                    WpfHost.Settle();
                    Thread.Sleep(10);
                }

                WpfHost.Settle();
                Assert.Equal([new TriggerOutputSettings(0, true, 0, RetriggerMode.Restart, 1000, 1000, 5)], device.TriggerSets);
                Assert.Equal(["100.0", "100.0", "5"], boxes.Select(b => b.Text));
                Assert.All(boxes, b => Assert.Equal(EditState.Same, b.Tag));
                Assert.Equal(1u, output.Counters.Abort);        // the burst the set stopped
                Assert.True(output.HasNotice);
                Assert.Equal(
                    [
                        "OUT 1: the settings were applied.",
                        "OUT 1: A burst takes 1000.0 µs and the internal trigger comes every 1000.0 µs: the burst starts again before it ends and never completes.",
                    ],
                    viewModel.Messages.Skip(before).Select(m => m.Text));
            },
            "MainWindow_TriggerOutput_Applied");
    }

    // ---- scroll position of the logs (Plan D29, Instruction v00.01.05) ----

    private static int _lineNumber;

    /// <summary>One request and its response as the Protocol Log gets them: the response comes in pieces that
    /// continue the same line (Plan section 4.3).</summary>
    private static void AddExchange(MainViewModel viewModel)
    {
        var lines = viewModel.ProtocolLines;
        foreach (string direction in new[] { "TX", "RX" })
        {
            if (lines.Count >= MainViewModel.ProtocolLogCapacity)
            {
                lines.RemoveAt(0);
            }

            lines.Add(new ProtocolLine($"line {Interlocked.Increment(ref _lineNumber)}", direction, "01 02 9B 00 00 03 9A"));
        }

        for (int piece = 0; piece < 2; piece++)
        {
            lines[^1] = lines[^1] with { Hex = lines[^1].Hex + " 00 00 00 00 00 00 00 00" };
        }
    }

    private static ScrollViewer OpenProtocolLog(MainWindow view, MainViewModel viewModel)
    {
        viewModel.ToggleLogCommand.Execute(null);
        view.LogTabs.SelectedIndex = 1;
        WpfHost.Settle();
        return Descendants<ScrollViewer>(view.ProtocolList).First();
    }

    [Fact]
    public void MainWindow_ProtocolLog_FollowsTheNewestLineOnlyAtTheEnd()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;

                // Opened: the newest line is in view.
                ScrollViewer scroll = OpenProtocolLog(view, viewModel);
                Assert.True(scroll.CanContentScroll);
                Assert.True(scroll.ScrollableHeight > 0);
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
                Assert.True(view.ProtocolScroll.IsFollowing);

                // At the end the list goes on with the newest line.
                for (int i = 0; i < 100; i++)
                {
                    AddExchange(viewModel);
                    if (i % 10 == 0)
                    {
                        WpfHost.Settle();
                        Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
                    }
                }

                WpfHost.Settle();
                Assert.Equal(viewModel.ProtocolLines.Count, scroll.ExtentHeight);
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);

                // Scrolled away from the end, up or down: the list stays where the user put it.
                foreach (double offset in new[] { 50.0, 120.0, 0.0, 1.0 })
                {
                    scroll.ScrollToVerticalOffset(offset);
                    WpfHost.Settle();
                    Assert.False(view.ProtocolScroll.IsFollowing);
                    for (int i = 0; i < 5; i++)
                    {
                        AddExchange(viewModel);
                        WpfHost.Settle();
                        Assert.Equal(offset, scroll.VerticalOffset);
                    }
                }

                // Lines that arrive while the other tab is shown do not move it either.
                scroll.ScrollToVerticalOffset(50);
                WpfHost.Settle();
                view.LogTabs.SelectedIndex = 0;
                WpfHost.Settle();
                AddExchange(viewModel);
                AddExchange(viewModel);
                view.LogTabs.SelectedIndex = 1;
                WpfHost.Settle();
                Assert.Equal(50, Descendants<ScrollViewer>(view.ProtocolList).First().VerticalOffset);

                // Back at the end: the newest line is followed again.
                scroll = Descendants<ScrollViewer>(view.ProtocolList).First();
                scroll.ScrollToBottom();
                WpfHost.Settle();
                Assert.True(view.ProtocolScroll.IsFollowing);
                for (int i = 0; i < 5; i++)
                {
                    AddExchange(viewModel);
                    WpfHost.Settle();
                    Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
                }

                // A taller window keeps the end in view.
                view.Height += 60;
                WpfHost.Settle();
                AddExchange(viewModel);
                WpfHost.Settle();
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
            },
            "MainWindow_ProtocolLog_Scroll");
    }

    [Fact]
    public void MainWindow_ProtocolLog_AtItsCapacity_KeepsTheLinesInView()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                ScrollViewer scroll = OpenProtocolLog(view, viewModel);
                while (viewModel.ProtocolLines.Count < MainViewModel.ProtocolLogCapacity)
                {
                    AddExchange(viewModel);
                }

                WpfHost.Settle();
                Assert.Equal(MainViewModel.ProtocolLogCapacity, scroll.ExtentHeight);

                // In the middle: every new line drops the oldest one, and the lines in view stay.
                scroll.ScrollToVerticalOffset(500);
                WpfHost.Settle();
                ProtocolLine first = viewModel.ProtocolLines[500];
                AddExchange(viewModel);
                WpfHost.Settle();
                Assert.Equal(498, scroll.VerticalOffset);
                Assert.Same(first, viewModel.ProtocolLines[(int)scroll.VerticalOffset]);

                // Several exchanges before the next layout.
                AddExchange(viewModel);
                AddExchange(viewModel);
                AddExchange(viewModel);
                WpfHost.Settle();
                Assert.Equal(492, scroll.VerticalOffset);
                Assert.Same(first, viewModel.ProtocolLines[(int)scroll.VerticalOffset]);
                Assert.False(view.ProtocolScroll.IsFollowing);

                // The oldest lines in view are dropped in the end: the list stays at its first line.
                scroll.ScrollToVerticalOffset(3);
                WpfHost.Settle();
                AddExchange(viewModel);
                AddExchange(viewModel);
                WpfHost.Settle();
                Assert.Equal(0, scroll.VerticalOffset);
                Assert.False(view.ProtocolScroll.IsFollowing);

                // At the end the newest line stays in view.
                scroll.ScrollToBottom();
                WpfHost.Settle();
                AddExchange(viewModel);
                WpfHost.Settle();
                Assert.Equal(MainViewModel.ProtocolLogCapacity, viewModel.ProtocolLines.Count);
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
                Assert.True(view.ProtocolScroll.IsFollowing);
            },
            "MainWindow_ProtocolLog_Capacity");
    }

    /// <summary>Lets the dispatcher run for the time given, with the lines arriving between its layouts as they do
    /// from the device thread.</summary>
    private static void RunWithLinesArriving(MainViewModel viewModel, TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var feed = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(5) };
        feed.Tick += (_, _) => AddExchange(viewModel);
        var stop = new DispatcherTimer(DispatcherPriority.Input) { Interval = time };
        stop.Tick += (_, _) => frame.Continue = false;
        feed.Start();
        stop.Start();
        Dispatcher.PushFrame(frame);
        feed.Stop();
        stop.Stop();
        WpfHost.Settle();
    }

    [Fact]
    public void MainWindow_ProtocolLog_WhileLinesKeepArriving_StaysWhereTheUserPutIt()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.Admin);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                ScrollViewer scroll = OpenProtocolLog(view, viewModel);
                while (viewModel.ProtocolLines.Count < MainViewModel.ProtocolLogCapacity)
                {
                    AddExchange(viewModel);
                }

                // In the middle of a full log.
                scroll.ScrollToVerticalOffset(1000);
                WpfHost.Settle();
                ProtocolLine first = viewModel.ProtocolLines[1000];
                RunWithLinesArriving(viewModel, TimeSpan.FromMilliseconds(600));
                Assert.InRange(scroll.VerticalOffset, 1, 990);      // lines were dropped meanwhile
                Assert.Same(first, viewModel.ProtocolLines[(int)scroll.VerticalOffset]);

                // At the end.
                scroll.ScrollToBottom();
                WpfHost.Settle();
                ProtocolLine last = viewModel.ProtocolLines[^1];
                RunWithLinesArriving(viewModel, TimeSpan.FromMilliseconds(300));
                Assert.NotSame(last, viewModel.ProtocolLines[^1]);
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
                Assert.True(view.ProtocolScroll.IsFollowing);

                // One step of the mouse wheel away from the end: held from then on.
                scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = UIElement.MouseWheelEvent });
                WpfHost.Settle();
                Assert.False(view.ProtocolScroll.IsFollowing);
                Assert.True(scroll.VerticalOffset < scroll.ScrollableHeight);
                first = viewModel.ProtocolLines[(int)scroll.VerticalOffset];
                RunWithLinesArriving(viewModel, TimeSpan.FromMilliseconds(300));
                Assert.Same(first, viewModel.ProtocolLines[(int)scroll.VerticalOffset]);
                Assert.False(view.ProtocolScroll.IsFollowing);
            },
            "MainWindow_ProtocolLog_Arriving");
    }

    [Fact]
    public void MainWindow_MessageLog_KeepsThePositionTheSameWay()
    {
        MainViewModel viewModel = Session(SimulatedDevice.Provisioned(), AccessMode.User);

        _host.Show(
            () => new MainWindow(viewModel),
            window =>
            {
                var view = (MainWindow)window;
                for (int i = 0; i < 40; i++)
                {
                    viewModel.Messages.Add(new MessageLine("00:00:00", MessageLevel.Info, $"message {i}"));
                }

                // Opened after the lines arrived: the newest line is in view.
                viewModel.ToggleLogCommand.Execute(null);
                WpfHost.Settle();
                ScrollViewer scroll = Descendants<ScrollViewer>(view.MessageList).First();
                Assert.True(scroll.ScrollableHeight > 0);
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);

                viewModel.Messages.Add(new MessageLine("00:00:01", MessageLevel.Info, "at the end"));
                WpfHost.Settle();
                Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);

                scroll.ScrollToVerticalOffset(10);
                WpfHost.Settle();
                viewModel.Messages.Add(new MessageLine("00:00:02", MessageLevel.Info, "while reading"));
                WpfHost.Settle();
                Assert.Equal(10, scroll.VerticalOffset);
                Assert.False(view.MessageScroll.IsFollowing);
            },
            "MainWindow_MessageLog_Scroll");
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
