using Larmcentralen.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Larmcentralen.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<Alarm> Alarms => Set<Alarm>();
    public DbSet<Solution> Solutions => Set<Solution>();
    public DbSet<AlarmSolution> AlarmSolutions => Set<AlarmSolution>();
    public DbSet<AlarmCode> AlarmCodes => Set<AlarmCode>();
    public DbSet<TrashBatch> TrashBatches => Set<TrashBatch>();
    public DbSet<SmsSettings> SmsSettings => Set<SmsSettings>();
    public DbSet<IncomingSms> IncomingSms => Set<IncomingSms>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<ContactRole> ContactRoles => Set<ContactRole>();
    public DbSet<EquipmentType> EquipmentTypes => Set<EquipmentType>();
    public DbSet<AlarmEvent> AlarmEvents => Set<AlarmEvent>();
    public DbSet<ContactOrderEntry> ContactOrderEntries => Set<ContactOrderEntry>();
    public DbSet<SolutionVote> SolutionVotes => Set<SolutionVote>();
    public DbSet<SolutionFeedback> SolutionFeedback => Set<SolutionFeedback>();
    public DbSet<SolutionSuggestion> SolutionSuggestions => Set<SolutionSuggestion>();
    public DbSet<SharePointDocument> SharePointDocuments => Set<SharePointDocument>();
    public DbSet<SharePointFolder> SharePointFolders => Set<SharePointFolder>();
    public DbSet<SharePointSettings> SharePointSettings => Set<SharePointSettings>();

    public DbSet<Picture> Pictures => Set<Picture>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite stores dates as text without a time zone. Every date in this app is written
        // as UTC, so mark them as UTC when read back and the API keeps sending "Z" times.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // One row: the numbers incoming alarm SMS must come from and go to. Not part of the sync (admin only).
        modelBuilder.Entity<SmsSettings>(e =>
        {
            e.ToTable("SmsSettings");
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.ElksNumber).HasMaxLength(20);
            e.Property(s => s.LastSmsFrom).HasMaxLength(50);
            e.Property(s => s.LastSmsResult).HasMaxLength(500);
            e.Property(s => s.LastFetchError).HasMaxLength(500);
            e.Property(s => s.ElksUsername).HasMaxLength(100);
            e.Property(s => s.ElksPasswordProtected).HasMaxLength(2000);
            // Stored as JSON arrays.
            e.OwnsMany(s => s.Senders, b =>
            {
                b.ToJson();
                b.Property(x => x.Name).HasMaxLength(SmsSender.MaxNameLength);
                b.Property(x => x.Number).HasMaxLength(20);
            });
            e.PrimitiveCollection(s => s.LastTestMessages);
        });

        // Contact people and their roles. Admin only and not part of the sync yet. A role in use can't be removed
        // (Restrict); the service says who has it.
        modelBuilder.Entity<ContactRole>(e =>
        {
            e.ToTable("ContactRoles");
            e.Property(r => r.Name).HasMaxLength(100).UseCollation("NOCASE");
            e.HasIndex(r => r.Name).IsUnique();
        });
        modelBuilder.Entity<Contact>(e =>
        {
            e.ToTable("Contacts");
            e.Property(c => c.Name).HasMaxLength(100);
            e.Property(c => c.Phone).HasMaxLength(20);
            e.Property(c => c.Note).HasMaxLength(200);
            e.HasOne(c => c.Role).WithMany(r => r.Contacts).HasForeignKey(c => c.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        // "Vem ringer man?": a contact's place in the order of one avdelning, unit or alarm (exactly one is set).
        // Real foreign keys with cascade: erasing any of them, or the contact, removes the place. Binning leaves it, so a
        // restore brings the order back. No navigations to the filtered entities, so their query filters don't apply here.
        modelBuilder.Entity<ContactOrderEntry>(e =>
        {
            e.ToTable("ContactOrderEntries", t => t.HasCheckConstraint("CK_ContactOrderEntries_OneScope",
                "(\"AreaId\" IS NOT NULL) + (\"EquipmentId\" IS NOT NULL) + (\"AlarmId\" IS NOT NULL) = 1"));
            e.HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Area>().WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Alarm>().WithMany().HasForeignKey(x => x.AlarmId).OnDelete(DeleteBehavior.Cascade);
            // A person once per order. SQLite treats NULLs as distinct, so each index only limits its own scope.
            e.HasIndex(x => new { x.AreaId, x.ContactId }).IsUnique();
            e.HasIndex(x => new { x.EquipmentId, x.ContactId }).IsUnique();
            e.HasIndex(x => new { x.AlarmId, x.ContactId }).IsUnique();
            e.HasIndex(x => x.ContactId);
        });

        // Unit types (Enhetstyper). Units point to one by name (Equipment.EquipmentType), not by key, so older apps that
        // only know the name keep working. Names and prefixes are unique (NOCASE folds A to Z; the service also
        // compares å, ä and ö without case). SQLite lets several rows have no prefix.
        modelBuilder.Entity<EquipmentType>(e =>
        {
            e.ToTable("EquipmentTypes");
            e.Property(t => t.Name).HasMaxLength(EquipmentType.NameMaxLength).UseCollation("NOCASE");
            e.Property(t => t.PluralName).HasMaxLength(EquipmentType.PluralNameMaxLength);
            e.Property(t => t.Prefix).HasMaxLength(EquipmentType.PrefixMaxLength).UseCollation("NOCASE");
            e.HasIndex(t => t.Name).IsUnique();
            e.HasIndex(t => t.Prefix).IsUnique();
        });

        // From the operators: "Hjälpte instruktionen?" votes, synpunkter after Nej, and förslag. Admin only, not synced.
        // Real keys with cascade, so deleting or erasing an instruktion or larm takes its votes and förslag with it;
        // a Change förslag whose instruktion is deleted keeps its text (SolutionId set to null). No navigations to the
        // filtered entities, so their query filters don't hide these rows.
        modelBuilder.Entity<SolutionVote>(e =>
        {
            e.ToTable("SolutionVotes");
            e.HasOne<Solution>().WithMany().HasForeignKey(v => v.SolutionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Alarm>().WithMany().HasForeignKey(v => v.AlarmId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(v => new { v.SolutionId, v.SolutionVersion });
            e.HasIndex(v => v.AlarmId);
        });
        modelBuilder.Entity<SolutionFeedback>(e =>
        {
            e.ToTable("SolutionFeedback");
            e.Property(f => f.Reason).HasConversion<string>().HasMaxLength(20);
            e.Property(f => f.Text).HasMaxLength(Domain.Entities.SolutionFeedback.MaxTextLength);
            e.HasOne<Solution>().WithMany().HasForeignKey(f => f.SolutionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Alarm>().WithMany().HasForeignKey(f => f.AlarmId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(f => new { f.SolutionId, f.CreatedAt });
            e.HasIndex(f => f.AlarmId);
        });
        modelBuilder.Entity<SolutionSuggestion>(e =>
        {
            e.ToTable("SolutionSuggestions");
            e.Property(s => s.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(s => s.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(s => s.Title).HasMaxLength(SolutionSuggestion.MaxTitleLength);
            e.Property(s => s.Content).HasMaxLength(SolutionSuggestion.MaxContentLength);
            e.Property(s => s.Note).HasMaxLength(SolutionSuggestion.MaxNoteLength);
            e.Property(s => s.AuthorName).HasMaxLength(SolutionSuggestion.MaxAuthorLength);
            e.Property(s => s.RejectReason).HasMaxLength(SolutionSuggestion.MaxRejectReasonLength);
            e.HasOne<Alarm>().WithMany().HasForeignKey(s => s.AlarmId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Solution>().WithMany().HasForeignKey(s => s.SolutionId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(s => new { s.Status, s.CreatedAt });
        });

        // One row: the connection to SharePoint set in the app. Admin only, not synced.
        modelBuilder.Entity<SharePointSettings>(e =>
        {
            e.ToTable("SharePointSettings");
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.TenantId).HasMaxLength(50);
            e.Property(s => s.ClientId).HasMaxLength(50);
            e.Property(s => s.CertificateThumbprint).HasMaxLength(100);
            e.Property(s => s.DriveId).HasMaxLength(200);
            e.Property(s => s.SiteUrl).HasMaxLength(400);
            e.Property(s => s.Library).HasMaxLength(100);
            e.Property(s => s.NewCertificateThumbprint).HasMaxLength(100);
        });

        // What was last sent to SharePoint, per instruktion. No key to Solutions: the row (and the files in _Arkiv)
        // outlives its instruktion. Not synced to the apps.
        modelBuilder.Entity<SharePointDocument>(e =>
        {
            e.ToTable("SharePointFiles");
            e.HasKey(d => new { d.SolutionId, d.AlarmId });
            e.Property(d => d.DriveId).HasMaxLength(200);
            e.Property(d => d.ItemId).HasMaxLength(100);
            e.Property(d => d.Path).HasMaxLength(400);
            e.Property(d => d.Hash).HasMaxLength(64);
            e.Property(d => d.Error).HasMaxLength(500);
        });
        modelBuilder.Entity<SharePointFolder>(e =>
        {
            e.ToTable("SharePointFolders");
            e.HasKey(f => f.Key);
            e.Property(f => f.Key).HasMaxLength(50);
            e.Property(f => f.DriveId).HasMaxLength(200);
            e.Property(f => f.ItemId).HasMaxLength(100);
            e.Property(f => f.Name).HasMaxLength(100);
        });

        // The pictures in the instruktioner. The texts point to them by name, so there is no key to Solutions.
        modelBuilder.Entity<Picture>(e =>
        {
            e.ToTable("Pictures");
            e.HasKey(p => p.Name);
            e.Property(p => p.Name).HasMaxLength(40);
        });

        // Alarms that came in by SMS, for Aviseringar and Statistik. Pruned to a year; not synced, no key to Alarms.
        modelBuilder.Entity<AlarmEvent>(e =>
        {
            e.ToTable("AlarmEvents");
            e.Property(x => x.Severity).HasMaxLength(20);
            e.Property(x => x.EquipmentTitle).HasMaxLength(200);
            e.Property(x => x.AlarmCode).HasMaxLength(50);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => x.ReceivedAt);
        });

        // Every incoming SMS, for "Inkomna SMS" under SMS-larm (unrecognised ones word for word). Pruned to a year;
        // admin only, not synced.
        modelBuilder.Entity<IncomingSms>(e =>
        {
            e.ToTable("IncomingSms");
            e.Property(s => s.From).HasMaxLength(50);
            e.Property(s => s.Message).HasMaxLength(2000);
            e.Property(s => s.Result).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.ResultText).HasMaxLength(500);
            e.Property(s => s.EquipmentTitle).HasMaxLength(200);
            e.Property(s => s.AlarmCode).HasMaxLength(50);
            e.Property(s => s.AlarmTitle).HasMaxLength(300);
            e.HasIndex(s => s.ReceivedAt);
            e.HasIndex(s => new { s.Result, s.ReceivedAt });
        });

        // The bin (Papperskorg): rows marked with a TrashBatchId are hidden from every query, so the API, the sync
        // snapshot (and with it every offline PC) and search all leave them out. Only TrashRepository looks past
        // the filters, with IgnoreQueryFilters().
        modelBuilder.Entity<TrashBatch>(e =>
        {
            e.ToTable("TrashBatches");
            e.Property(b => b.Kind).HasMaxLength(20);
            e.Property(b => b.Title).HasMaxLength(200);
            e.Property(b => b.AreaTitle).HasMaxLength(100);
        });
        modelBuilder.Entity<Area>(e =>
        {
            e.HasQueryFilter(a => a.TrashBatchId == null);
            e.HasOne<TrashBatch>().WithMany().HasForeignKey(a => a.TrashBatchId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Equipment>(e =>
        {
            e.HasQueryFilter(x => x.TrashBatchId == null);
            e.HasOne<TrashBatch>().WithMany().HasForeignKey(x => x.TrashBatchId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Alarm>(e =>
        {
            e.HasQueryFilter(a => a.TrashBatchId == null);
            e.HasOne<TrashBatch>().WithMany().HasForeignKey(a => a.TrashBatchId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Solution>(e =>
        {
            e.HasQueryFilter(s => s.TrashBatchId == null);
            e.HasOne<TrashBatch>().WithMany().HasForeignKey(s => s.TrashBatchId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Area>(e =>
        {
            e.HasIndex(a => a.Title).IsUnique();
            e.Property(a => a.Title).HasMaxLength(100);
        });

        modelBuilder.Entity<Equipment>(e =>
        {
            e.Property(eq => eq.Title).HasMaxLength(200);
            e.Property(eq => eq.Category).HasMaxLength(50);
            e.Property(eq => eq.EquipmentType).HasMaxLength(50);

            e.HasOne(eq => eq.Area)
                .WithMany(a => a.Equipment)
                .HasForeignKey(eq => eq.AreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlarmCode>(e =>
        {
            e.ToTable("AlarmCodes");
            // Stored upper case (AlarmText.NormaliseCode), so a plain unique index is case-insensitive in practice.
            e.Property(c => c.Code).HasMaxLength(50);
            e.HasIndex(c => c.Code).IsUnique();
        });

        modelBuilder.Entity<Alarm>(e =>
        {
            e.Property(a => a.Title).HasMaxLength(300);
            e.Property(a => a.Severity).HasMaxLength(20);
            // Existing rows become ordinary alarms (false) when the column is added.
            e.Property(a => a.IsAcknowledgeOnly).HasDefaultValue(false).HasSentinel(false);

            e.HasOne(a => a.Equipment)
                .WithMany(eq => eq.Alarms)
                .HasForeignKey(a => a.EquipmentId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(a => a.AlarmCode)
                .WithMany(c => c.Alarms)
                .HasForeignKey(a => a.AlarmCodeId)
                .OnDelete(DeleteBehavior.Restrict);

            // One alarm per code on a unit. SQLite treats NULLs as distinct, so alarms without a code are not limited.
            e.HasIndex(a => new { a.EquipmentId, a.AlarmCodeId }).IsUnique();
        });

        modelBuilder.Entity<Solution>(e =>
        {
            e.Property(s => s.Title).HasMaxLength(300);
            e.Property(s => s.EstimatedTime).HasMaxLength(50);
            e.Ignore(s => s.Version);

            // Many-to-many: one solution can be shared by several alarms (the same fault on several units).
            e.HasMany(s => s.Alarms)
                .WithMany(a => a.Solutions)
                .UsingEntity<AlarmSolution>(
                    l => l.HasOne(x => x.Alarm).WithMany().HasForeignKey(x => x.AlarmId).OnDelete(DeleteBehavior.Cascade),
                    r => r.HasOne(x => x.Solution).WithMany().HasForeignKey(x => x.SolutionId).OnDelete(DeleteBehavior.Cascade),
                    j =>
                    {
                        j.ToTable("AlarmSolutions");
                        j.HasKey(x => new { x.AlarmId, x.SolutionId });
                        j.HasIndex(x => x.SolutionId);
                        // A link counts only while both ends are out of the bin.
                        j.HasQueryFilter(x => x.Alarm.TrashBatchId == null && x.Solution.TrashBatchId == null);
                    });
        });
    }
}

internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

internal sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
    v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v.Value : v.Value.ToUniversalTime()) : v,
    v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
