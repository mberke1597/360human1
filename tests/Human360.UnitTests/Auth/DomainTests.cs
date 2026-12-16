using Human360.Domain.Auth;

namespace Human360.UnitTests.Auth;

public class PhoneNumberTests
{
    [Theory]
    [InlineData("+90 555 000 00 00", "+905550000000")]
    [InlineData("0555 000 00 00", "+905550000000")]
    [InlineData("0(555) 000-00-00", "+905550000000")]
    [InlineData("555 000 00 00", "+905550000000")]
    [InlineData("905550000000", "+905550000000")]
    [InlineData("00905550000000", "+905550000000")]
    [InlineData("  +905321234567 ", "+905321234567")]
    public void Turkish_mobile_numbers_are_normalised_to_E164(string input, string expected) =>
        Assert.Equal(expected, PhoneNumber.Normalise(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("0212 555 00 00")]        // landline
    [InlineData("+44 7700 900123")]       // not Turkish
    [InlineData("+90 555 000 00")]        // too short
    [InlineData("+90 555 000 00 000")]    // too long
    [InlineData("555+000 00 00")]         // plus inside
    [InlineData("0555 000 00 0a")]
    public void Anything_else_is_rejected(string? input) => Assert.Null(PhoneNumber.Normalise(input));

    [Fact]
    public void Demo_number_is_normalised_and_formats_for_display()
    {
        Assert.Equal(PhoneNumber.Demo, PhoneNumber.Normalise(PhoneNumber.Demo));
        Assert.Equal("+90 555 000 00 00", PhoneNumber.Format(PhoneNumber.Demo));
    }

    [Fact]
    public void User_requires_a_normalised_number() =>
        Assert.Throws<ArgumentException>(() => new User("0555 000 00 00", DateTime.UtcNow));
}

public class SignInCodeTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Code_is_usable_for_five_minutes_then_expires()
    {
        var code = new SignInCode(PhoneNumber.Demo, "hash", Now);
        Assert.True(code.IsUsable(Now.AddMinutes(4).AddSeconds(59)));
        Assert.False(code.IsUsable(Now.AddMinutes(5)));
        Assert.True(code.IsExpired(Now.AddMinutes(5)));
    }

    [Fact]
    public void Code_locks_after_five_failures()
    {
        var code = new SignInCode(PhoneNumber.Demo, "hash", Now);
        for (var i = 0; i < SignInCode.MaxAttempts - 1; i++) code.RegisterFailure();
        Assert.False(code.IsLocked);
        code.RegisterFailure();
        Assert.True(code.IsLocked);
        Assert.False(code.IsUsable(Now));
    }

    [Fact]
    public void Consumed_code_is_not_usable()
    {
        var code = new SignInCode(PhoneNumber.Demo, "hash", Now);
        code.Consume(Now);
        Assert.False(code.IsUsable(Now));
    }
}

public class UserSessionTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Access_token_lasts_15_minutes_and_refresh_30_days()
    {
        var s = new UserSession(1, "a1", "r1", Now);
        Assert.True(s.AccessIsValid(Now.AddMinutes(14)));
        Assert.False(s.AccessIsValid(Now.AddMinutes(15)));
        Assert.True(s.RefreshIsValid(Now.AddDays(29)));
        Assert.False(s.RefreshIsValid(Now.AddDays(30)));
    }

    [Fact]
    public void Rotate_replaces_both_hashes_and_remembers_the_previous_refresh_hash()
    {
        var s = new UserSession(1, "a1", "r1", Now);
        s.Rotate("a2", "r2", Now.AddMinutes(10));
        Assert.Equal("a2", s.AccessTokenHash);
        Assert.Equal("r2", s.RefreshTokenHash);
        Assert.Equal("r1", s.PreviousRefreshTokenHash);
        s.Rotate("a3", "r3", Now.AddMinutes(20));
        Assert.Equal("r2", s.PreviousRefreshTokenHash);
    }

    [Fact]
    public void Revoked_session_accepts_neither_token()
    {
        var s = new UserSession(1, "a1", "r1", Now);
        s.Revoke(Now);
        Assert.False(s.AccessIsValid(Now));
        Assert.False(s.RefreshIsValid(Now));
    }
}
