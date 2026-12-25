using Microsoft.EntityFrameworkCore;
using AO.Server.Entities;
using AO.Server.Data.Configurations;

namespace AO.Server.Data;

/// <summary>
/// Contexto de base de datos EF Core completo para el Servidor Central (PostgreSQL / SQLite Test).
/// </summary>
public class TelemetryDbContext : DbContext
{
    public TelemetryDbContext(DbContextOptions<TelemetryDbContext> options) : base(options)
    {
    }

    protected TelemetryDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<Workstation> Workstations => Set<Workstation>();
    public DbSet<TelemetryRecord> TelemetryRecords => Set<TelemetryRecord>();
    public DbSet<PolicyRuleEntity> PolicyRules => Set<PolicyRuleEntity>();
    public DbSet<LexicalTokenEntity> LexicalTokens => Set<LexicalTokenEntity>();
    public DbSet<WalletStateEntity> WalletStates => Set<WalletStateEntity>();
    public DbSet<WalletTransactionEntity> WalletTransactions => Set<WalletTransactionEntity>();
    public DbSet<UnknownResourceEntity> UnknownResources => Set<UnknownResourceEntity>();
    public DbSet<UserAccountEntity> UserAccounts => Set<UserAccountEntity>();
    public DbSet<DevicePairingEntity> DevicePairings => Set<DevicePairingEntity>();
    public DbSet<FamilyEntity> Families => Set<FamilyEntity>();
    public DbSet<FamilyInviteEntity> FamilyInvites => Set<FamilyInviteEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfiguration(new TelemetryRecordConfig());

        modelBuilder.Entity<Workstation>(b =>
        {
            b.HasKey(w => w.MacAddress);
            b.HasOne(w => w.Family)
                .WithMany(f => f.Workstations)
                .HasForeignKey(w => w.FamilyId)
                .OnDelete(DeleteBehavior.SetNull);
            b.HasIndex(w => w.FamilyId);
        });

        modelBuilder.Entity<PolicyRuleEntity>(b =>
        {
            b.ToTable("PolicyRules");
            b.HasKey(p => p.Id);
            b.Property(p => p.ProcessName).HasMaxLength(150);
            b.Property(p => p.Pattern).HasMaxLength(300);
            b.HasIndex(p => new { p.Color, p.Scope });
            b.HasIndex(p => p.FamilyId);
            b.HasOne<FamilyEntity>()
                .WithMany()
                .HasForeignKey(p => p.FamilyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LexicalTokenEntity>(b =>
        {
            b.ToTable("LexicalTokens");
            b.HasKey(t => t.Id);
            b.Property(t => t.Token).IsRequired().HasMaxLength(200);
            // Unicidad por familia (permite clonar tokens plantilla por hogar). Null = plantilla global.
            b.HasIndex(t => new { t.FamilyId, t.Token }).IsUnique();
            b.HasIndex(t => t.FamilyId);
            b.HasOne<FamilyEntity>()
                .WithMany()
                .HasForeignKey(t => t.FamilyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WalletStateEntity>(b =>
        {
            b.ToTable("WalletStates");
            b.HasKey(w => w.WorkstationId);
            b.Property(w => w.WorkstationId).HasMaxLength(64);
        });

        modelBuilder.Entity<WalletTransactionEntity>(b =>
        {
            b.ToTable("WalletTransactions");
            b.HasKey(t => t.Id);
            // Índice único por Guid para garantizar idempotencia estricta (RF-05, RF-10)
            b.HasIndex(t => t.TransactionId).IsUnique();
            b.HasIndex(t => new { t.WorkstationId, t.TimestampUtc });
            b.Property(t => t.ProcessName).HasMaxLength(150);
            b.Property(t => t.WindowTitle).HasMaxLength(500);
        });

        modelBuilder.Entity<UnknownResourceEntity>(b =>
        {
            b.ToTable("UnknownResources");
            b.HasKey(u => u.Id);
            b.Property(u => u.ProcessName).IsRequired().HasMaxLength(150);
            b.Property(u => u.WindowTitle).IsRequired().HasMaxLength(500);
            b.HasIndex(u => new { u.WorkstationId, u.ProcessName, u.WindowTitle });
        });

        modelBuilder.Entity<UserAccountEntity>(b =>
        {
            b.ToTable("UserAccounts");
            b.HasKey(u => u.Id);
            b.Property(u => u.Username).IsRequired().HasMaxLength(100);
            b.HasIndex(u => u.Username).IsUnique();
            b.Property(u => u.FamilyRole).HasMaxLength(30);
            b.HasOne(u => u.Family)
                .WithMany(f => f.Members)
                .HasForeignKey(u => u.FamilyId)
                .OnDelete(DeleteBehavior.SetNull);
            b.HasIndex(u => u.FamilyId);
        });

        modelBuilder.Entity<FamilyEntity>(b =>
        {
            b.ToTable("Families");
            b.HasKey(f => f.Id);
            b.Property(f => f.Name).IsRequired().HasMaxLength(120);
            b.HasOne(f => f.AdminTutor)
                .WithMany()
                .HasForeignKey(f => f.AdminTutorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DevicePairingEntity>(b =>
        {
            b.ToTable("DevicePairings");
            b.HasKey(p => p.Id);
            b.Property(p => p.PairingCode).IsRequired().HasMaxLength(16);
            b.HasIndex(p => p.PairingCode).IsUnique();
            b.Property(p => p.MacAddress).IsRequired().HasMaxLength(64);
            b.Property(p => p.Hostname).HasMaxLength(150);
            b.Property(p => p.Status).IsRequired().HasMaxLength(20);
        });

        modelBuilder.Entity<FamilyInviteEntity>(b =>
        {
            b.ToTable("FamilyInvites");
            b.HasKey(i => i.Id);
            b.Property(i => i.Code).IsRequired().HasMaxLength(16);
            b.HasIndex(i => i.Code).IsUnique();
            b.Property(i => i.Status).IsRequired().HasMaxLength(20);
            b.HasOne(i => i.Family)
                .WithMany()
                .HasForeignKey(i => i.FamilyId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(i => new { i.FamilyId, i.Status });
        });
    }
}
