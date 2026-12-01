using System.Reflection;
using ENVIT_Control.Core;
using ENVIT_Control.ViewModels;

namespace ENVIT_Control.Tests;

/// <summary>Main window view model and the references of the program (Plan section 5.1, 5.2).</summary>
public class MainViewModelTests
{
    [Fact]
    public void Title_IsProductNameAndVersion()
    {
        var viewModel = new MainViewModel();

        Assert.Equal($"ENVIT Control {ToolInfo.VersionText}", viewModel.Title);
    }

    [Fact]
    public void ProtocolVersionText_IsTheDllVersion()
    {
        var viewModel = new MainViewModel();

        Assert.Equal("0.10.1", viewModel.ProtocolVersionText);
    }

    [Fact]
    public void Program_HasTheSameVersionAsCore()
    {
        Assert.Equal(ToolInfo.Version, typeof(MainViewModel).Assembly.GetName().Version);
    }

    [Fact]
    public void Program_DoesNotReferenceTheProtocolDllDirectly()
    {
        // Only ENVIT_Control.Transport references the DLL (Plan section 5.2, principle 1).
        string[] references = typeof(MainViewModel).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "").ToArray();

        Assert.Contains("ENVIT_Control.Transport", references);
        Assert.DoesNotContain(references, name => name.StartsWith("ENVIT_Protocol", StringComparison.Ordinal));
    }

    [Fact]
    public void Core_ReferencesNeitherWpfNorTheProtocolDll()
    {
        string[] references = typeof(ToolInfo).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "").ToArray();

        Assert.DoesNotContain(references, name => name.StartsWith("ENVIT_Protocol", StringComparison.Ordinal));
        Assert.DoesNotContain("PresentationFramework", references);
        Assert.DoesNotContain("PresentationCore", references);
        Assert.DoesNotContain("WindowsBase", references);
    }
}
