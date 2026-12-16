namespace Human360.Domain.Elders;

public sealed class Elder
{
    public const int NameMaxLength = 200;

    private Elder() { FullName = string.Empty; } // EF Core

    /// <summary>An elder with a known birth date (the demo seed).</summary>
    public Elder(int id, string fullName, DateOnly birthDate)
    {
        Id = id;
        FullName = ValidName(fullName);
        BirthDate = birthDate;
        BirthYear = birthDate.Year;
    }

    private Elder(string fullName, int? birthYear)
    {
        FullName = ValidName(fullName);
        BirthYear = birthYear;
    }

    /// <summary>A new elder entered by a caregiver; the id is assigned by the database. Birth year is optional.</summary>
    public static Elder Create(string fullName, int? birthYear) => new(fullName, birthYear);

    public int Id { get; private set; }
    public string FullName { get; private set; }
    public DateOnly? BirthDate { get; private set; }
    public int? BirthYear { get; private set; }

    public void Rename(string fullName) => FullName = ValidName(fullName);

    /// <summary>Age in whole years: exact from the birth date, else from the birth year alone, else null.</summary>
    public int? AgeOn(DateOnly today)
    {
        if (BirthDate is { } date)
        {
            var age = today.Year - date.Year;
            if (date > today.AddYears(-age)) age--;
            return age;
        }
        return BirthYear is { } year ? today.Year - year : null;
    }

    private static string ValidName(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("Full name is required.", nameof(fullName));
        return fullName.Trim();
    }
}
