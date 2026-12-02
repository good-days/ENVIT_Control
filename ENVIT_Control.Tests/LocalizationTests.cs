using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using ENVIT_Control.Localization;

namespace ENVIT_Control.Tests;

/// <summary>Screen strings (Plan D17, Instruction v00.00.05 section 2).</summary>
[Collection(ScreenCollection.Name)]
public sealed partial class LocalizationTests : IDisposable
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko");

    public void Dispose() => Loc.Instance.SetLanguage(Loc.English);

    public static TheoryData<string> AllKeys()
    {
        // A key may be used from C# and from XAML: it is tested once.
        var names = new SortedSet<string>(StringKeys.XamlOnly, StringComparer.Ordinal);
        foreach (FieldInfo field in typeof(StringKeys).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.IsLiteral && field.GetRawConstantValue() is string key)
            {
                names.Add(key);
            }
        }

        var keys = new TheoryData<string>();
        foreach (string name in names)
        {
            keys.Add(name);
        }

        return keys;
    }

    [Theory]
    [MemberData(nameof(AllKeys))]
    public void EveryKey_HasEnglishAndKoreanText(string key)
    {
        string? en = Loc.Instance.Find(key, En);
        string? ko = Loc.Instance.Find(key, Ko);

        Assert.False(string.IsNullOrWhiteSpace(en), $"English text of {key}");
        Assert.False(string.IsNullOrWhiteSpace(ko), $"Korean text of {key}");

        // The same placeholders in both languages.
        Assert.Equal(Placeholders(en!), Placeholders(ko!));
    }

    [Fact]
    public void XamlKeys_AreTheKeysTheViewsUse()
    {
        // Every {l:Tr Key} of the compiled XAML is listed, so the test above covers it.
        string root = FindSourceFolder();
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in TrPattern().Matches(File.ReadAllText(file)))
            {
                used.Add(match.Groups[1].Value);
            }
        }

        Assert.NotEmpty(used);
        Assert.Equal(used, new SortedSet<string>(StringKeys.XamlOnly, StringComparer.Ordinal));
    }

    [Fact]
    public void Program_StartsInEnglish()
    {
        Assert.Equal(Loc.English, Loc.Instance.Language);
        Assert.Equal("Connect", Loc.Instance["Conn_Connect"]);
    }

    [Fact]
    public void SetLanguage_ChangesTheTextsAndTellsTheBindings()
    {
        var changed = new List<string?>();
        Loc.Instance.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(Loc.Instance.SetLanguage(Loc.Korean));
        Assert.Equal("연결", Loc.Instance["Conn_Connect"]);
        Assert.Equal("COM3에 연결 중...", Loc.Instance.Format(StringKeys.ConnStatusConnecting, "COM3"));
        Assert.Contains(Loc.IndexerName, changed);
        Assert.False(Loc.Instance.SetLanguage(Loc.Korean));

        Assert.True(Loc.Instance.SetLanguage(Loc.English));
        Assert.Equal("Connect", Loc.Instance["Conn_Connect"]);
        Assert.Throws<ArgumentException>(() => Loc.Instance.SetLanguage("fr"));
    }

    [Fact]
    public void MissingKey_ShowsItsName()
    {
        Assert.Equal("!No_Such_Key!", Loc.Instance["No_Such_Key"]);
    }

    private static string[] Placeholders(string text) =>
        [.. PlaceholderPattern().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>The folder of the WPF project, found from the test output folder.</summary>
    private static string FindSourceFolder()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string candidate = Path.Combine(folder.FullName, "ENVIT_Control", "ENVIT_Control.csproj");
            if (File.Exists(candidate))
            {
                return Path.GetDirectoryName(candidate)!;
            }
        }

        throw new DirectoryNotFoundException("ENVIT_Control project folder not found.");
    }

    [GeneratedRegex(@"\{l:Tr\s+([A-Za-z0-9_]+)\s*\}")]
    private static partial Regex TrPattern();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();
}
