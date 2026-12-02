using System.Windows;
using ENVIT_Control.Core.Session;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control;

/// <summary>Main window. An empty frame until v00.00.06 (Plan section 11); the connection ends when it closes.</summary>
public partial class MainWindow : Window
{
    public MainWindow(DeviceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
