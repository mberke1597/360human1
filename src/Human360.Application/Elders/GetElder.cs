using Human360.Application.Abstractions;
using Human360.Application.Common;

namespace Human360.Application.Elders;

public sealed record ElderDto(int Id, string FullName, DateOnly BirthDate, int Age);

public sealed class GetElder(IElderRepository elders, TimeProvider clock)
{
    public async Task<Result<ElderDto>> ExecuteAsync(int id, CancellationToken ct = default)
    {
        var elder = await elders.GetByIdAsync(id, ct);
        if (elder is null) return Result<ElderDto>.NotFound(Messages.ElderNotFound(id));

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return Result<ElderDto>.Ok(new ElderDto(elder.Id, elder.FullName, elder.BirthDate, elder.AgeOn(today)));
    }
}
