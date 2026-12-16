using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Application.Consents;
using Human360.Domain.Auth;
using Human360.Domain.Elders;

namespace Human360.Application.Elders;

public sealed record CreateElderRequest(string? DisplayName, int? BirthYear);
public sealed record RenameElderRequest(string? DisplayName);

/// <summary>Elder in the signed-in user's list. ConsentStatus: None, Active or Withdrawn.</summary>
public sealed record ElderListItemDto(int Id, string DisplayName, int? BirthYear, string Role, string ConsentStatus);

internal static class ElderValidation
{
    public static void Name(string? name, ValidationErrors errors)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed)) errors.Add("displayName", "Ad yazılmalıdır.");
        else if (trimmed.Length > Elder.NameMaxLength) errors.Add("displayName", $"Ad en fazla {Elder.NameMaxLength} karakter olabilir.");
    }
}

public sealed class CreateElder(IElderRepository elders, IElderAccessRepository access, TimeProvider clock)
{
    /// <summary>Most people one user may own; stops runaway creation (S7).</summary>
    public const int MaxEldersPerUser = 20;

    public async Task<Result<ElderListItemDto>> ExecuteAsync(int userId, CreateElderRequest? request, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        if (request is null)
        {
            errors.Add("body", "İstek gövdesi boş olamaz.");
            return Result<ElderListItemDto>.Invalid(errors.ToDictionary());
        }
        ElderValidation.Name(request.DisplayName, errors);
        var now = clock.GetUtcNow().UtcDateTime;
        if (request.BirthYear is { } y && (y < 1900 || y > now.Year))
            errors.Add("birthYear", $"Doğum yılı 1900 ile {now.Year} arasında olmalıdır.");
        if (errors.Any) return Result<ElderListItemDto>.Invalid(errors.ToDictionary());

        if ((await access.ListForUserAsync(userId, ct)).Count(a => a.Role == ElderRole.Owner) >= MaxEldersPerUser)
        {
            errors.Add("body", $"En fazla {MaxEldersPerUser} kişi ekleyebilirsiniz.");
            return Result<ElderListItemDto>.Invalid(errors.ToDictionary());
        }

        var elder = Elder.Create(request.DisplayName!, request.BirthYear);
        await elders.AddWithOwnerAsync(elder, new ElderAccess(userId, 0, ElderRole.Owner, now), ct);
        return Result<ElderListItemDto>.Ok(new ElderListItemDto(elder.Id, elder.FullName, elder.BirthYear, ElderRole.Owner.ToString(), ConsentState.None));
    }
}

public sealed class ListElders(IElderAccessRepository access, IConsentRepository consents, IElderRepository elders)
{
    public async Task<Result<IReadOnlyList<ElderListItemDto>>> ExecuteAsync(int userId, CancellationToken ct = default)
    {
        var mine = await access.ListForUserAsync(userId, ct);
        var all = await consents.ListByEldersAsync(mine.Select(a => a.ElderId).ToList(), ct);
        var items = new List<ElderListItemDto>();
        foreach (var a in mine)
        {
            var elder = await elders.GetByIdAsync(a.ElderId, ct);
            items.Add(new ElderListItemDto(a.ElderId, a.ElderName, elder?.BirthYear, a.Role.ToString(),
                ConsentState.Of(all.Where(c => c.ElderId == a.ElderId))));
        }
        return Result<IReadOnlyList<ElderListItemDto>>.Ok(items);
    }
}

public sealed class RenameElder(IElderRepository elders, TimeProvider clock)
{
    public async Task<Result<ElderDto>> ExecuteAsync(int elderId, RenameElderRequest? request, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        if (request is null) errors.Add("body", "İstek gövdesi boş olamaz.");
        else ElderValidation.Name(request.DisplayName, errors);
        if (errors.Any) return Result<ElderDto>.Invalid(errors.ToDictionary());

        if (!await elders.RenameAsync(elderId, request!.DisplayName!.Trim(), ct))
            return Result<ElderDto>.NotFound(Messages.ElderNotFound(elderId));
        var elder = (await elders.GetByIdAsync(elderId, ct))!;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return Result<ElderDto>.Ok(new ElderDto(elder.Id, elder.FullName, elder.BirthDate, elder.AgeOn(today), elder.BirthYear));
    }
}
