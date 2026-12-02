using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Views;

/// <summary>Connection Window. The code here is input handling of the view only: digits, and the long press.</summary>
public partial class ConnectionWindow : Window
{
    /// <summary>How long the icon is held before the key is asked for (Plan D16).</summary>
    public static readonly TimeSpan AdminHoldTime = TimeSpan.FromSeconds(3);

    private readonly ConnectionViewModel _viewModel;
    private readonly DispatcherTimer _holdTimer;

    public ConnectionWindow(ConnectionViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _holdTimer = new DispatcherTimer { Interval = AdminHoldTime };
        _holdTimer.Tick += OnHoldElapsed;
        Closed += (_, _) => _holdTimer.Stop();
    }

    /// <summary>A connection in progress finishes first, so no device is left open behind a closed window.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    // The hold ends when the button is released or the pointer leaves the icon.
    private void OnIconDown(object sender, MouseButtonEventArgs e)
    {
        _holdTimer.Stop();
        _holdTimer.Start();
    }

    private void OnIconUp(object sender, MouseButtonEventArgs e) => _holdTimer.Stop();

    private void OnIconLeave(object sender, MouseEventArgs e) => _holdTimer.Stop();

    private async void OnHoldElapsed(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        await _viewModel.ConnectAdminAsync();
    }

    private void OnNumberInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    private void OnNumberFocus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();
}
