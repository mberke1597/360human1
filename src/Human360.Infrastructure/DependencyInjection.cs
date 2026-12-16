using System.Data;
using System.Data.Common;
using System.Reflection;
using Amazon.SimpleEmailV2;
using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Human360.Infrastructure.Persistence;
using Human360.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Human360.Infrastructure;

/// <summary>Which EF Core provider is active, and why.</summary>
public sealed record DatabaseStatus(string Provider, string? FallbackReason)
{
    public const string PostgreSql = "PostgreSQL";
    public const string InMemory = "InMemory";
    public bool IsInMemory => Provider == InMemory;
}

public static class DependencyInjection
{
    public const string ConnectionStringName = "Human360";
    public const string PasswordKey = "ConnectionStrings:Human360Password";

    /// <summary>
    /// Uses PostgreSQL when a password is configured (user-secrets <c>ConnectionStrings:Human360Password</c>,
    /// or a full <c>ConnectionStrings:Human360</c> override that contains a password); startup fails if it is
    /// unreachable. With nothing configured, runs on the EF Core InMemory provider (demo mode).
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration,
        bool isDevelopment, DatabaseProbe? probe = null, RetryClock? clock = null)
    {
        var (status, connectionString) = DatabaseSelector.Select(configuration,
            probe ?? DatabaseSelector.NpgsqlProbe, m => Console.WriteLine($"[Human360.Database] {m}"), clock ?? RetryClock.System(), isDevelopment);
        services.AddSingleton(status);

        // One store per application instance: the InMemory provider shares a named store process-wide, which
        // would leak data between hosts started in the same process (tests).
        var memoryStoreName = $"human360-{Guid.NewGuid():N}";
        services.AddDbContext<Human360DbContext>(options =>
        {
            if (status.IsInMemory) options.UseInMemoryDatabase(memoryStoreName);
            else options.UseNpgsql(connectionString);
        });

        services.AddScoped<IElderRepository, ElderRepository>();
        services.AddScoped<IMeasurementRepository, MeasurementRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ISignInCodeRepository, SignInCodeRepository>();
        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddScoped<IElderAccessRepository, ElderAccessRepository>();
        services.AddScoped<IConsentRepository, ConsentRepository>();

        var authOptions = CreateAuthOptions(configuration, isDevelopment);
        var logCodes = ConfigBool(configuration, "Auth:LogCodes", isDevelopment);
        services.AddSingleton(authOptions);
        // No SMS provider yet. Development (or Auth:LogCodes=true with the production opt-in) writes the code to the API log; elsewhere no code is created.
        if (logCodes) services.AddSingleton<ICodeSender, LoggingCodeSender>();
        else services.AddSingleton<ICodeSender, UnconfiguredCodeSender>();

        // Google sign-in: the keys come from Google's OpenID configuration (cached); tests replace IGoogleSigningKeyProvider.
        services.AddSingleton<IGoogleSigningKeyProvider, GoogleOpenIdKeyProvider>();
        services.AddSingleton<IGoogleTokenVerifier, GoogleTokenVerifier>();

        // E-mail codes: SES when Auth:Email:From is set; in Development the log; otherwise unconfigured (503).
        var emailFrom = configuration["Auth:Email:From"];
        if (!string.IsNullOrWhiteSpace(emailFrom))
        {
            services.AddSingleton<IAmazonSimpleEmailServiceV2>(_ => new AmazonSimpleEmailServiceV2Client());
            services.AddSingleton<IEmailCodeSender>(sp => new SesEmailCodeSender(
                sp.GetRequiredService<IAmazonSimpleEmailServiceV2>(), emailFrom.Trim(), sp.GetRequiredService<ILogger<SesEmailCodeSender>>()));
        }
        else if (isDevelopment && logCodes) services.AddSingleton<IEmailCodeSender, LoggingEmailCodeSender>();
        else services.AddSingleton<IEmailCodeSender, UnconfiguredEmailCodeSender>();
        services.AddSingleton(new AuthStartupInfo(logCodes, string.IsNullOrWhiteSpace(configuration["Auth:CodePepper"]), isDevelopment));
        return services;
    }

    public const int MinPepperBytes = 32;

    /// <summary>
    /// Sign-in limits from the "Auth" section. <c>Auth:CodePepper</c> (user-secrets or a secret store) keys the hash of sign-in
    /// codes. Development without one uses a random pepper per process (pending codes stop working after a restart).
    /// Outside Development, a code path that is enabled (<c>Auth:LogCodes</c>) needs a pepper of at least 32 bytes, and
    /// <c>Auth:LogCodes=true</c> itself is refused unless <c>Auth:AllowLogCodesInProduction=true</c>; startup fails otherwise.
    /// </summary>
    public static AuthOptions CreateAuthOptions(IConfiguration configuration, bool isDevelopment)
    {
        var pepper = configuration["Auth:CodePepper"];
        var logCodes = ConfigBool(configuration, "Auth:LogCodes", isDevelopment);
        if (!isDevelopment && logCodes)
        {
            if (!ConfigBool(configuration, "Auth:AllowLogCodesInProduction", false))
                throw new InvalidOperationException("Auth:LogCodes=true writes sign-in codes to the log. Outside Development it is refused unless Auth:AllowLogCodesInProduction=true.");
            if (string.IsNullOrWhiteSpace(pepper) || System.Text.Encoding.UTF8.GetByteCount(pepper) < MinPepperBytes)
                throw new InvalidOperationException($"Auth:CodePepper must be set and at least {MinPepperBytes} bytes long outside Development when sign-in codes are enabled.");
        }
        if (string.IsNullOrWhiteSpace(pepper))
            pepper = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var googleClientIds = configuration.GetSection("Auth:Google:ClientIds").GetChildren()
            .Select(c => c.Value?.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).Distinct().ToList();
        // A single comma-separated value also works (environment variables: AUTH__GOOGLE__CLIENTIDS__0 is the list form).
        if (googleClientIds.Count == 0 && !string.IsNullOrWhiteSpace(configuration["Auth:Google:ClientIds"]))
            googleClientIds = configuration["Auth:Google:ClientIds"]!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var defaults = new AuthOptions { CodePepper = pepper };
        return defaults with
        {
            GoogleClientIds = googleClientIds,
            PhoneSignInEnabled = PhoneSignInEnabled(configuration, isDevelopment),
            ResendCooldown = TimeSpan.FromSeconds(ConfigInt(configuration, "Auth:ResendCooldownSeconds", (int)defaults.ResendCooldown.TotalSeconds)),
            CodesPerPhonePerHour = ConfigInt(configuration, "Auth:CodesPerPhonePerHour", defaults.CodesPerPhonePerHour),
            FailedVerifiesPerPhonePerHour = ConfigInt(configuration, "Auth:FailedVerifiesPerPhonePerHour", defaults.FailedVerifiesPerPhonePerHour),
            CodeRequestsPerIpPerHour = ConfigInt(configuration, "Auth:CodeRequestsPerIpPerHour", defaults.CodeRequestsPerIpPerHour),
            VerifyAttemptsPerIpPerHour = ConfigInt(configuration, "Auth:VerifyAttemptsPerIpPerHour", defaults.VerifyAttemptsPerIpPerHour),
        };
    }

    /// <summary>Phone+code sign-in is for development: on in Development, or with <c>Auth:PhoneSignIn:Enabled=true</c>.</summary>
    public static bool PhoneSignInEnabled(IConfiguration configuration, bool isDevelopment) =>
        ConfigBool(configuration, "Auth:PhoneSignIn:Enabled", isDevelopment);

    private static int ConfigInt(IConfiguration c, string key, int fallback) =>
        int.TryParse(c[key], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static bool ConfigBool(IConfiguration c, string key, bool fallback) =>
        bool.TryParse(c[key], out var v) ? v : fallback;

    /// <summary>
    /// PostgreSQL: applies EF Core migrations (baselining a pre-migrations database first).
    /// InMemory: EnsureCreated, because the InMemory provider does not support migrations.
    /// Then seeds demo data if empty, but only when <paramref name="seedDemoData"/> is true (Development or
    /// <c>Demo:Seed=true</c>, see <see cref="ShouldSeedDemoData"/>); otherwise the database stays as it is (F10).
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, bool seedDemoData, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var status = scope.ServiceProvider.GetRequiredService<DatabaseStatus>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Human360.Database");
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var db = scope.ServiceProvider.GetRequiredService<Human360DbContext>();

        if (status.IsInMemory)
            logger.LogWarning("Demo mode: running on in-memory data that is lost on restart. {Reason}", status.FallbackReason);
        else
            logger.LogInformation("Using PostgreSQL database.");

        if (status.IsInMemory)
        {
            await db.Database.EnsureCreatedAsync(ct);
        }
        else
        {
            await BaselineEnsureCreatedSchemaAsync(db, logger, ct);
            await db.Database.MigrateAsync(ct);
        }

        if (seedDemoData)
            await DemoDataSeeder.SeedAsync(db, clock.GetUtcNow().UtcDateTime, ct);
        else
            logger.LogInformation("Demo data seeding is off (set Demo:Seed=true to enable it outside Development).");
    }

    public const string DemoSeedKey = "Demo:Seed";

    /// <summary>The demo seeder runs in Development, or anywhere when <c>Demo:Seed=true</c>.</summary>
    public static bool ShouldSeedDemoData(IConfiguration configuration, bool isDevelopment) =>
        isDevelopment || string.Equals(configuration[DemoSeedKey], "true", StringComparison.OrdinalIgnoreCase);

    private const string ElderTable = "elders";
    private const string MeasurementsTable = "measurements";
    private const string HistoryTable = "__EFMigrationsHistory";

    /// <summary>Columns of the InitialCreate migration; a database must match these before it is baselined.</summary>
    private static readonly (string Table, string[] Columns)[] InitialCreateColumns =
    [
        (ElderTable, ["Id", "FullName", "BirthDate"]),
        (MeasurementsTable, ["Id", "ElderId", "Type", "Value", "SecondaryValue", "HealthStatus", "Note", "MeasuredAt"]),
    ];

    /// <summary>
    /// Databases created by the pre-migration EnsureCreated code have the schema but no migration history.
    /// If so, create the history table and record InitialCreate as applied, so MigrateAsync only
    /// applies migrations added after it.
    /// Does nothing when the database does not exist yet (MigrateAsync creates it, and opening a connection
    /// to a missing database would fail), on a fresh database, and when migration history already exists.
    /// Throws when the tables exist but do not match InitialCreate (for example a schema from an older
    /// version): such a database is neither baselined nor migrated and must be recreated.
    /// Note: two instances starting at the same moment could race here; acceptable for the single-process PoC.
    /// </summary>
    private static async Task BaselineEnsureCreatedSchemaAsync(Human360DbContext db, ILogger logger, CancellationToken ct)
    {
        if (!await db.Database.CanConnectAsync(ct)) return;

        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State == ConnectionState.Closed;
        if (wasClosed) await connection.OpenAsync(ct);
        try
        {
            if (await RelationExistsAsync(connection, HistoryTable, ct)) return;

            var hasElders = await RelationExistsAsync(connection, ElderTable, ct);
            var hasMeasurements = await RelationExistsAsync(connection, MeasurementsTable, ct);
            if (!hasElders && !hasMeasurements) return;

            var missing = await MissingInitialCreateColumnsAsync(connection, ct);
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"Database '{connection.Database}' has tables that do not match the InitialCreate migration " +
                    $"(missing: {string.Join(", ", missing)}). It was created by an older version of the app. " +
                    "Recreate the human360 database; it will not be baselined or migrated.");

            var migrationId = typeof(InitialCreate).GetCustomAttribute<MigrationAttribute>()!.Id;
            logger.LogWarning(
                "Existing database has tables but no '{History}' table (created by EnsureCreated). " +
                "Baselining it: recording migration {MigrationId} as applied.", HistoryTable, migrationId);

            await using var transaction = await connection.BeginTransactionAsync(ct);
            await ExecuteAsync(connection, transaction, $"""
                CREATE TABLE "{HistoryTable}" (
                    "MigrationId" character varying(150) NOT NULL,
                    "ProductVersion" character varying(32) NOT NULL,
                    CONSTRAINT "PK_{HistoryTable}" PRIMARY KEY ("MigrationId"));
                """, ct);
            await ExecuteAsync(connection, transaction,
                $"""INSERT INTO "{HistoryTable}" ("MigrationId", "ProductVersion") VALUES (@id, @version);""", ct,
                ("id", migrationId), ("version", ProductInfo.GetVersion()));
            await transaction.CommitAsync(ct);
        }
        finally
        {
            if (wasClosed) await connection.CloseAsync();
        }
    }

    /// <summary>Returns "table.column" entries from InitialCreate that are absent from the public schema.</summary>
    private static async Task<List<string>> MissingInitialCreateColumnsAsync(DbConnection connection, CancellationToken ct)
    {
        var present = new HashSet<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT table_name, column_name FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name IN ('elders', 'measurements');
                """;
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) present.Add($"{reader.GetString(0)}.{reader.GetString(1)}");
        }

        var missing = new List<string>();
        foreach (var (table, columns) in InitialCreateColumns)
            foreach (var column in columns)
                if (!present.Contains($"{table}.{column}")) missing.Add($"{table}.{column}");
        return missing;
    }

    private static async Task<bool> RelationExistsAsync(DbConnection connection, string name, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT to_regclass(@name) IS NOT NULL";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "name";
        parameter.Value = $"public.\"{name}\"";
        command.Parameters.Add(parameter);
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private static async Task ExecuteAsync(DbConnection connection, DbTransaction transaction, string sql,
        CancellationToken ct, params (string Name, string Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        await command.ExecuteNonQueryAsync(ct);
    }
}
