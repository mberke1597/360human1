using Human360.Domain.Auth;
using Human360.Domain.Consents;
using Human360.Domain.Elders;
using Human360.Domain.Measurements;
using Microsoft.EntityFrameworkCore;

namespace Human360.Infrastructure.Persistence;

public sealed class Human360DbContext(DbContextOptions<Human360DbContext> options) : DbContext(options)
{
    /// <summary>Name of the unique (ElderId, ClientId) index; the repository matches PostgreSQL 23505 on it.</summary>
    public const string ClientIdIndexName = "IX_measurements_ElderId_ClientId";

    public DbSet<Elder> Elders => Set<Elder>();
    public DbSet<Measurement> Measurements => Set<Measurement>();
    public DbSet<User> Users => Set<User>();
    public DbSet<SignInCode> SignInCodes => Set<SignInCode>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<ElderAccess> ElderAccesses => Set<ElderAccess>();
    public DbSet<Consent> Consents => Set<Consent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Elder>(e =>
        {
            e.ToTable("elders");
            e.HasKey(x => x.Id);
            e.Property(x => x.FullName).HasMaxLength(Elder.NameMaxLength).IsRequired();
            e.Property(x => x.BirthDate);
            e.Property(x => x.BirthYear);
        });

        modelBuilder.Entity<Measurement>(m =>
        {
            m.ToTable("measurements");
            m.HasKey(x => x.Id);
            m.Property(x => x.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
            m.Property(x => x.HealthStatus).HasConversion<string>().HasMaxLength(16);
            m.Property(x => x.Value).HasPrecision(6, 1).IsRequired();
            m.Property(x => x.SecondaryValue).HasPrecision(6, 1);
            m.Property(x => x.Note).HasMaxLength(Measurement.NoteMaxLength);
            m.Property(x => x.MeasuredAt).IsRequired();
            m.Ignore(x => x.Rule);
            m.Ignore(x => x.Unit);
            m.Ignore(x => x.IsOutOfRange);
            m.HasOne<Elder>().WithMany().HasForeignKey(x => x.ElderId).OnDelete(DeleteBehavior.Cascade);
            m.HasIndex(x => new { x.ElderId, x.MeasuredAt });
            m.HasIndex(x => new { x.ElderId, x.ClientId }).IsUnique().HasDatabaseName(ClientIdIndexName).HasFilter("\"ClientId\" IS NOT NULL");
        });

        modelBuilder.Entity<User>(u =>
        {
            u.ToTable("users");
            u.HasKey(x => x.Id);
            u.Property(x => x.PhoneNumber).HasMaxLength(16);
            u.Property(x => x.Email).HasMaxLength(EmailAddress.MaxLength);
            u.Property(x => x.GoogleSub).HasMaxLength(255);
            u.Property(x => x.FullName).HasMaxLength(User.NameMaxLength);
            u.Property(x => x.ContactPhone).HasMaxLength(16);
            u.Property(x => x.PasswordHash).HasMaxLength(200);
            u.Ignore(x => x.IsPasswordOnly);
            u.Ignore(x => x.ProfileComplete);
            // Unique, nullable: PostgreSQL allows many NULLs under a unique index.
            u.HasIndex(x => x.PhoneNumber).IsUnique();
            u.HasIndex(x => x.Email).IsUnique();
            u.HasIndex(x => x.GoogleSub).IsUnique();
        });

        modelBuilder.Entity<SignInCode>(c =>
        {
            c.ToTable("sign_in_codes");
            c.HasKey(x => x.Id);
            c.Property(x => x.Kind).HasConversion<string>().HasMaxLength(8).IsRequired();
            c.Property(x => x.Identifier).HasMaxLength(EmailAddress.MaxLength).IsRequired();
            c.Property(x => x.CodeHash).HasMaxLength(64).IsRequired();
            c.Property(x => x.Version).IsConcurrencyToken();
            c.HasIndex(x => new { x.Identifier, x.CreatedAt });
        });

        modelBuilder.Entity<UserSession>(s =>
        {
            s.ToTable("user_sessions");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.AccessTokenHash).HasMaxLength(64).IsRequired();
            s.Property(x => x.RefreshTokenHash).HasMaxLength(64).IsRequired();
            s.Property(x => x.PreviousRefreshTokenHash).HasMaxLength(64);
            s.Property(x => x.Version).IsConcurrencyToken();
            s.Ignore(x => x.IsRevoked);
            s.Ignore(x => x.AbsoluteExpiresAt);
            s.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            s.HasIndex(x => x.AccessTokenHash).IsUnique();
            s.HasIndex(x => x.RefreshTokenHash).IsUnique();
            s.HasIndex(x => x.PreviousRefreshTokenHash);
        });

        modelBuilder.Entity<ElderAccess>(a =>
        {
            a.ToTable("elder_accesses");
            a.HasKey(x => x.Id);
            a.Property(x => x.Role).HasConversion<string>().HasMaxLength(16).IsRequired();
            a.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            a.HasOne<Elder>().WithMany().HasForeignKey(x => x.ElderId).OnDelete(DeleteBehavior.Cascade);
            a.HasIndex(x => new { x.UserId, x.ElderId }).IsUnique();
        });
    
        modelBuilder.Entity<Consent>(c =>
        {
            c.ToTable("consents");
            c.HasKey(x => x.Id);
            c.Property(x => x.Subject).HasConversion<string>().HasMaxLength(24).IsRequired();
            c.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            c.Property(x => x.RepresentativeName).HasMaxLength(100);
            c.Property(x => x.RepresentativeRelation).HasMaxLength(50);
            c.Property(x => x.NoticeVersion).HasMaxLength(64).IsRequired();
            c.Property(x => x.NoticeHash).HasMaxLength(64).IsRequired();
            c.Property(x => x.PurposesCsv).HasMaxLength(200).IsRequired();
            c.Ignore(x => x.Purposes);
            c.HasOne<Elder>().WithMany().HasForeignKey(x => x.ElderId).OnDelete(DeleteBehavior.Cascade);
            c.HasIndex(x => new { x.ElderId, x.Status });
        });
    }
}
