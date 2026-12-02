using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control;

/// <summary>Main window. The code here is view behaviour only: the window grows with the log, and the logs follow
/// their newest line.</summary>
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
        viewModel.Messages.CollectionChanged += (_, e) => Follow(MessageList, e);
        viewModel.ProtocolLines.CollectionChanged += (_, e) => Follow(ProtocolList, e);
        Closed += (_, _) =>
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel.CloseRequested -= OnCloseRequested;
        };
    }

    private void OnCloseRequested(object? sender, CloseReason reason) => Close();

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

    private void OnNumberKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            box.SelectAll();
            e.Handled = true;
        }
    }

    private static void Follow(ListBox list, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && list.IsVisible && e.NewItems is { Count: > 0 } items)
        {
            list.ScrollIntoView(items[^1]);
        }
    }
}
