using CommunityToolkit.Mvvm.ComponentModel;
using ENVIT_Control.Core;
using ENVIT_Control.Transport;

namespace ENVIT_Control.ViewModels;

/// <summary>View model of the main window.</summary>
public partial class MainViewModel : ObservableObject
{
    /// <summary>Window title: product name and version (not translated, CLAUDE.md section 3).</summary>
    public string Title { get; } = ToolInfo.Title;

    /// <summary>Version of the protocol DLL in use, for example "0.10.1".</summary>
    public string ProtocolVersionText { get; } = ProtocolLibrary.VersionText;
}
