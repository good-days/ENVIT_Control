using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ENVIT_Control.ViewModels;
using ENVIT_Control.Views;

namespace ENVIT_Control;

/// <summary>Main window. The code here is view behaviour only: the window grows with the log, and the logs keep
/// the scroll position the user chose (<see cref="LogScroll"/>).</summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelChanged;
        viewModel.CloseRequested += OnCloseRequested;
        viewModel.ConfigurationRequested += OnConfigurationRequested;
        MessageScroll = LogScroll.Attach(MessageList, viewModel.Messages);
        ProtocolScroll = LogScroll.Attach(ProtocolList, viewModel.ProtocolLines);
        Closed += (_, _) =>
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel.CloseRequested -= OnCloseRequested;
            viewModel.ConfigurationRequested -= OnConfigurationRequested;
            MessageScroll.Detach();
            ProtocolScroll.Detach();
        };
    }

    /// <summary>Scroll position of the Message Log (Plan D29).</summary>
    public LogScroll MessageScroll { get; }

    /// <summary>Scroll position of the Protocol Log (Plan D29).</summary>
    public LogScroll ProtocolScroll { get; }

    private void OnCloseRequested(object? sender, CloseReason reason) => Close();

    /// <summary>The Configuration Window, while it is open.</summary>
    public ConfigurationWindow? ConfigurationWindow { get; private set; }

    /// <summary>
    /// Shows the Configuration Window (Plan D34): one window, owned by this one, so it stays in front of it, is
    /// used together with it and closes with it. Asked again, the open window comes to the front.
    /// </summary>
    private void OnConfigurationRequested(object? sender, EventArgs e)
    {
        if (ConfigurationWindow is not null)
        {
            ConfigurationWindow.Activate();
            return;
        }

        if (_viewModel.Configuration is not { } configuration)
        {
            return;
        }

        var window = new ConfigurationWindow(configuration) { Owner = this };
        window.Closed += (_, _) => ConfigurationWindow = null;
        ConfigurationWindow = window;
        window.Show();
    }

    /// <summary>Opening the log extends the window downwards instead of squeezing the areas (UI draft).</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsLogExpanded) || WindowState != WindowState.Normal)
        {
            return;
        }

        double change = LogTabs.Height;
        if (_viewModel.IsLogExpanded)
        {
            Height += change;
        }
        else
        {
            Height = Math.Max(MinHeight, Height - change);
        }
    }

    // ---- number boxes of the areas: digits only, sent with Enter or when the box is left ----

    private void OnNumberInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    private void OnNumberFocus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();

    /// <summary>Times in microseconds: digits and one decimal point. The view model checks the value.</summary>
    private void OnDecimalInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(c => char.IsAsciiDigit(c) || c == '.');

    private void OnNumberKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            box.SelectAll();
            e.Handled = true;
        }
    }
}
