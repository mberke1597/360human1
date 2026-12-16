using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>
/// The "Kaydedildi" screen (design 10): what was saved and where it sits against the example range. The flag is word + icon
/// (<see cref="FlagText"/>); it says nothing about what the value means.
/// </summary>
public sealed class SavedResult
{
    public const string Disclaimer = "Bir değer aralığın dışında kalırsa ▲ üstünde ya da ▼ altında diye yazarız. Bu bir teşhis değildir.";

    public string TypeName { get; private init; } = string.Empty;

    /// <summary>"128/82", no unit.</summary>
    public string ValueText { get; private init; } = string.Empty;

    public string Unit { get; private init; } = string.Empty;

    /// <summary>"Bugün 09:40".</summary>
    public string WhenText { get; private init; } = string.Empty;

    public bool IsOutOfRange { get; private init; }

    public bool IsInRange => !IsOutOfRange;

    /// <summary>"Belirlenen aralıkta", or the direction ("▲ Yüksek", "Büyük ▲ Yüksek"...).</summary>
    public string FlagText { get; private init; } = string.Empty;

    /// <summary>"Genel durum: İyi" or "Genel durum: belirtilmedi".</summary>
    public string HealthText { get; private init; } = string.Empty;

    public string AccessibleDescription { get; private init; } = string.Empty;

    public static SavedResult Create(Measurement saved, MeasurementTypeInfo? info, DateTimeOffset now, TimeZoneInfo zone)
    {
        var decimals = info?.Decimals ?? (saved.Value % 1 == 0 ? 0 : 1);
        var name = info?.DisplayName ?? saved.Type.ToString();
        var value = TurkishFormat.Value(saved.Value, saved.SecondaryValue, decimals);
        var when = TurkishFormat.When(saved.MeasuredAt, now, zone);
        var flag = saved.IsOutOfRange
            ? RangeCheck.DirectionText(info, saved.Value, saved.SecondaryValue, true) ?? "Aralık dışı"
            : "Belirlenen aralıkta";
        var spoken = saved.IsOutOfRange
            ? "Aralık dışı: " + (RangeCheck.SpokenDirectionText(info, saved.Value, saved.SecondaryValue, true) ?? "")
            : "Belirlenen aralıkta";
        var health = $"Genel durum: {TurkishFormat.HealthLabel(saved.HealthStatus)}";
        return new SavedResult
        {
            TypeName = name,
            ValueText = value,
            Unit = saved.Unit,
            WhenText = when,
            IsOutOfRange = saved.IsOutOfRange,
            FlagText = flag,
            HealthText = health,
            AccessibleDescription =
                $"Kaydedildi. {name}, {value.Replace("/", " bölü ", StringComparison.Ordinal)} {saved.Unit}, {when}. {spoken.TrimEnd(' ', ':')}. {health}. Bu bir teşhis değildir.",
        };
    }
}
