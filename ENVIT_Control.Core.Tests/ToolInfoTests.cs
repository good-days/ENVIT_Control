namespace ENVIT_Control.Core.Tests;

/// <summary>Tool name and the "vMM.mm.pp" version text (CLAUDE.md section 1).</summary>
public class ToolInfoTests
{
    [Theory]
    [InlineData(0, 0, 1, "v00.00.01")]
    [InlineData(1, 2, 3, "v01.02.03")]
    [InlineData(99, 99, 99, "v99.99.99")]
    public void ToVersionText_WritesTwoDigitsPerPart(int major, int minor, int patch, string expected)
    {
        Assert.Equal(expected, ToolInfo.ToVersionText(new Version(major, minor, patch)));
    }

    [Fact]
    public void ToVersionText_CountsAMissingPatchAsZero()
    {
        Assert.Equal("v01.02.00", ToolInfo.ToVersionText(new Version(1, 2)));
    }

    [Theory]
    [InlineData(100, 0, 0)]
    [InlineData(0, 100, 0)]
    [InlineData(0, 0, 100)]
    public void ToVersionText_RefusesAPartOver99(int major, int minor, int patch)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolInfo.ToVersionText(new Version(major, minor, patch)));
    }

    [Fact]
    public void Names_ComeFromTheBuildSettings()
    {
        Assert.Equal("ENVIT_Control", ToolInfo.ToolName);
        Assert.Equal("ENVIT Control", ToolInfo.ProductName);
    }

    [Fact]
    public void Title_IsProductNameAndVersion()
    {
        Assert.Equal(ToolInfo.ToVersionText(ToolInfo.Version), ToolInfo.VersionText);
        Assert.Matches(@"^v\d{2}\.\d{2}\.\d{2}$", ToolInfo.VersionText);
        Assert.Equal($"ENVIT Control {ToolInfo.VersionText}", ToolInfo.Title);
    }
}
