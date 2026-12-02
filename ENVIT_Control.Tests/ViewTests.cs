using System.Windows;
using System.Windows.Controls;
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

    // ---- Trigger Output area (Plan D30, D31, Instruction v00.02.02) ----

    [Fact]
    public void MainWindow_TriggerOutput_ShowsTheSettingsAndMarksWhatWaitsForApply()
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
                var columns = Enumerable.Range(0, view.TriggerOutputChannels.Items.Count)
                    .Select(i => (FrameworkElement)view.TriggerOutputChannels.ItemContainerGenerator.ContainerFromIndex(i))
                    .ToList();
                Assert.Equal(2, columns.Count);
                Assert.Equal(columns[0].ActualWidth, columns[1].ActualWidth, 1.0);

                // OUT 2 as the device has it: delay, pulse, burst; source and retrigger.
                List<TextBox> boxes = [.. Descendants<TextBox>(columns[1])];
                Assert.Equal(["25.5", "100.0", "7"], boxes.Select(b => b.Text));
                List<ComboBox> choices = [.. Descendants<ComboBox>(columns[1])];
                Assert.Equal(["Internal", "Ignore"], choices.Select(c => ((dynamic)c.SelectedItem).Label as string));
                List<Button> buttons = [.. Descendants<Button>(columns[1])];
                Assert.Equal(4, buttons.Count);                                 // On, Revert, Apply, Clear
                Assert.Equal([true, false, false, true], buttons.Select(b => b.IsEnabled));
                Assert.All(boxes, b => Assert.Equal(EditState.Same, b.Tag));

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
                Assert.Equal([true, true, false, true], buttons.Select(b => b.IsEnabled)); // a value that is not valid: no Apply
                boxes[2].Text = "7";
                WpfHost.Settle();
                Assert.Equal([true, true, true, true], buttons.Select(b => b.IsEnabled));
                Assert.Equal(calls, device.Calls.Count);

                // Counters of the device (Instruction v00.02.03): name and number, Late in red when it is not 0.
                string CountersOf(int column) => string.Join(" | ", Descendants<WrapPanel>(columns[column]).Single().Children
                    .OfType<TextBlock>().Select(t => string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text))));
                Assert.Equal("Fire 0 | Done 0 | Drop 0 | Restart 0 | Abort 0 | Late 0", CountersOf(0));
                Assert.Equal("Fire 1200 | Done 1190 | Drop 3 | Restart 4 | Abort 5 | Late 2", CountersOf(1));
                TextBlock late = Descendants<WrapPanel>(columns[1]).Single().Children.OfType<TextBlock>().Last();
                Assert.Same(view.FindResource("Brush.Danger"), late.Foreground);
                Ellipse busy = Descendants<Ellipse>(columns[1]).Single();
                Assert.Same(view.FindResource("Brush.Ok"), busy.Fill);
                Assert.Same(view.FindResource("Brush.Disabled"), Descendants<Ellipse>(columns[0]).Single().Fill);

                // The area fits without a scroll bar in the window as it opens.
                ScrollViewer scroll = Descendants<ScrollViewer>(view.TriggerOutputArea).First();
                Assert.Equal(0, scroll.ScrollableHeight);
            },
            "MainWindow_TriggerOutput");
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
