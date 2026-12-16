using System.Text.Json.Serialization;

namespace Human360.Mobile.Core.Api;

/// <summary>GET /api/elders/{id}, PATCH /api/elders/{id}. <c>birthDate</c> and <c>age</c> are omitted by the server when unknown.</summary>
public sealed record Elder(int Id, string FullName, DateOnly? BirthDate, int? Age)
{
    /// <summary>"78 yaş"; empty when the age is unknown.</summary>
    [JsonIgnore]
    public string AgeText => Age is { } age ? $"{age} yaş" : string.Empty;
}
