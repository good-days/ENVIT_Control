using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Views;

/// <summary>
/// Configuration Window (Plan section 7.3, D34). The Main Window opens it as an owned window and keeps one. The
/// code here is view behaviour only: what the fields take, and closing when the view model asks.
/// </summary>
public partial class ConfigurationWindow : Window
{
    private readonly ConfigurationViewModel _viewModel;

    public ConfigurationWindow(ConfigurationViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        Loaded += OnLoaded;
        Closed += (_, _) => viewModel.CloseRequested -= OnCloseRequested;
    }

    /// <summary>The tab in front reads its values from the device when it has none yet.</summary>
    private async void OnLoaded(object sender, RoutedEventArgs e) => await _viewModel.OpenedAsync();

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    /// <summary>Addresses: digits and dots. The view model checks the value.</summary>
    private void OnAddressInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(c => char.IsAsciiDigit(c) || c == '.');

    private void OnNumberInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    private void OnFieldFocus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();
}
