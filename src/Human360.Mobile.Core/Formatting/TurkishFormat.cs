using System.Globalization;
using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Formatting;

/// <summary>Turkish labels, numbers and times. Mirrors the web client's format.ts.</summary>
public static class TurkishFormat
{
    private static readonly string[] MonthAbbreviations =
        ["Oca", "Şub", "Mar", "Nis", "May", "Haz", "Tem", "Ağu", "Eyl", "Eki", "Kas", "Ara"];

    /// <summary>
    /// 37.5 with 1 decimal -> "37,5". Formats with the invariant culture and swaps the dot for a comma,
    /// so the result does not depend on the device having tr-TR culture data.
    /// </summary>
    public static string Number(decimal value, int decimals) =>
        value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            .Replace('.', ',');

    /// <summary>Limit text for input messages: "30" for a whole number, otherwise the type's decimals ("36,5").</summary>
    public static string Limit(decimal value, int decimals) =>
        Number(value, value % 1 == 0 ? 0 : decimals);

    /// <summary>"60–100 bpm", "36,0–37,5 °C".</summary>
    public static string Range(decimal min, decimal max, int decimals, string unit) =>
        $"{Number(min, decimals)}–{Number(max, decimals)} {unit}";

    /// <summary>"118", "128/84" for blood pressure (no unit).</summary>
    public static string Value(decimal value, decimal? secondaryValue, int decimals) =>
        secondaryValue is { } s ? $"{Number(value, decimals)}/{Number(s, decimals)}" : Number(value, decimals);

    /// <summary>"Genel durum" is optional (D51): null reads "belirtilmedi".</summary>
    public const string HealthNotGiven = "belirtilmedi";

    public static string HealthLabel(HealthStatus? status) => status switch
    {
        null => HealthNotGiven,
        HealthStatus.Good => "İyi",
        HealthStatus.Fair => "Orta",
        HealthStatus.Poor => "Kötü",
        _ => status.Value.ToString(),
    };

    /// <summary>"Bugün 09:42", "Dün 18:10", "21 Kas 08:05", "3 Ara 2025 08:05", shown in <paramref name="zone"/>.</summary>
    public static string When(DateTimeOffset measuredAt, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(measuredAt, zone);
        var localNow = TimeZoneInfo.ConvertTime(now, zone);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);

        var dayDiff = (localNow.Date - local.Date).Days;
        if (dayDiff == 0) return $"Bugün {time}";
        if (dayDiff == 1) return $"Dün {time}";

        var date = $"{local.Day} {MonthAbbreviations[local.Month - 1]}";
        return local.Year == localNow.Year ? $"{date} {time}" : $"{date} {local.Year} {time}";
    }

    /// <summary>"21 Kas 2026 08:05": unambiguous timestamp for tooltips or detail text.</summary>
    public static string Full(DateTimeOffset measuredAt, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(measuredAt, zone);
        return $"{local.Day} {MonthAbbreviations[local.Month - 1]} {local.Year} "
            + local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>"4 Ara": day and month, for chart ticks.</summary>
    public static string DayMonth(DateTime date) => $"{date.Day} {MonthAbbreviations[date.Month - 1]}";

    private const string BackVowels = "aıouAIOU";
    private const string FrontVowels = "eiöüEİÖÜ";

    /// <summary>
    /// Dative suffix after an apostrophe, by the last vowel of the last word: "Hasan Kaya" -> "Kaya'ya", "Ayşe" -> "Ayşe'ye",
    /// "Hasan" -> "Hasan'a", "Mehmet" -> "Mehmet'e". Used in "Telefonu {ad}'a verin".
    /// </summary>
    public static string Dative(string name)
    {
        var word = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        if (word.Length == 0) return string.Empty;
        var back = true;
        for (var i = word.Length - 1; i >= 0; i--)
        {
            if (BackVowels.Contains(word[i])) { back = true; break; }
            if (FrontVowels.Contains(word[i])) { back = false; break; }
        }
        var endsInVowel = BackVowels.Contains(word[^1]) || FrontVowels.Contains(word[^1]);
        return $"{word}'{(endsInVowel ? "y" : string.Empty)}{(back ? "a" : "e")}";
    }
}
