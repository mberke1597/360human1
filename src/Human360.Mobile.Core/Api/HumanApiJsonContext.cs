using System.Text.Json;
using System.Text.Json.Serialization;

namespace Human360.Mobile.Core.Api;

/// <summary>
/// Source-generated JSON metadata for every type the API client reads or writes. Keeps the Release (trimmed)
/// Android build free of reflection-based serialization (IL2026/IL3050).
/// Add a [JsonSerializable] entry here when a new type goes through <see cref="HumanApiClient"/>.
/// </summary>
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    UseStringEnumConverter = true,
    Converters = new[] { typeof(UtcDateTimeOffsetConverter) })]
[JsonSerializable(typeof(Elder))]
[JsonSerializable(typeof(ElderListItem))]
[JsonSerializable(typeof(IReadOnlyList<ElderListItem>))]
[JsonSerializable(typeof(CreateElderRequest))]
[JsonSerializable(typeof(RenameElderBody))]
[JsonSerializable(typeof(Notice))]
[JsonSerializable(typeof(RecordConsentRequest))]
[JsonSerializable(typeof(ConsentRecord))]
[JsonSerializable(typeof(IReadOnlyList<ConsentRecord>))]
[JsonSerializable(typeof(Measurement))]
[JsonSerializable(typeof(AddMeasurementRequest))]
[JsonSerializable(typeof(IReadOnlyList<Measurement>))]
[JsonSerializable(typeof(IReadOnlyList<MeasurementTypeInfo>))]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(ProblemResponse))]
[JsonSerializable(typeof(AuthTokens))]
[JsonSerializable(typeof(CodeRequestInfo))]
[JsonSerializable(typeof(Me))]
[JsonSerializable(typeof(AuthUser))]
[JsonSerializable(typeof(GoogleSignInBody))]
[JsonSerializable(typeof(EmailRegisterBody))]
[JsonSerializable(typeof(EmailSignInBody))]
[JsonSerializable(typeof(ProfileBody))]
[JsonSerializable(typeof(RequestCodeBody))]
[JsonSerializable(typeof(VerifyCodeBody))]
[JsonSerializable(typeof(RefreshBody))]
[JsonSerializable(typeof(Auth.StoredSession))]
internal sealed partial class HumanApiJsonContext : JsonSerializerContext
{
}

/// <summary>GET /api/health. Only <see cref="Database"/> is used.</summary>
internal sealed record HealthResponse(string? Status, string? Database);

/// <summary>RFC 7807 problem document returned with 400 responses.</summary>
internal sealed record ProblemResponse(string? Title, Dictionary<string, string[]>? Errors, string? Detail = null);
