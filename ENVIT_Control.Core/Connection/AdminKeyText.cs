using System.Text;

namespace ENVIT_Control.Core.Connection;

/// <summary>
/// A key typed on the screen (Plan D6, section 6.2): 4 to 32 printable ASCII characters, sent as their bytes.
/// Never write the text or the bytes to a log, a file or a screen.
/// </summary>
public static class AdminKeyText
{
    public const int MinLength = 4;
    public const int MaxLength = 32;

    /// <summary>The key bytes, or null when the text is not 4 to 32 printable ASCII characters.</summary>
    public static byte[]? ToKey(string? text)
    {
        if (text is null || text.Length is < MinLength or > MaxLength || text.Any(c => c is < ' ' or > '~'))
        {
            return null;
        }

        return Encoding.ASCII.GetBytes(text);
    }
}
