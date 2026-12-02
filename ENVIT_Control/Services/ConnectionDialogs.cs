using System.Windows;
using ENVIT_Control.Views;

namespace ENVIT_Control.Services;

/// <summary>The dialogs of the connection as WPF windows over the active window.</summary>
public sealed class ConnectionDialogs : IConnectionDialogs
{
    public string? AskAdminKey()
    {
        var dialog = new AdminKeyDialog { Owner = ActiveWindow() };
        dialog.ShowDialog();
        return dialog.Key;
    }

    public void ShowNotice(string title, string message)
    {
        Window? owner = ActiveWindow();
        if (owner is null)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static Window? ActiveWindow() =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
}
