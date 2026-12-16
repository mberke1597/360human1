using System.Reflection;
using Human360.Infrastructure.Persistence;
using Human360.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Human360.UnitTests.Persistence;

/// <summary>Checks the migrations without PostgreSQL: no connection is opened.</summary>
public class MigrationsTests
{
    private static Human360DbContext CreateNpgsqlContext()
    {
        var options = new DbContextOptionsBuilder<Human360DbContext>()
            .UseNpgsql("Host=localhost;Database=human360;Username=postgres")
            .Options;
        return new Human360DbContext(options);
    }

    [Fact]
    public void InitialCreate_migration_exists()
    {
        var id = typeof(InitialCreate).GetCustomAttribute<MigrationAttribute>()?.Id;

        Assert.NotNull(id);
        Assert.EndsWith("_InitialCreate", id);
    }

    [Fact]
    public void Migrations_assembly_lists_InitialCreate()
    {
        using var db = CreateNpgsqlContext();

        var id = typeof(InitialCreate).GetCustomAttribute<MigrationAttribute>()!.Id;
        Assert.Contains(id, db.Database.GetMigrations());
    }

    [Fact]
    public void AddMeasurementClientId_migration_is_listed_after_InitialCreate()
    {
        using var db = CreateNpgsqlContext();

        var id = typeof(AddMeasurementClientId).GetCustomAttribute<MigrationAttribute>()!.Id;
        var all = db.Database.GetMigrations().ToList();
        Assert.True(all.IndexOf(id) > all.IndexOf(typeof(InitialCreate).GetCustomAttribute<MigrationAttribute>()!.Id));
    }

    [Fact]
    public void Measurement_has_a_filtered_unique_index_on_ElderId_and_ClientId()
    {
        using var db = CreateNpgsqlContext();

        var index = db.Model.FindEntityType(typeof(Human360.Domain.Measurements.Measurement))!
            .GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["ElderId", "ClientId"]));
        Assert.True(index.IsUnique);
        Assert.Equal("\"ClientId\" IS NOT NULL", index.GetFilter());
        Assert.True(index.Properties[1].IsNullable);
    }

    [Fact]
    public void MakeHealthStatusOptional_migration_is_listed_last_and_the_column_is_nullable()
    {
        using var db = CreateNpgsqlContext();

        var id = typeof(MakeHealthStatusOptional).GetCustomAttribute<MigrationAttribute>()!.Id;
        var all = db.Database.GetMigrations().ToList();
        Assert.True(all.IndexOf(id) > all.IndexOf(typeof(AddMeasurementClientId).GetCustomAttribute<MigrationAttribute>()!.Id));

        var property = db.Model.FindEntityType(typeof(Human360.Domain.Measurements.Measurement))!.FindProperty("HealthStatus")!;
        Assert.True(property.IsNullable);

        var up = new MakeHealthStatusOptional().UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AlterColumnOperation>().Single();
        Assert.True(up.IsNullable);
        Assert.Equal("HealthStatus", up.Name); // existing rows keep their values: only the NOT NULL is dropped
    }

    [Fact]
    public void Measurement_has_an_index_on_ElderId_and_MeasuredAt_for_the_range_query()
    {
        using var db = CreateNpgsqlContext();

        var index = db.Model.FindEntityType(typeof(Human360.Domain.Measurements.Measurement))!
            .GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["ElderId", "MeasuredAt"]));
        Assert.False(index.IsUnique);
        Assert.Equal("IX_measurements_ElderId_MeasuredAt", index.GetDatabaseName());
    }

    [Fact]
    public void Model_has_no_pending_changes_relative_to_migrations()
    {
        using var db = CreateNpgsqlContext();

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Design_time_factory_creates_a_context_without_connecting()
    {
        using var db = new Human360DbContextFactory().CreateDbContext([]);

        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", db.Database.ProviderName);
    }

    [Fact]
    public void AddAuthentication_migration_creates_the_auth_tables_and_the_concurrency_migration_is_the_newest()
    {
        using var db = CreateNpgsqlContext();

        var id = typeof(AddAuthentication).GetCustomAttribute<MigrationAttribute>()!.Id;
        Assert.Contains(id, db.Database.GetMigrations());
        var newest = typeof(AuthConcurrencyAndRotation).GetCustomAttribute<MigrationAttribute>()!.Id;
        Assert.Equal(newest, db.Database.GetMigrations().Last());
        foreach (var table in new[] { "users", "sign_in_codes", "user_sessions", "elder_accesses" })
            Assert.Contains(db.Model.GetEntityTypes(), t => t.GetTableName() == table);
    }

    [Fact]
    public void Auth_model_has_unique_phone_token_hash_and_per_elder_access_indexes()
    {
        using var db = CreateNpgsqlContext();

        bool Unique<T>(params string[] props) => db.Model.FindEntityType(typeof(T))!.GetIndexes()
            .Any(i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(props));
        Assert.True(Unique<Human360.Domain.Auth.User>("PhoneNumber"));
        Assert.True(Unique<Human360.Domain.Auth.UserSession>("AccessTokenHash"));
        Assert.True(Unique<Human360.Domain.Auth.UserSession>("RefreshTokenHash"));
        Assert.True(Unique<Human360.Domain.Auth.ElderAccess>("UserId", "ElderId"));
    }
}
