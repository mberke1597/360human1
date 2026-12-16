namespace Human360.Domain.Auth;

/// <summary>A person who signs in. Identified by a phone number (E.164, see <see cref="PhoneNumber"/>); no password.</summary>
public sealed class User
{
    private User() { PhoneNumber = string.Empty; } // EF Core

    public User(string phoneNumber, DateTime createdAtUtc)
    {
        if (Auth.PhoneNumber.Normalise(phoneNumber) != phoneNumber)
            throw new ArgumentException("Phone number must be normalised E.164.", nameof(phoneNumber));
        PhoneNumber = phoneNumber;
        CreatedAt = createdAtUtc;
    }

    public int Id { get; private set; }
    public string PhoneNumber { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
