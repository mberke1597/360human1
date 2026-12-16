namespace Human360.Domain.Elders;

public sealed class Elder
{
    private Elder() { FullName = string.Empty; } // EF Core

    public Elder(int id, string fullName, DateOnly birthDate)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("Full name is required.", nameof(fullName));

        Id = id;
        FullName = fullName.Trim();
        BirthDate = birthDate;
    }

    public int Id { get; private set; }
    public string FullName { get; private set; }
    public DateOnly BirthDate { get; private set; }

    public int AgeOn(DateOnly today)
    {
        var age = today.Year - BirthDate.Year;
        if (BirthDate > today.AddYears(-age)) age--;
        return age;
    }
}
