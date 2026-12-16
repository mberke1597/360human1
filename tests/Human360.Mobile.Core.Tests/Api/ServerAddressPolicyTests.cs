using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Tests.Api;

/// <summary>Pentest M3/M4: Release uses only the https build-time address; Debug keeps the developer's choices.</summary>
public class ServerAddressPolicyTests
{
    private static readonly ServerAddressPolicy Debug = new(IsDebug: true, ApiOptions.EmulatorBaseUrl);
    private static readonly ServerAddressPolicy Release = new(IsDebug: false, "https://api.360human.invalid/");

    [Theory]
    [InlineData("http://192.168.1.20:5080", "http://192.168.1.20:5080/")]
    [InlineData("  https://example.org/api ", "https://example.org/api/")]
    [InlineData("http://10.0.2.2:5080/", "http://10.0.2.2:5080/")]
    public void Debug_accepts_http_and_https_and_adds_the_trailing_slash(string input, string expected)
    {
        Assert.True(Debug.TryNormalise(input, out var normalised, out var error));
        Assert.Equal(expected, normalised);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("http://example.org/")]
    [InlineData("http://10.0.2.2:5080/")]
    [InlineData("ftp://example.org/")]
    [InlineData("example.org")]
    [InlineData("")]
    [InlineData(null)]
    public void Release_rejects_everything_but_https(string? input)
    {
        Assert.False(Release.TryNormalise(input, out var normalised, out var error));
        Assert.Equal(string.Empty, normalised);
        Assert.Equal("Adres https:// ile başlayan tam bir adres olmalı.", error);
    }

    [Fact]
    public void Release_accepts_https()
    {
        Assert.True(Release.TryNormalise("https://api.example.org", out var normalised, out _));
        Assert.Equal("https://api.example.org/", normalised);
    }

    [Fact]
    public void Debug_uses_a_stored_address_and_falls_back_to_the_emulator_when_it_is_missing_or_invalid()
    {
        Assert.Equal("http://192.168.1.20:5080/", Debug.Resolve("http://192.168.1.20:5080").AbsoluteUri);
        Assert.Equal(ApiOptions.EmulatorBaseUrl, Debug.Resolve(null).AbsoluteUri);
        Assert.Equal(ApiOptions.EmulatorBaseUrl, Debug.Resolve("not a url").AbsoluteUri);
    }

    [Theory]
    [InlineData("http://evil.example/")]
    [InlineData("https://evil.example/")]
    [InlineData(null)]
    public void Release_ignores_any_stored_address(string? stored)
    {
        Assert.False(Release.UsesStoredAddress);
        Assert.Equal("https://api.360human.invalid/", Release.Resolve(stored).AbsoluteUri);
    }

    [Fact]
    public void Only_Debug_lets_the_address_change()
    {
        Assert.True(Debug.AllowsChange);
        Assert.False(Release.AllowsChange);
    }

    [Theory]
    [InlineData("http://10.0.2.2:5080/")]
    [InlineData("")]
    public void Release_never_resolves_to_a_cleartext_or_missing_build_address(string buildUrl)
    {
        var broken = new ServerAddressPolicy(IsDebug: false, buildUrl);

        Assert.Equal(ServerAddressPolicy.UnhostedFallbackUrl, broken.Resolve(null).AbsoluteUri);
    }
}

public class ServerAddressPolicyDebugDefaultTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://x.org/")]
    public void DebugDefault_falls_back_to_the_emulator_address(string? configured) =>
        Assert.Equal(ApiOptions.EmulatorBaseUrl, ServerAddressPolicy.DebugDefault(configured));

    [Theory]
    [InlineData("https://63-189-30-1.sslip.io", "https://63-189-30-1.sslip.io/")]
    [InlineData("http://192.168.1.20:5080/", "http://192.168.1.20:5080/")]
    public void DebugDefault_uses_a_valid_configured_server(string configured, string expected) =>
        Assert.Equal(expected, ServerAddressPolicy.DebugDefault(configured));

    [Fact]
    public void Debug_policy_with_the_configured_default_resolves_to_it_until_the_user_stores_another()
    {
        var policy = new ServerAddressPolicy(true, ServerAddressPolicy.DebugDefault("https://demo.example.org"));
        Assert.Equal("https://demo.example.org/", policy.Resolve(null).AbsoluteUri);
        Assert.Equal("http://10.1.1.1:5080/", policy.Resolve("http://10.1.1.1:5080").AbsoluteUri);
    }

    [Fact]
    public void Release_ignores_the_debug_default()
    {
        var policy = new ServerAddressPolicy(false, "https://api.example.org/");
        Assert.Equal("https://api.example.org/", policy.Resolve("http://evil/").AbsoluteUri);
    }
}
