using System.Windows;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control;

/// <summary>Main window. An empty frame in v00.00.01; the screens come from Phase 1 (Plan section 11).</summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
