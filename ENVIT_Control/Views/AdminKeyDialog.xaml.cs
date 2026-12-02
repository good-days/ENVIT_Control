using System.Windows;

namespace ENVIT_Control.Views;

/// <summary>Asks for the key of Admin Mode. Closing the window is Cancel.</summary>
public partial class AdminKeyDialog : Window
{
    public AdminKeyDialog() => InitializeComponent();

    /// <summary>The typed text after Connect, or null after Cancel.</summary>
    public string? Key { get; private set; }

    private void OnConnect(object sender, RoutedEventArgs e)
    {
        Key = KeyBox.Password;
        KeyBox.Clear();
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        KeyBox.Clear();
        Close();
    }
}
