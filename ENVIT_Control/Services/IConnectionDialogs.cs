namespace ENVIT_Control.Services;

/// <summary>Windows the connection asks for. Tests replace it.</summary>
public interface IConnectionDialogs
{
    /// <summary>Asks for the key of Admin Mode. Returns the typed text, or null when the user cancelled. The text is
    /// never shown, logged or stored (Plan D6).</summary>
    string? AskAdminKey();

    /// <summary>Shows a notice the user has to close, for example a refused connection.</summary>
    void ShowNotice(string title, string message);
}
