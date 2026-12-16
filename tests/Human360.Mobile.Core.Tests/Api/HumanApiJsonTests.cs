using System.Text.Json;
using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Tests.Api;

public sealed class HumanApiJsonTests
{
    [Fact]
    public void Measurement_round_trips_every_enum_value_and_a_DateTimeOffset()
    {
        var measuredAt = new DateTimeOffset(2026, 11, 23, 9, 42, 0, TimeSpan.Zero);

        foreach (var type in Enum.GetValues<MeasurementType>())
        {
            foreach (var status in Enum.GetValues<HealthStatus>())
            {
                var original = new Measurement(
                    Id: 7, ElderId: 1, Type: type, Value: 120.5m, SecondaryValue: 80m, Unit: "mmHg",
                    HealthStatus: status, Note: "not", MeasuredAt: measuredAt, IsOutOfRange: false);

                var json = JsonSerializer.Serialize(original, HumanApiJson.Options);
                var back = JsonSerializer.Deserialize<Measurement>(json, HumanApiJson.Options);

                Assert.Equal(original, back);
                Assert.Contains($"\"type\":\"{type}\"", json);
                Assert.Contains($"\"healthStatus\":\"{status}\"", json);
                Assert.Contains("\"measuredAt\":\"2026-11-23T09:42:00Z\"", json);
            }
        }
    }
}

public class AuthTokensToStringTests
{
    [Fact]
    public void ToString_never_prints_the_tokens()
    {
        var tokens = new AuthTokens("h360_ACCESS-SECRET", DateTimeOffset.UnixEpoch, "h360_REFRESH-SECRET", DateTimeOffset.UnixEpoch, AuthUser.ForPhone(7, "+905550000000"));
        var text = tokens.ToString();
        Assert.DoesNotContain("ACCESS-SECRET", text);
        Assert.DoesNotContain("REFRESH-SECRET", text);
        Assert.DoesNotContain("905550000000", text);
        Assert.Contains("hidden", text);
        Assert.DoesNotContain("SECRET", $"{tokens}");
    }
}
