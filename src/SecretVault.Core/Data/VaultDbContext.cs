using Microsoft.EntityFrameworkCore;
using SecretVault.Core.Domain;

namespace SecretVault.Core.Data;

/// <summary>
/// DbContext do cofre. As restrições de unicidade abaixo são o last line of
/// defense da concorrência de versionamento:
/// - Secrets (EnvironmentId, Key): uma chave por ambiente;
/// - SecretVersions (SecretId, Version): nunca duas versões N iguais.
/// </summary>
public sealed class VaultDbContext(DbContextOptions<VaultDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();

    public DbSet<VaultEnvironment> Environments => Set<VaultEnvironment>();

    public DbSet<SecretItem> Secrets => Set<SecretItem>();

    public DbSet<SecretVersion> SecretVersions => Set<SecretVersion>();

    public DbSet<AccessToken> AccessTokens => Set<AccessToken>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("Projects");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).HasMaxLength(64).IsRequired();
            entity.Property(p => p.Description).HasMaxLength(500);
            entity.HasIndex(p => p.Name).IsUnique();
        });

        modelBuilder.Entity<VaultEnvironment>(entity =>
        {
            entity.ToTable("Environments");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DataKeyCipherBase64).HasMaxLength(128).IsRequired();
            entity.HasOne(e => e.Project)
                .WithMany(p => p.Environments)
                .HasForeignKey(e => e.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => new { e.ProjectId, e.Name }).IsUnique();
        });

        modelBuilder.Entity<SecretItem>(entity =>
        {
            entity.ToTable("Secrets");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Key).HasMaxLength(256).IsRequired();
            entity.HasOne(s => s.Environment)
                .WithMany()
                .HasForeignKey(s => s.EnvironmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => new { s.EnvironmentId, s.Key }).IsUnique();
        });

        modelBuilder.Entity<SecretVersion>(entity =>
        {
            entity.ToTable("SecretVersions");
            entity.HasKey(v => v.Id);
            entity.Property(v => v.Version);
            entity.Property(v => v.EncryptedValue).IsRequired();
            entity.Property(v => v.CreatedBy).HasMaxLength(256);
            entity.HasOne(v => v.Secret)
                .WithMany(s => s.Versions)
                .HasForeignKey(v => v.SecretId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(v => new { v.SecretId, v.Version }).IsUnique();
            entity.Ignore(v => v.IsActive);
        });

        modelBuilder.Entity<AccessToken>(entity =>
        {
            entity.ToTable("AccessTokens");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Name).HasMaxLength(128);
            entity.Property(t => t.TokenHashBase64).HasMaxLength(64).IsRequired();
            entity.Property(t => t.TokenPrefix).HasMaxLength(16).IsRequired();
            entity.Property(t => t.EnvironmentName).HasMaxLength(32);
            entity.HasIndex(t => t.TokenPrefix);
            entity.HasIndex(t => t.IsRoot);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Event).HasConversion<string>().HasMaxLength(32);
            entity.Property(a => a.ProjectName).HasMaxLength(64);
            entity.Property(a => a.EnvironmentName).HasMaxLength(32);
            entity.Property(a => a.SecretKey).HasMaxLength(256);
            entity.Property(a => a.ActorId).HasMaxLength(64);
            entity.Property(a => a.ActorLabel).HasMaxLength(128);
            entity.Property(a => a.SourceIp).HasMaxLength(64);
            entity.Property(a => a.Detail).HasMaxLength(1000);
            entity.HasIndex(a => a.OccurredAtUtc);
            entity.HasIndex(a => a.ProjectName);
            entity.HasIndex(a => a.ActorId);
        });
    }
}
