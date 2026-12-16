using System.Text.Json;

namespace Human360.Mobile.Core.Api;

/// <summary>The one JSON configuration for all requests: web defaults (camelCase), enums as strings, UTC dates.</summary>
public static class HumanApiJson
{
    /// <summary>Options backed by <see cref="HumanApiJsonContext"/> (no reflection).</summary>
    public static JsonSerializerOptions Options => HumanApiJsonContext.Default.Options;
}
