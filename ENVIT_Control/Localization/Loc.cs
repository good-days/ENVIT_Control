using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace ENVIT_Control.Localization;

/// <summary>
/// Screen strings of the current language (Plan D17, Instruction v00.00.05 section 2). XAML binds to the indexer
/// through <see cref="TrExtension"/>; changing the language raises PropertyChanged("Item[]"), so every bound string
/// changes without rebuilding the window. The program starts in English and the language is not saved.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public const string English = "en";
    public const string Korean = "ko";

    /// <summary>Indexer property name for <see cref="PropertyChanged"/>.</summary>
    public const string IndexerName = "Item[]";

    public const string BaseName = "ENVIT_Control.Localization.Strings";

    private readonly ResourceManager _resources = new(BaseName, typeof(Loc).Assembly);

    private Loc()
    {
    }

    public static Loc Instance { get; } = new();

    public static IReadOnlyList<string> Languages { get; } = [English, Korean];

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>"en" or "ko".</summary>
    public string Language { get; private set; } = English;

    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo(English);

    /// <summary>The string of <paramref name="key"/>, or "!key!" when the key is missing.</summary>
    public string this[string key] => Find(key, Culture) ?? $"!{key}!";

    /// <summary>The string of <paramref name="key"/> in a given language, or null when the key is missing.</summary>
    public string? Find(string key, CultureInfo culture)
    {
        string? value = _resources.GetString(key, culture);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>The string of <paramref name="key"/> with composite format arguments.</summary>
    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    /// <summary>Applies "en" or "ko". Returns false when the language was already active.</summary>
    /// <exception cref="ArgumentException">Not "en" or "ko".</exception>
    public bool SetLanguage(string language)
    {
        if (!Languages.Contains(language, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown language '{language}'.", nameof(language));
        }

        if (language == Language)
        {
            return false;
        }

        Language = language;
        Culture = CultureInfo.GetCultureInfo(language);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(IndexerName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        return true;
    }
}
