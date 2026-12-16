namespace Human360.Domain.Auth;

public enum ElderRole
{
    /// <summary>Created the elder's record; full access. Family and Caregiver roles come in package P4.</summary>
    Owner,
}

/// <summary>Links a user to an elder with a role. No row, no access: every /api/elders/{id}/... call checks it.</summary>
public sealed class ElderAccess
{
    private ElderAccess() { } // EF Core

    public ElderAccess(int userId, int elderId, ElderRole role, DateTime nowUtc)
    {
        UserId = userId;
        ElderId = elderId;
        Role = role;
        CreatedAt = nowUtc;
    }

    public int Id { get; private set; }
    public int UserId { get; private set; }
    public int ElderId { get; private set; }
    public ElderRole Role { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
