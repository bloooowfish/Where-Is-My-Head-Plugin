using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WhereIsMyHead.Localization;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed partial class LocalizationTests
{
    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex PlaceholderRegex();

    [Fact]
    public void EnAndKo_HaveExactKeyParityAndNonEmptyValues()
    {
        var en = Loc.LoadDictionary("en");
        var ko = Loc.LoadDictionary("ko");

        Assert.NotEmpty(en);
        Assert.NotEmpty(ko);

        var missingInKo = en.Keys.Except(ko.Keys).OrderBy(k => k).ToArray();
        var extraInKo = ko.Keys.Except(en.Keys).OrderBy(k => k).ToArray();

        Assert.True(missingInKo.Length == 0, $"Missing in ko.json: {string.Join(", ", missingInKo)}");
        Assert.True(extraInKo.Length == 0, $"Extra in ko.json: {string.Join(", ", extraInKo)}");

        foreach (var (key, value) in en)
            Assert.False(string.IsNullOrWhiteSpace(value), $"en.json key '{key}' is empty.");
        foreach (var (key, value) in ko)
            Assert.False(string.IsNullOrWhiteSpace(value), $"ko.json key '{key}' is empty.");
    }

    [Fact]
    public void EnAndKo_HaveMatchingFormatPlaceholders()
    {
        var en = Loc.LoadDictionary("en");
        var ko = Loc.LoadDictionary("ko");

        foreach (var (key, enValue) in en)
        {
            var koValue = ko[key];
            var enPlaceholders = ExtractPlaceholders(enValue);
            var koPlaceholders = ExtractPlaceholders(koValue);
            Assert.True(
                enPlaceholders.SetEquals(koPlaceholders),
                $"Placeholder mismatch for '{key}': en=[{string.Join(',', enPlaceholders)}], ko=[{string.Join(',', koPlaceholders)}].");
        }
    }

    [Theory]
    [InlineData("ko", "ko")]
    [InlineData("ko-KR", "ko")]
    [InlineData("Korean", "ko")]
    [InlineData("en", "en")]
    [InlineData("en-US", "en")]
    [InlineData("ja", "en")]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    public void NormalizeLanguageCode_MapsKoreanAndFallsBackToEnglish(string? input, string expected)
    {
        Assert.Equal(expected, Loc.NormalizeLanguageCode(input));
    }

    private static HashSet<string> ExtractPlaceholders(string text)
    {
        var set = new HashSet<string>();
        foreach (Match match in PlaceholderRegex().Matches(text))
            set.Add(match.Groups[1].Value);
        return set;
    }
}
