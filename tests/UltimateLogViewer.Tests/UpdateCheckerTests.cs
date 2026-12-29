using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("V2.0.0", "2.0.0")]
    [InlineData("v1.1.0-beta.1", "1.1.0")]
    [InlineData("v1.0.0+build5", "1.0.0")]
    [InlineData("nightly", "")]
    [InlineData("", "")]
    public void NormalizeVersion_reads_release_tags(string tag, string expected)
    {
        Assert.Equal(expected, UpdateChecker.NormalizeVersion(tag));
    }

    [Theory]
    [InlineData("1.0.0", "1.2.3", true)]
    [InlineData("1.0.0", "1.0.1", true)]
    [InlineData("1.0.0", "1.0.0.1", true)]
    [InlineData("1.0.0", "v1.0.0", false)]
    [InlineData("1.0.1", "1.0.0", false)]
    [InlineData("1.2.0", "1.1.9", false)]
    [InlineData("1.0.0", "not a version", false)]
    public void IsNewerVersion_compares_versions(string current, string candidate, bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsNewerVersion(current, candidate));
    }
}
