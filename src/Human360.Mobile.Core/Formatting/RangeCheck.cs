using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Formatting;

/// <summary>
/// Normal-range and input-range checks, same semantics as api-contract.md.
/// Pass a null secondary value when the type has none.
/// </summary>
public static class RangeCheck
{
    /// <summary>True when the primary value, or (blood pressure) the secondary value, is outside its normal range.</summary>
    public static bool IsOutOfRange(MeasurementTypeInfo info, decimal value, decimal? secondaryValue) =>
        IsPrimaryOutOfRange(info, value) || IsSecondaryOutOfRange(info, secondaryValue);

    public static bool IsPrimaryOutOfRange(MeasurementTypeInfo info, decimal value) =>
        value < info.NormalMin || value > info.NormalMax;

    public static bool IsSecondaryOutOfRange(MeasurementTypeInfo info, decimal? secondaryValue) =>
        secondaryValue is { } s && info.Secondary is { } rule && (s < rule.NormalMin || s > rule.NormalMax);

    /// <summary>
    /// True when the input is accepted: primary in its input range, and the secondary value present
    /// and in range exactly when the type has one (a secondary value is rejected for other types).
    /// </summary>
    public static bool IsWithinInputRange(MeasurementTypeInfo info, decimal value, decimal? secondaryValue)
    {
        if (!IsPrimaryWithinInputRange(info, value)) return false;
        if (info.Secondary is null) return secondaryValue is null;
        return secondaryValue is { } s && IsSecondaryWithinInputRange(info, s);
    }

    public static bool IsPrimaryWithinInputRange(MeasurementTypeInfo info, decimal value) =>
        value >= info.InputMin && value <= info.InputMax;

    public static bool IsSecondaryWithinInputRange(MeasurementTypeInfo info, decimal value) =>
        info.Secondary is { } rule && value >= rule.InputMin && value <= rule.InputMax;

    /// <summary>Where a value sits against its normal range. Describes position only, not health.</summary>
    public static RangeDirection PrimaryDirection(MeasurementTypeInfo info, decimal value) =>
        Direction(value, info.NormalMin, info.NormalMax);

    /// <summary><see cref="RangeDirection.None"/> when there is no secondary value or rule.</summary>
    public static RangeDirection SecondaryDirection(MeasurementTypeInfo info, decimal? secondaryValue) =>
        secondaryValue is { } s && info.Secondary is { } rule
            ? Direction(s, rule.NormalMin, rule.NormalMax)
            : RangeDirection.None;

    /// <summary>
    /// Row text for an out-of-range reading: "▲ Yüksek", "▼ Düşük", or for blood pressure the value that is out
    /// ("Büyük ▲ Yüksek", "Küçük ▼ Düşük", or both separated by a comma). Null when nothing is out of range.
    /// Without the type rules (<paramref name="info"/> null) or when they disagree with the server's flag,
    /// falls back to "Aralık dışı" if <paramref name="serverSaysOutOfRange"/>.
    /// </summary>
    public static string? DirectionText(
        MeasurementTypeInfo? info, decimal value, decimal? secondaryValue, bool serverSaysOutOfRange) =>
        Describe(info, value, secondaryValue, serverSaysOutOfRange, withSymbols: true);

    /// <summary>
    /// Same as <see cref="DirectionText"/> without the arrows, for screen readers
    /// ("Yüksek", "Büyük değer yüksek, küçük değer düşük"): arrow glyphs are read out as symbol names.
    /// </summary>
    public static string? SpokenDirectionText(
        MeasurementTypeInfo? info, decimal value, decimal? secondaryValue, bool serverSaysOutOfRange) =>
        Describe(info, value, secondaryValue, serverSaysOutOfRange, withSymbols: false);

    private static string? Describe(
        MeasurementTypeInfo? info, decimal value, decimal? secondaryValue, bool serverSaysOutOfRange, bool withSymbols)
    {
        const string Fallback = "Aralık dışı";
        if (info is null) return serverSaysOutOfRange ? Fallback : null;

        var primary = PrimaryDirection(info, value);
        var secondary = SecondaryDirection(info, secondaryValue);
        if (primary == RangeDirection.None && secondary == RangeDirection.None)
        {
            return serverSaysOutOfRange ? Fallback : null;
        }

        if (info.Secondary is null)
        {
            return (primary, withSymbols) switch
            {
                (RangeDirection.High, true) => "▲ Yüksek",
                (RangeDirection.Low, true) => "▼ Düşük",
                (RangeDirection.High, false) => "Yüksek",
                _ => "Düşük",
            };
        }

        var parts = new List<string>(2);
        if (primary != RangeDirection.None) parts.Add(BloodPressurePart(withSymbols ? "Büyük" : "Büyük değer", primary, withSymbols));
        if (secondary != RangeDirection.None) parts.Add(BloodPressurePart(withSymbols ? "Küçük" : "küçük değer", secondary, withSymbols));
        return string.Join(", ", parts);
    }

    private static string BloodPressurePart(string name, RangeDirection direction, bool withSymbols) =>
        (direction, withSymbols) switch
        {
            (RangeDirection.High, true) => $"{name} ▲ Yüksek",
            (RangeDirection.Low, true) => $"{name} ▼ Düşük",
            (RangeDirection.High, false) => $"{name} yüksek",
            _ => $"{name} düşük",
        };

    private static RangeDirection Direction(decimal value, decimal min, decimal max) =>
        value < min ? RangeDirection.Low : value > max ? RangeDirection.High : RangeDirection.None;
}

/// <summary>Position of a value against its normal range.</summary>
public enum RangeDirection
{
    None,
    Low,
    High,
}
