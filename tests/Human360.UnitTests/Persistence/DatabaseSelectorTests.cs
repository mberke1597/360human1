using System.Net.Sockets;
using Human360.Infrastructure;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Human360.UnitTests.Persistence;

public class DatabaseSelectorTests
{
    private const string Conn = "Host=db.example;Port=5432;Database=human360;Username=app";
    private const string Secret = "s3cr3t-pw";

    private static IConfiguration Config(params (string, string?)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build();

    private sealed class FakeClock
    {
        public TimeSpan Now;
        public RetryClock Clock => new(() => Now, d => Now += d);
    }

    private static (DatabaseStatus Status, string? Conn) Run(IConfiguration c, DatabaseProbe probe, List<string> log, FakeClock? clock = null, bool dev = true, RetryClock? rc = null) =>
        DatabaseSelector.Select(c, probe, log.Add, rc ?? (clock ?? new FakeClock()).Clock, dev);

    private static PostgresException Pg(string state, string message = "x") =>
        new(message, "ERROR", "ERROR", state);

    private static IConfiguration Configured(params (string, string?)[] extra) =>
        Config([("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, Secret), .. extra]);

    [Fact]
    public void Nothing_configured_is_in_memory_and_never_probes()
    {
        var probed = false;
        var (status, cs) = Run(Config(), _ => probed = true, []);
        Assert.True(status.IsInMemory);
        Assert.Null(cs);
        Assert.False(probed);
    }

    [Fact]
    public void Connection_string_without_password_is_in_memory()
    {
        var (status, _) = Run(Config(("ConnectionStrings:Human360", Conn)), _ => throw new Exception("no probe"), []);
        Assert.True(status.IsInMemory);
    }

    [Fact]
    public void Password_configured_and_reachable_is_postgres()
    {
        var log = new List<string>();
        var (status, cs) = Run(Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, Secret)), _ => { }, log);
        Assert.Equal(DatabaseStatus.PostgreSql, status.Provider);
        Assert.Contains("Password=" + Secret, cs);
        Assert.DoesNotContain(log, l => l.Contains(Secret));
    }

    [Fact]
    public void Unreachable_retries_until_timeout_then_throws_without_in_memory_or_password()
    {
        var log = new List<string>();
        var attempts = 0;
        var clock = new FakeClock();
        var config = Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, Secret));
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(config, _ => { attempts++; throw new NpgsqlException("Failed to connect", new SocketException()); }, log, clock));
        Assert.True(attempts > 1);
        Assert.True(clock.Now <= TimeSpan.FromSeconds(30));
        Assert.Contains("db.example:5432/human360", ex.Message);
        Assert.Contains("Not falling back to InMemory", ex.Message);
        Assert.DoesNotContain(Secret, ex.Message);
        Assert.DoesNotContain(log, l => l.Contains(Secret));
        Assert.Equal(attempts - 1, log.Count(l => l.Contains("Retrying")));
    }

    [Fact]
    public void Recovers_when_server_comes_up_during_retry()
    {
        var attempts = 0;
        var config = Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, Secret));
        var (status, _) = Run(config, _ => { if (++attempts < 3) throw new TimeoutException("t"); }, []);
        Assert.Equal(DatabaseStatus.PostgreSql, status.Provider);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void Timeout_is_configurable()
    {
        var attempts = 0;
        var config = Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, Secret),
            (DatabaseSelector.TimeoutKey, "0"));
        Assert.Throws<DatabaseUnavailableException>(() => Run(config, _ => { attempts++; throw new TimeoutException(); }, []));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void Ssl_failure_fails_fast_with_cause()
    {
        var attempts = 0;
        var config = Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, Secret));
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(config, _ => { attempts++; throw new System.Security.Authentication.AuthenticationException("The remote certificate is invalid"); }, []));
        Assert.Equal(1, attempts);
        Assert.Contains("SSL/TLS", ex.Message);
    }

    [Fact]
    public void Invalid_connection_string_fails_with_clear_message_and_no_password()
    {
        var config = Config(("ConnectionStrings:Human360", "Host=x;Bogus Option=1;Password=" + Secret), (DependencyInjection.PasswordKey, Secret));
        var ex = Assert.Throws<DatabaseUnavailableException>(() => Run(config, _ => { }, []));
        Assert.Contains("Invalid connection string", ex.Message);
        Assert.DoesNotContain(Secret, ex.Message);
    }

    [Fact]
    public void Real_authentication_failure_fails_fast()
    {
        var attempts = 0;
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured(), _ => { attempts++; throw Pg("28P01"); }, []));
        Assert.Equal(1, attempts);
        Assert.Contains("authentication failed", ex.Message);
    }

    [Theory]
    [InlineData("57P03")]
    [InlineData("08006")]
    [InlineData("57P01")]
    [InlineData("53300")]
    public void Transient_server_errors_are_retried(string state)
    {
        var attempts = 0;
        var (status, _) = Run(Configured(), _ => { if (++attempts < 2) throw Pg(state); }, []);
        Assert.Equal(DatabaseStatus.PostgreSql, status.Provider);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Missing_database_error_fails_fast()
    {
        var ex = Assert.Throws<DatabaseUnavailableException>(() => Run(Configured(), _ => throw Pg("3D000"), []));
        Assert.Contains("database does not exist", ex.Message);
    }

    [Fact]
    public void Password_in_exception_message_is_redacted_and_not_chained()
    {
        var log = new List<string>();
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured(), _ => throw new InvalidOperationException($"bad Password={Secret}; and {Secret}"), log));
        Assert.DoesNotContain(Secret, ex.ToString());
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public void Short_password_in_password_pattern_is_redacted()
    {
        var config = Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, "ab"));
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(config, _ => throw new InvalidOperationException("x Password=ab;y"), []));
        Assert.DoesNotContain("Password=ab", ex.Message);
    }

    [Fact]
    public void Returned_connection_string_keeps_user_pooling_and_timeout()
    {
        string? probed = null;
        var cs = "Host=db.example;Database=human360;Username=app;Pooling=true;Timeout=20;Maximum Pool Size=7";
        var (_, returned) = Run(Config(("ConnectionStrings:Human360", cs), (DependencyInjection.PasswordKey, Secret)), c => probed = c, []);
        var b = new NpgsqlConnectionStringBuilder(returned);
        Assert.True(b.Pooling);
        Assert.Equal(20, b.Timeout);
        Assert.Equal(7, b.MaxPoolSize);
        var p = new NpgsqlConnectionStringBuilder(probed);
        Assert.False(p.Pooling);
        Assert.Equal(5, p.Timeout);
    }

    [Fact]
    public void Thirty_second_timeout_with_three_second_delay_makes_eleven_attempts()
    {
        var attempts = 0;
        var clock = new FakeClock();
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured(), _ => { attempts++; throw new TimeoutException(); }, [], clock));
        Assert.Equal(11, attempts); // t = 0, 3, ..., 30; at t=30, 30 + 3 > 30 stops
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Now);
    }

    [Fact]
    public void Five_second_timeout_makes_more_than_one_attempt()
    {
        var attempts = 0;
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured((DatabaseSelector.TimeoutKey, "5")), _ => { attempts++; throw new TimeoutException(); }, []));
        Assert.Equal(2, attempts); // t = 0, 3; at t=3, 3 + 3 > 5 stops
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    public void Unparsable_timeout_falls_back_to_default(string value)
    {
        var attempts = 0;
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured((DatabaseSelector.TimeoutKey, value)), _ => { attempts++; throw new TimeoutException(); }, []));
        Assert.Equal(11, attempts);
    }

    [Fact]
    public void Negative_timeout_is_treated_as_zero()
    {
        var attempts = 0;
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured((DatabaseSelector.TimeoutKey, "-5")), _ => { attempts++; throw new TimeoutException(); }, []));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void Unparsable_delay_falls_back_to_default()
    {
        var attempts = 0;
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured((DatabaseSelector.RetryDelayKey, "x")), _ => { attempts++; throw new TimeoutException(); }, []));
        Assert.Equal(11, attempts);
    }

    [Theory]
    [InlineData("-3")]
    [InlineData("0")]
    public void Delay_is_floored_at_one_second(string value)
    {
        var attempts = 0;
        var clock = new FakeClock();
        var sleeps = new List<TimeSpan>();
        var rc = new RetryClock(() => clock.Now, d => { sleeps.Add(d); clock.Now += d; });
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured((DatabaseSelector.RetryDelayKey, value), (DatabaseSelector.TimeoutKey, "4")),
                _ => { attempts++; throw new TimeoutException(); }, [], null, true, rc));
        Assert.All(sleeps, d => Assert.Equal(TimeSpan.FromSeconds(1), d));
        Assert.Equal(5, attempts); // t = 0..4
    }

    [Fact]
    public void Tls_handshake_cut_short_by_network_error_is_retried()
    {
        var attempts = 0;
        var (status, _) = Run(Configured(), _ =>
        {
            if (++attempts < 2)
                throw new NpgsqlException("Exception while performing SSL handshake",
                    new System.Security.Authentication.AuthenticationException("handshake failed", new IOException("connection reset")));
        }, []);
        Assert.Equal(DatabaseStatus.PostgreSql, status.Provider);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Host_name_containing_tls_with_socket_cause_is_retried()
    {
        var attempts = 0;
        Run(Configured(), _ =>
        {
            if (++attempts < 2) throw new NpgsqlException("Failed to connect to tls-db.internal:5432", new SocketException());
        }, []);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Npgsql_exception_with_io_cause_is_retried()
    {
        var attempts = 0;
        Run(Configured(), _ => { if (++attempts < 2) throw new NpgsqlException("read failed", new IOException("x")); }, []);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Ssl_message_with_socket_cause_is_retried()
    {
        var attempts = 0;
        Run(Configured(), _ =>
        {
            if (++attempts < 2) throw new NpgsqlException("The server doesn't support SSL/TLS request", new SocketException());
        }, []);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Unknown_npgsql_exception_without_recognised_cause_is_retried()
    {
        var attempts = 0;
        Run(Configured(), _ => { if (++attempts < 2) throw new NpgsqlException("something odd"); }, []);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Whitespace_only_password_counts_as_no_password()
    {
        var config = Config(("ConnectionStrings:Human360", Conn), (DependencyInjection.PasswordKey, "   "));
        var ex = Assert.Throws<DatabaseUnavailableException>(() => Run(config, _ => throw new Exception("no probe"), [], dev: false));
        Assert.Contains("no password", ex.Message);
        var (status, _) = Run(config, _ => throw new Exception("no probe"), [], dev: true);
        Assert.True(status.IsInMemory);
    }

    [Fact]
    public void Sql_state_28000_fails_at_once()
    {
        var attempts = 0;
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured(), _ => { attempts++; throw Pg("28000"); }, []));
        Assert.Equal(1, attempts);
        Assert.Contains("authentication failed", ex.Message);
    }

    [Fact]
    public void Server_without_ssl_support_fails_at_once()
    {
        var attempts = 0;
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured(), _ => { attempts++; throw new NpgsqlException("The server doesn't support SSL/TLS request"); }, []));
        Assert.Equal(1, attempts);
        Assert.Contains("SSL/TLS", ex.Message);
    }

    [Fact]
    public void Certificate_failure_wrapped_in_npgsql_exception_fails_at_once()
    {
        var attempts = 0;
        Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Configured(), _ => { attempts++; throw new NpgsqlException("Exception while performing SSL handshake",
                new System.Security.Authentication.AuthenticationException("The remote certificate is invalid")); }, []));
        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("false", false)]
    [InlineData("garbage", false)]
    public void AllowInMemory_only_case_insensitive_true_enables_it(string value, bool enabled)
    {
        var config = Config((DatabaseSelector.AllowInMemoryKey, value));
        if (enabled) Assert.True(Run(config, _ => { }, [], dev: false).Status.IsInMemory);
        else Assert.Throws<DatabaseUnavailableException>(() => Run(config, _ => { }, [], dev: false));
    }

    [Fact]
    public void Production_host_without_password_with_AllowInMemory_is_in_memory()
    {
        var config = Config(("ConnectionStrings:Human360", Conn), (DatabaseSelector.AllowInMemoryKey, "true"));
        var (status, cs) = Run(config, _ => throw new Exception("no probe"), [], dev: false);
        Assert.True(status.IsInMemory);
        Assert.Null(cs);
    }

    [Fact]
    public void Production_with_nothing_configured_fails()
    {
        var ex = Assert.Throws<DatabaseUnavailableException>(() => Run(Config(), _ => { }, [], dev: false));
        Assert.Contains("Database:AllowInMemory", ex.Message);
    }

    [Fact]
    public void Production_with_AllowInMemory_is_in_memory()
    {
        var (status, _) = Run(Config((DatabaseSelector.AllowInMemoryKey, "true")), _ => { }, [], dev: false);
        Assert.True(status.IsInMemory);
    }

    [Fact]
    public void Development_with_nothing_configured_is_in_memory()
    {
        var (status, _) = Run(Config(), _ => { }, [], dev: true);
        Assert.True(status.IsInMemory);
    }

    [Fact]
    public void Host_without_password_fails_outside_development()
    {
        var ex = Assert.Throws<DatabaseUnavailableException>(() =>
            Run(Config(("ConnectionStrings:Human360", Conn)), _ => { }, [], dev: false));
        Assert.Contains("host configured but no password", ex.Message);
    }

    [Fact]
    public void Host_without_password_in_development_falls_back_with_reason()
    {
        var (status, _) = Run(Config(("ConnectionStrings:Human360", Conn)), _ => { }, [], dev: true);
        Assert.True(status.IsInMemory);
        Assert.Contains("no password", status.FallbackReason);
    }
}
