namespace Human360.Domain.Auth;

/// <summary>
/// A person who signs in. Identified by a Google account (<see cref="GoogleSub"/>), a verified e-mail address, or (development only)
/// a verified phone number (E.164, see <see cref="Auth.PhoneNumber"/>), or an e-mail address plus password (the address is NOT verified; see <see cref="LinkGoogle"/>). A user can have several of these.
/// <see cref="ContactPhone"/> is what the person typed in the profile: unverified, never used to sign in.
/// </summary>
public sealed class User
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 100;

    private User() { } // EF Core

    public User(string phoneNumber, DateTime createdAtUtc)
    {
        if (Auth.PhoneNumber.Normalise(phoneNumber) != phoneNumber)
            throw new ArgumentException("Phone number must be normalised E.164.", nameof(phoneNumber));
        PhoneNumber = phoneNumber;
        CreatedAt = createdAtUtc;
    }

    private User(DateTime createdAtUtc) => CreatedAt = createdAtUtc;

    public static User FromEmail(string email, DateTime createdAtUtc)
    {
        if (EmailAddress.Normalise(email) != email) throw new ArgumentException("E-mail must be normalised.", nameof(email));
        return new User(createdAtUtc) { Email = email };
    }

    /// <summary>A password account. The e-mail is unverified until the same address signs in with Google.</summary>
    public static User FromPassword(string email, string fullName, string passwordHash, DateTime createdAtUtc)
    {
        if (EmailAddress.Normalise(email) != email) throw new ArgumentException("E-mail must be normalised.", nameof(email));
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        return new User(createdAtUtc) { Email = email, FullName = fullName, PasswordHash = passwordHash, PasswordUpdatedAt = createdAtUtc };
    }

    public static User FromGoogle(string sub, string? email, DateTime createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(sub)) throw new ArgumentException("Google subject is required.", nameof(sub));
        return new User(createdAtUtc) { GoogleSub = sub, Email = email };
    }

    public int Id { get; private set; }

    /// <summary>Verified sign-in phone (development phone+code sign-in). Null for Google/e-mail users.</summary>
    public string? PhoneNumber { get; private set; }
    public string? Email { get; private set; }
    public string? GoogleSub { get; private set; }
    public string? FullName { get; private set; }

    /// <summary>Phone typed in the profile. Unverified contact data.</summary>
    public string? ContactPhone { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>"pbkdf2-sha256$iterations$salt$hash" or null (no password sign-in). Never sent to a client.</summary>
    public string? PasswordHash { get; private set; }
    public DateTime? PasswordUpdatedAt { get; private set; }

    /// <summary>True for an account that can sign in with a password and has no Google account: its e-mail is unverified.</summary>
    public bool IsPasswordOnly => PasswordHash is not null && GoogleSub is null;

    public bool ProfileComplete => !string.IsNullOrWhiteSpace(FullName) && !string.IsNullOrWhiteSpace(ContactPhone);

    /// <summary>Links the Google account (verified e-mail) and removes any password: the Google owner wins over whoever registered the address with a password.</summary>
    public void LinkGoogle(string sub, string? email)
    {
        GoogleSub = sub;
        if (Email is null) Email = email;
        PasswordHash = null;
        PasswordUpdatedAt = null;
    }

    public void SetEmail(string email) => Email = email;

    /// <summary>Both values must already be validated (<see cref="Auth.PhoneNumber.Normalise"/>, trimmed name).</summary>
    public void UpdateProfile(string fullName, string contactPhone)
    {
        FullName = fullName;
        ContactPhone = contactPhone;
    }
}
