namespace Human360.Domain.Auth;

/// <summary>
/// A one-time sign-in code sent to a phone number or an e-mail address (<see cref="Kind"/>). Only a keyed hash of the code is stored. It expires after
/// <see cref="Lifetime"/> and locks after <see cref="MaxAttempts"/> wrong guesses; a correct guess consumes it.
/// </summary>
public sealed class SignInCode
{
    public const int Length = 6;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public const int MaxAttempts = 5;

    private SignInCode() { Identifier = string.Empty; CodeHash = string.Empty; } // EF Core

    public SignInCode(string phoneNumber, string codeHash, DateTime nowUtc)
        : this(SignInIdentifierKind.Phone, phoneNumber, codeHash, nowUtc) { }

    public SignInCode(SignInIdentifierKind kind, string identifier, string codeHash, DateTime nowUtc)
    {
        Kind = kind;
        Identifier = identifier;
        CodeHash = codeHash;
        CreatedAt = nowUtc;
        ExpiresAt = nowUtc + Lifetime;
    }

    public int Id { get; private set; }
    public SignInIdentifierKind Kind { get; private set; }

    /// <summary>Normalised E.164 phone number or lower-case e-mail address (the two never overlap).</summary>
    public string Identifier { get; private set; }
    public string CodeHash { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public int FailedAttempts { get; private set; }
    public DateTime? ConsumedAt { get; private set; }

    /// <summary>
    /// Optimistic concurrency token, bumped on every change. Two parallel verifies that read the same row cannot both
    /// save: the second gets a concurrency conflict instead of silently overwriting the first (attempt counter, consume).
    /// </summary>
    public int Version { get; private set; }

    public bool IsExpired(DateTime nowUtc) => nowUtc >= ExpiresAt;
    public bool IsLocked => FailedAttempts >= MaxAttempts;
    public bool IsUsable(DateTime nowUtc) => ConsumedAt is null && !IsExpired(nowUtc) && !IsLocked;

    public void RegisterFailure()
    {
        FailedAttempts++;
        Version++;
    }

    public void Consume(DateTime nowUtc)
    {
        ConsumedAt = nowUtc;
        Version++;
    }
}

public enum SignInIdentifierKind
{
    Phone,
    Email
}
