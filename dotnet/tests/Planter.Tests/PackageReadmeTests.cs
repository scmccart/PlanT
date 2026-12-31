using System.Text.RegularExpressions;

using Xunit;

namespace Planter.Tests;

/// <summary>A package's README is shown on nuget.org, where a link relative to the repository is dead.</summary>
public partial class PackageReadmeTests
{
    [Theory]
    [InlineData("Planter")]
    [InlineData("Planter.Storage")]
    [InlineData("Planter.Storage.Files")]
    public void EveryLinkIsAbsolute(string package)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PackageReadmes", $"{package}.md"));

        var relative = LinkTargets(text)
            .Where(static target => !target.StartsWith("https://", StringComparison.Ordinal))
            .ToArray();

        Assert.True(
            relative.Length == 0,
            $"dotnet/src/{package}/README.md has links that are not absolute: {string.Join(", ", relative)}");
    }

    [Theory]
    [InlineData("[a](../docs/a.md)", "../docs/a.md")]
    [InlineData("[a](#part)", "#part")]
    [InlineData("[a][ref]\n\n[ref]: docs/a.md", "docs/a.md")]
    [InlineData("[a](https://example.com/a)", "https://example.com/a")]
    public void LinksOfEachFormAreFound(string text, string target) =>
        Assert.Equal([target], LinkTargets(text));

    private static IEnumerable<string> LinkTargets(string text) =>
        LinkPattern().Matches(text).Select(static match => match.Groups["target"].Value);

    // An inline link or image, or the definition of a reference link.
    [GeneratedRegex(@"\]\(\s*(?<target>[^)\s]+)|^\s{0,3}\[[^\]]+\]:\s*(?<target>\S+)", RegexOptions.Multiline)]
    private static partial Regex LinkPattern();
}