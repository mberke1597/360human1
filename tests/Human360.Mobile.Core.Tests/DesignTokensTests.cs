using System.Text.RegularExpressions;
using Human360.Mobile.Core.Design;

namespace Human360.Mobile.Core.Tests;

public sealed class DesignTokensTests
{
    public static TheoryData<string> PairIndexes()
    {
        var data = new TheoryData<string>();
        foreach (var p in DesignTokens.UsedPairs) data.Add($"{p.Foreground}|{p.Background}|{p.Kind}|{p.Where}");
        return data;
    }

    [Theory]
    [MemberData(nameof(PairIndexes))]
    public void Every_used_pair_reaches_its_wcag_ratio(string key)
    {
        var parts = key.Split('|');
        var pair = DesignTokens.UsedPairs.Single(p =>
            p.Foreground == parts[0] && p.Background == parts[1] && p.Kind.ToString() == parts[2] && p.Where == parts[3]);

        var ratio = Wcag.Contrast(DesignTokens.Colors[pair.Foreground], DesignTokens.Colors[pair.Background]);

        Assert.True(ratio >= pair.Required, $"{pair.Foreground} on {pair.Background} ({pair.Where}) is {ratio:0.00}:1, needs {pair.Required}:1.");
    }

    [Fact]
    public void Used_pairs_only_name_known_tokens_and_hex_values_are_valid()
    {
        foreach (var p in DesignTokens.UsedPairs)
        {
            Assert.True(DesignTokens.Colors.ContainsKey(p.Foreground), p.Foreground);
            Assert.True(DesignTokens.Colors.ContainsKey(p.Background), p.Background);
        }

        foreach (var hex in DesignTokens.Colors.Values) Assert.Matches("^#[0-9A-F]{6}$", hex);
    }

    [Fact]
    public void Coral_is_never_used_as_normal_text()
    {
        Assert.DoesNotContain(DesignTokens.UsedPairs,
            p => p.Foreground == "Coral" && p.Kind == ContrastKind.NormalText);
    }

    [Fact]
    public void Wcag_reference_values()
    {
        Assert.Equal(21.0, Wcag.Contrast("#000000", "#FFFFFF"), 1);
        Assert.Equal(1.0, Wcag.Contrast("#FFFFFF", "#FFFFFF"), 3);
        Assert.Throws<FormatException>(() => Wcag.Luminance("#FFF"));
    }
}
