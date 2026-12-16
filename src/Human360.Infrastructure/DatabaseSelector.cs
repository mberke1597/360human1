using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Human360.Infrastructure;

/// <summary>Thrown at startup when PostgreSQL is configured but cannot be used. Never falls back to InMemory.</summary>
public sealed class DatabaseUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Checks that a PostgreSQL server accepts the connection; throws when it does not.</summary>
public delegate void DatabaseProbe(string connectionString);

/// <summary>Time source for the bounded startup retry, replaceable in tests.</summary>
public sealed record RetryClock(Func<TimeSpan> Elapsed, Action<TimeSpan> Sleep)
{
    public static RetryClock System()
    {
        var start = Stopwatch.GetTimestamp();
        return new RetryClock(() => Stopwatch.GetElapsedTime(start), Thread.Sleep);
    }
}

/// <summary>
/// Chooses the EF Core provider. Nothing configured: InMemory demo mode. PostgreSQL configured:
/// PostgreSQL, or <see cref="DatabaseUnavailableException"/> after a bounded retry. Never logs credentials.
/// </summary>
public static class DatabaseSelector
{
    public const string TimeoutKey = "Database:StartupTimeoutSeconds";
    public const string RetryDelayKey = "Database:StartupRetryDelaySeconds";
    private const int DefaultTimeoutSeconds = 30;
    private const int DefaultRetryDelaySeconds = 3;

    public const string AllowInMemoryKey = "Database:AllowInMemory";
    private const int ProbeTimeoutSeconds = 5;

    public static (DatabaseStatus Status, string? ConnectionString) Select(
        IConfiguration configuration, DatabaseProbe probe, Action<string> log, RetryClock clock, bool isDevelopment)
    {
        var raw = configuration.GetConnectionString(DependencyInjection.ConnectionStringName);
        var password = configuration[DependencyInjection.PasswordKey];
        if (string.IsNullOrWhiteSpace(raw))
            return InMemoryDemo(configuration, isDevelopment);

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            // Deliberately not chained: the inner exception could carry the connection string.
            throw new DatabaseUnavailableException(
                "Invalid connection string 'ConnectionStrings:Human360': " + Redact(ex.Message, raw, password));
        }

        if (!string.IsNullOrWhiteSpace(password)) builder.Password = password;
        if (string.IsNullOrWhiteSpace(builder.Password))
        {
            if (string.IsNullOrWhiteSpace(builder.Host)) return InMemoryDemo(configuration, isDevelopment);
            const string msg = "PostgreSQL host configured but no password (set ConnectionStrings:Human360Password)";
            if (!isDevelopment && !AllowInMemory(configuration)) throw new DatabaseUnavailableException(msg);
            return (new DatabaseStatus(DatabaseStatus.InMemory,
                msg + (isDevelopment ? "; Development: using in-memory demo data" : $"; {AllowInMemoryKey}=true: using in-memory demo data")), null);
        }

        var connectionString = builder.ConnectionString; // returned unchanged: the app keeps its own pooling/timeout
        var probeString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Timeout = ProbeTimeoutSeconds,
            Pooling = false,
        }.ConnectionString;
        var target = $"{builder.Host}:{builder.Port}/{builder.Database}";
        var timeout = TimeSpan.FromSeconds(Math.Max(0, Seconds(configuration[TimeoutKey], DefaultTimeoutSeconds)));
        var delay = TimeSpan.FromSeconds(Math.Max(1, Seconds(configuration[RetryDelayKey], DefaultRetryDelaySeconds)));
        var secrets = new[] { raw, password, builder.Password };

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                probe(probeString);
                log($"PostgreSQL reachable at {target} (attempt {attempt}).");
                return (new DatabaseStatus(DatabaseStatus.PostgreSql, null), connectionString);
            }
            catch (Exception ex)
            {
                var (cause, transient) = Classify(ex);
                var detail = Redact(cause, secrets);
                if (!transient || clock.Elapsed() + delay > timeout)
                    throw new DatabaseUnavailableException(
                        $"PostgreSQL is configured but unusable at {target} after {attempt} attempt(s): {detail}. " +
                        "Not falling back to InMemory.");
                log($"PostgreSQL attempt {attempt} at {target} failed: {detail}. Retrying in {delay.TotalSeconds:0}s.");
                clock.Sleep(delay);
            }
        }
    }

    private static bool AllowInMemory(IConfiguration configuration) =>
        string.Equals(configuration[AllowInMemoryKey], "true", StringComparison.OrdinalIgnoreCase);

    private static (DatabaseStatus, string?) InMemoryDemo(IConfiguration configuration, bool isDevelopment)
    {
        if (isDevelopment || AllowInMemory(configuration))
            return (new DatabaseStatus(DatabaseStatus.InMemory, "no database configured (demo mode)"), null);
        throw new DatabaseUnavailableException(
            "No database configured and the environment is not Development. Set ConnectionStrings:Human360 and " +
            $"ConnectionStrings:Human360Password, or set {AllowInMemoryKey}=true to run on in-memory demo data explicitly.");
    }

    /// <summary>Real probe: connects to the target database; if it does not exist yet, to the maintenance database
    /// (the migrations create it, D25/D26).</summary>
    public static void NpgsqlProbe(string connectionString)
    {
        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
            using var connection = new NpgsqlConnection(maintenance.ConnectionString);
            connection.Open();
        }
    }

    internal static (string Cause, bool Transient) Classify(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is PostgresException pg)
                return pg.SqlState switch
                {
                    PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification =>
                        ("authentication failed (check the user name and ConnectionStrings:Human360Password)", false),
                    PostgresErrorCodes.InvalidCatalogName => ("database does not exist", false),
                    var c when IsTransient(c) => ($"server not ready or connection lost ({c})", true),
                    _ => ($"server error {pg.SqlState}", false),
                };
            if (e is AuthenticationException && !HasIoCause(e))
                return ("SSL/TLS error (" + e.Message + ")", false);
        }
        if (ex is NpgsqlException ssl && !HasIoCause(ssl) && IsNpgsqlSslMessage(ssl.Message))
            return ("SSL/TLS error (" + ssl.Message + ")", false);
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is SocketException or TimeoutException or IOException)
                return ("host unreachable or timed out (" + e.Message + ")", true);
        return ex is NpgsqlException
            ? ("cannot connect (" + ex.Message + ")", true)
            : ($"unexpected {ex.GetType().Name}: {ex.Message}", false);
    }

    private static bool HasIoCause(Exception ex)
    {
        for (var e = ex.InnerException; e is not null; e = e.InnerException)
            if (e is IOException or SocketException or TimeoutException) return true;
        return false;
    }

    private static bool IsNpgsqlSslMessage(string message) =>
        message.Contains("doesn't support SSL", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("does not support SSL", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("SSL handshake", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("SSL/TLS request", StringComparison.OrdinalIgnoreCase);

    private static bool IsTransient(string sqlState) =>
        sqlState.StartsWith("08", StringComparison.Ordinal) ||
        sqlState is "57P01" or "57P02" or "57P03" or "53300";

    private static int Seconds(string? value, int fallback) => int.TryParse(value, out var n) ? n : fallback;

    private static string Redact(string text, params string?[] secrets)
    {
        foreach (var s in secrets)
            if (!string.IsNullOrEmpty(s) && s.Length >= 4) text = text.Replace(s, "***");
        return System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(password|pwd)\s*=\s*[^;]*", "$1=***");
    }
}
