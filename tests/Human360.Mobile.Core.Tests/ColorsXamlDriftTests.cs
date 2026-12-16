using System.Xml.Linq;
using Human360.Mobile.Core.Design;

namespace Human360.Mobile.Core.Tests;

/// <summary>Colors.xaml (what the app uses) and DesignTokens.Colors (what the contrast test checks) must be the same palette.</summary>
public sealed class ColorsXamlDriftTests
{
    private static readonly XNamespace Maui = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2009/xaml";

    private static string FindColorsXaml()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Human360.Mobile", "Resources", "Styles", "Colors.xaml");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Colors.xaml not found above " + AppContext.BaseDirectory);
    }

    private static Dictionary<string, string> ReadXaml() =>
        XDocument.Load(FindColorsXaml()).Root!.Elements(Maui + "Color")
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => e.Value.Trim(), StringComparer.Ordinal);

    [Fact]
    public void Colors_xaml_equals_the_design_tokens()
    {
        var xaml = ReadXaml();
        var tokens = DesignTokens.Colors.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        Assert.Equal(tokens.Keys.Order(), xaml.Keys.Order());
        foreach (var (key, hex) in tokens)
            Assert.Equal(hex, xaml[key], ignoreCase: true);
    }

    [Fact]
    public void Colors_xaml_holds_only_colour_entries()
    {
        var all = XDocument.Load(FindColorsXaml()).Root!.Elements().Count();
        Assert.Equal(ReadXaml().Count, all);
    }
}
