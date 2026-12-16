using Human360.Application.Abstractions;
using Human360.Domain.Auth;
using Microsoft.EntityFrameworkCore;

namespace Human360.Infrastructure.Persistence;

public sealed class UserRepository(Human360DbContext db) : IUserRepository
{
    public Task<User?> GetByIdAsync(int id, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);

    public Task<User?> GetByPhoneAsync(string phoneNumber, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.PhoneNumber == phoneNumber, ct);

    public async Task<User> GetOrCreateAsync(string phoneNumber, DateTime nowUtc, CancellationToken ct = default)
    {
        var existing = await db.Users.FirstOrDefaultAsync(u => u.PhoneNumber == phoneNumber, ct);
        if (existing is not null) return existing;

        var user = new User(phoneNumber, nowUtc);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
            return user;
        }
        catch (DbUpdateException)
        {
            // A concurrent first sign-in created the same number (unique index): use that row.
            db.Entry(user).State = EntityState.Detached;
            return await db.Users.FirstAsync(u => u.PhoneNumber == phoneNumber, ct);
        }
    }

    public Task<User?> GetByEmailAsync(string email, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, ct);

    public async Task<User?> CreatePasswordUserAsync(string email, string fullName, string passwordHash, DateTime nowUtc, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(u => u.Email == email, ct)) return null;
        var user = User.FromPassword(email, fullName, passwordHash, nowUtc);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
            return user;
        }
        catch (DbUpdateException)
        {
            db.Entry(user).State = EntityState.Detached; // a concurrent registration took the address (unique index)
            return null;
        }
    }

    public async Task<User?> GetOrCreateByGoogleAsync(string sub, string email, DateTime nowUtc, CancellationToken ct = default)
    {
        var bySub = await db.Users.FirstOrDefaultAsync(u => u.GoogleSub == sub, ct);
        if (bySub is not null) return bySub; // the Google e-mail may have changed: the sub is the identity, the stored e-mail stays

        var byEmail = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (byEmail is not null)
        {
            if (byEmail.GoogleSub is not null) return null; // that address belongs to a user linked to another Google account
            if (byEmail.IsPasswordOnly)
            {
                // The password account's e-mail was never verified; the verified Google owner takes over and every session of it ends.
                foreach (var session in await db.Sessions.Where(x => x.UserId == byEmail.Id && x.RevokedAt == null).ToListAsync(ct))
                    session.Revoke(nowUtc);
            }
            byEmail.LinkGoogle(sub, email);
            try
            {
                await db.SaveChangesAsync(ct);
                return byEmail;
            }
            catch (DbUpdateException)
            {
                db.Entry(byEmail).State = EntityState.Detached;
                return await db.Users.FirstOrDefaultAsync(u => u.GoogleSub == sub, ct); // a parallel sign-in linked it
            }
        }

        var user = User.FromGoogle(sub, email, nowUtc);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
            return user;
        }
        catch (DbUpdateException)
        {
            db.Entry(user).State = EntityState.Detached;
            return await db.Users.FirstOrDefaultAsync(u => u.GoogleSub == sub, ct);
        }
    }

    public async Task<bool> UpdateProfileAsync(int id, string fullName, string contactPhone, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return false;
        user.UpdateProfile(fullName, contactPhone);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class SignInCodeRepository(Human360DbContext db) : ISignInCodeRepository
{
    public async Task AddAsync(SignInCode code, CancellationToken ct = default)
    {
        db.SignInCodes.Add(code);
        await db.SaveChangesAsync(ct);
    }

    public Task<SignInCode?> GetLatestOpenAsync(string phoneNumber, CancellationToken ct = default) =>
        db.SignInCodes.Where(c => c.Identifier == phoneNumber && c.ConsumedAt == null)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).FirstOrDefaultAsync(ct);

    public async Task<DateTime?> GetLatestCreatedAtAsync(string phoneNumber, CancellationToken ct = default)
    {
        var latest = await db.SignInCodes.AsNoTracking().Where(c => c.Identifier == phoneNumber)
            .OrderByDescending(c => c.CreatedAt).Select(c => (DateTime?)c.CreatedAt).FirstOrDefaultAsync(ct);
        return latest;
    }

    public async Task SupersedeOpenAsync(string phoneNumber, DateTime nowUtc, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var open = await db.SignInCodes.Where(c => c.Identifier == phoneNumber && c.ConsumedAt == null).ToListAsync(ct);
            if (open.Count == 0) return;
            foreach (var c in open) c.Consume(nowUtc);
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException e)
            {
                // A verify touched one of the rows meanwhile: read the rows again.
                Detach(e);
            }
        }
    }

    public async Task<bool> SaveAsync(SignInCode code, CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException e)
        {
            Detach(e);
            return false;
        }
    }

    public async Task<PhoneCodeActivity> GetActivitySinceAsync(string phoneNumber, DateTime sinceUtc, CancellationToken ct = default)
    {
        var rows = await db.SignInCodes.AsNoTracking()
            .Where(c => c.Identifier == phoneNumber && c.CreatedAt > sinceUtc)
            .Select(c => new { c.CreatedAt, c.FailedAttempts }).ToListAsync(ct);
        return new PhoneCodeActivity(rows.Count, rows.Sum(r => r.FailedAttempts), rows.Count == 0 ? null : rows.Min(r => r.CreatedAt));
    }

    public async Task<int> DeleteExpiredAsync(DateTime olderThanUtc, CancellationToken ct = default)
    {
        var old = await db.SignInCodes.Where(c => c.ExpiresAt < olderThanUtc).Take(1000).ToListAsync(ct);
        db.SignInCodes.RemoveRange(old);
        if (old.Count > 0) await db.SaveChangesAsync(ct);
        return old.Count;
    }

    internal static void Detach(DbUpdateConcurrencyException e)
    {
        foreach (var entry in e.Entries) entry.State = EntityState.Detached;
    }
}

public sealed class SessionRepository(Human360DbContext db) : ISessionRepository
{
    public async Task AddAsync(UserSession session, CancellationToken ct = default)
    {
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
    }

    public Task<UserSession?> GetByAccessHashAsync(string accessTokenHash, CancellationToken ct = default) =>
        db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.AccessTokenHash == accessTokenHash, ct);

    public Task<UserSession?> GetByRefreshHashAsync(string refreshTokenHash, CancellationToken ct = default) =>
        db.Sessions.FirstOrDefaultAsync(s => s.RefreshTokenHash == refreshTokenHash || s.PreviousRefreshTokenHash == refreshTokenHash, ct);

    public Task<UserSession?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        db.Sessions.FirstOrDefaultAsync(s => s.Id == id, ct);

    public async Task<bool> SaveAsync(UserSession session, CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException e)
        {
            SignInCodeRepository.Detach(e);
            return false;
        }
    }

    public async Task<int> DeleteEndedAsync(DateTime olderThanUtc, CancellationToken ct = default)
    {
        var old = await db.Sessions.Where(s => (s.RevokedAt != null && s.RevokedAt < olderThanUtc)
                || s.RefreshExpiresAt < olderThanUtc).Take(1000).ToListAsync(ct);
        db.Sessions.RemoveRange(old);
        if (old.Count > 0) await db.SaveChangesAsync(ct);
        return old.Count;
    }
}

public sealed class ElderAccessRepository(Human360DbContext db) : IElderAccessRepository
{
    public Task<bool> HasAccessAsync(int userId, int elderId, CancellationToken ct = default) =>
        db.ElderAccesses.AnyAsync(a => a.UserId == userId && a.ElderId == elderId, ct);

    public async Task<IReadOnlyList<ElderAccessInfo>> ListForUserAsync(int userId, CancellationToken ct = default) =>
        await db.ElderAccesses.AsNoTracking()
            .Where(a => a.UserId == userId)
            .Join(db.Elders, a => a.ElderId, e => e.Id, (a, e) => new { e.Id, e.FullName, a.Role })
            .OrderBy(x => x.Id)
            .Select(x => new ElderAccessInfo(x.Id, x.FullName, x.Role))
            .ToListAsync(ct);

    public async Task AddAsync(ElderAccess access, CancellationToken ct = default)
    {
        db.ElderAccesses.Add(access);
        await db.SaveChangesAsync(ct);
    }
}
