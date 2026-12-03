using MeterWatch.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Data;

public sealed class MeterWatchDbContext(DbContextOptions<MeterWatchDbContext> options) : DbContext(options)
{
    public DbSet<Property> Properties => Set<Property>();

    public DbSet<Meter> Meters => Set<Meter>();

    public DbSet<MeterReading> Readings => Set<MeterReading>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<ChatBudgetDay> ChatBudgetDays => Set<ChatBudgetDay>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Property>(property =>
        {
            property.ToTable("properties");
            property.HasKey(p => p.Id);

            property.Property(p => p.Id).HasColumnName("id");
            property.Property(p => p.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            property.Property(p => p.AddressLine1).HasColumnName("address_line1").HasMaxLength(300).IsRequired();
            property.Property(p => p.Postcode).HasColumnName("postcode").HasMaxLength(16);
            property.Property(p => p.TimeZoneId).HasColumnName("time_zone_id").HasMaxLength(64).IsRequired();
            property.Property(p => p.CreatedAt).HasColumnName("created_at");

            property.HasIndex(p => p.Name);
        });

        modelBuilder.Entity<Meter>(meter =>
        {
            meter.ToTable("meters");
            meter.HasKey(m => m.Id);

            meter.Property(m => m.Id).HasColumnName("id");
            meter.Property(m => m.PropertyId).HasColumnName("property_id");
            meter.Property(m => m.SerialNumber).HasColumnName("serial_number").HasMaxLength(64).IsRequired();
            meter.Property(m => m.UtilityType).HasColumnName("utility_type").HasConversion<int>();
            meter.Property(m => m.Unit).HasColumnName("unit").HasMaxLength(16).IsRequired();
            meter.Property(m => m.InstalledOn).HasColumnName("installed_on");

            meter.HasIndex(m => m.SerialNumber).IsUnique();
            meter.HasIndex(m => m.PropertyId);

            meter.HasOne(m => m.Property)
                .WithMany(p => p.Meters)
                .HasForeignKey(m => m.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeterReading>(reading =>
        {
            reading.ToTable("meter_readings");
            reading.HasKey(r => r.Id);

            reading.Property(r => r.Id).HasColumnName("id");
            reading.Property(r => r.MeterId).HasColumnName("meter_id");
            reading.Property(r => r.ReadingDate).HasColumnName("reading_date");
            reading.Property(r => r.Value).HasColumnName("value").HasPrecision(18, 3);
            reading.Property(r => r.Source).HasColumnName("source").HasConversion<int>();
            reading.Property(r => r.RecordedAt).HasColumnName("recorded_at");

            reading.HasIndex(r => new { r.MeterId, r.ReadingDate }).IsUnique();

            reading.HasOne(r => r.Meter)
                .WithMany(m => m.Readings)
                .HasForeignKey(r => r.MeterId)
                .OnDelete(DeleteBehavior.Cascade);

            reading.ToTable(t => t.HasCheckConstraint("ck_meter_readings_value_positive", "value > 0"));
        });

        modelBuilder.Entity<AuditEvent>(audit =>
        {
            audit.ToTable("audit_events");
            audit.HasKey(e => e.Id);

            audit.Property(e => e.Id).HasColumnName("id");
            audit.Property(e => e.OccurredAt).HasColumnName("occurred_at");
            audit.Property(e => e.Actor).HasColumnName("actor").HasMaxLength(120).IsRequired();
            audit.Property(e => e.Action).HasColumnName("action").HasMaxLength(120).IsRequired();
            audit.Property(e => e.EntityType).HasColumnName("entity_type").HasMaxLength(64).IsRequired();
            audit.Property(e => e.EntityId).HasColumnName("entity_id");
            audit.Property(e => e.Before).HasColumnName("before").HasColumnType("jsonb");
            audit.Property(e => e.After).HasColumnName("after").HasColumnType("jsonb");
            audit.Property(e => e.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(200);
            audit.Property(e => e.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
            audit.Property(e => e.CorrelationId).HasColumnName("correlation_id").HasMaxLength(120);
            audit.Property(e => e.Details).HasColumnName("details").HasColumnType("jsonb");

            audit.HasIndex(e => e.OccurredAt);
            audit.HasIndex(e => new { e.Action, e.OccurredAt });
            audit.HasIndex(e => e.EntityId);
            audit.HasIndex(e => e.IdempotencyKey)
                .IsUnique()
                .HasFilter("idempotency_key IS NOT NULL");
        });

        modelBuilder.Entity<ChatBudgetDay>(budget =>
        {
            budget.ToTable("chat_budget");
            budget.HasKey(b => b.Day);
            budget.Property(b => b.Day).HasColumnName("day");
            budget.Property(b => b.Used).HasColumnName("used").IsRequired();
        });
    }
}
