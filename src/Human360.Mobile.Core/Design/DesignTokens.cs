namespace Human360.Mobile.Core.Design;

/// <summary>Where a colour pair is used, which decides the WCAG 2.x contrast it must reach.</summary>
public enum ContrastKind
{
    /// <summary>Text below 24 px regular / 18.66 px bold: 4.5:1.</summary>
    NormalText,

    /// <summary>Text of at least 24 px, or at least 18.66 px (14 pt) in bold (weight 700): 3:1.</summary>
    LargeText,

    /// <summary>Icons and the edges of controls that must be seen to be used: 3:1.</summary>
    UiShape,
}

/// <summary>One foreground/background pair the app really uses. Names are keys of <see cref="DesignTokens.Colors"/>.</summary>
public sealed record ContrastPair(string Foreground, string Background, ContrastKind Kind, string Where)
{
    public double Required => Kind == ContrastKind.NormalText ? 4.5 : 3.0;
}

/// <summary>
/// The colour tokens of the new design (D28, ADR-002 2A.5). <c>src/Human360.Mobile/Resources/Styles/Colors.xaml</c> holds
/// the same values for the XAML; a test fails when the two drift apart. The app is Light only for now (App.xaml.cs):
/// there are no dark tokens yet, and the review (Y8) found that the amber needs a lighter shade on dark backgrounds.
/// </summary>
public static class DesignTokens
{
    /// <summary>Token name (the XAML resource key) to hex value.</summary>
    public static IReadOnlyDictionary<string, string> Colors { get; } = new Dictionary<string, string>
    {
        // Coral is for fills and large or bold elements only: white on it is 3.34:1, so it is never body text.
        ["Coral"] = "#E0694B",
        ["CoralText"] = "#B5472D",
        ["Peach"] = "#FFF4EE",
        ["PeachStrong"] = "#FFE3D6",
        ["Border"] = "#F1D9CD",
        ["Ink"] = "#2A211D",
        ["Secondary"] = "#6B5A52",
        ["InRange"] = "#1F6B50",
        ["InRangeBg"] = "#E6F4EE",
        ["OutOfRange"] = "#8A4B00",
        ["OutOfRangeBg"] = "#FFF1D6",
        ["Surface"] = "#FFFFFF",
    };

    /// <summary>
    /// Every pair of text/icon colour on a background that the styles and pages use. Add a pair here when you use a new one:
    /// the contrast test checks them all. <c>Border</c> (1.35:1 on white) is only a decorative card outline, never an
    /// edge a control depends on, so it is not listed; controls use <c>Secondary</c> or <c>CoralText</c> strokes.
    /// </summary>
    public static IReadOnlyList<ContrastPair> UsedPairs { get; } =
    [
        new("Ink", "Surface", ContrastKind.NormalText, "body text, page"),
        new("Ink", "Peach", ContrastKind.NormalText, "text on cards and tiles"),
        new("Ink", "PeachStrong", ContrastKind.NormalText, "text on pressed or strong surfaces"),
        new("Secondary", "Surface", ContrastKind.NormalText, "captions, placeholders, disclaimer, unselected tab"),
        new("Secondary", "Peach", ContrastKind.NormalText, "captions on cards"),
        new("Secondary", "PeachStrong", ContrastKind.NormalText, "disabled button text"),
        new("CoralText", "Surface", ContrastKind.NormalText, "coloured text and secondary button on white; selected tab"),
        new("CoralText", "Peach", ContrastKind.NormalText, "coloured text on cards; pressed secondary button"),
        new("Surface", "CoralText", ContrastKind.NormalText, "selected choice tile; pressed primary button"),
        new("Surface", "Coral", ContrastKind.LargeText, "primary button: Figtree Bold 20"),
        new("Surface", "Ink", ContrastKind.NormalText, "developer badge"),
        new("InRange", "InRangeBg", ContrastKind.NormalText, "in-range chip"),
        new("InRange", "Surface", ContrastKind.NormalText, "saved message"),
        new("OutOfRange", "OutOfRangeBg", ContrastKind.NormalText, "out-of-range chip"),
        new("OutOfRange", "Surface", ContrastKind.NormalText, "range warning text"),
        new("OutOfRange", "Peach", ContrastKind.NormalText, "range warning text on cards"),
        new("Coral", "Surface", ContrastKind.UiShape, "primary button edge, busy indicator"),
        new("Secondary", "Surface", ContrastKind.UiShape, "field and tile outlines"),
        new("CoralText", "Surface", ContrastKind.UiShape, "selected outline, secondary button border"),
        new("OutOfRange", "Peach", ContrastKind.UiShape, "out-of-range bar on a card"),
    ];
}

/// <summary>WCAG 2.x relative luminance and contrast ratio.</summary>
public static class Wcag
{
    public static double Contrast(string hexA, string hexB)
    {
        var a = Luminance(hexA);
        var b = Luminance(hexB);
        var (lighter, darker) = a >= b ? (a, b) : (b, a);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static double Luminance(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6) throw new FormatException($"Expected #RRGGBB, got '{hex}'.");
        double Channel(int start)
        {
            var c = Convert.ToInt32(h.Substring(start, 2), 16) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }
}
