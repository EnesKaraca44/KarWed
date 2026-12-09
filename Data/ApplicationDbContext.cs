using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using dugunsalonu.Models;
using Microsoft.AspNetCore.Identity;

namespace dugunsalonu.Data
{
    public class ApplicationDbContext : IdentityDbContext<IdentityUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<WeddingEvent> WeddingEvents { get; set; }
        public DbSet<GuestEntry> GuestEntries { get; set; }
        public DbSet<PaymentRecord> PaymentRecords { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<WeddingEvent>(e =>
            {
                // Misafir linkleri slug ile çözülür: benzersiz olmalı ve hızlı aranmalı.
                e.HasIndex(x => x.Slug).IsUnique();
                e.HasIndex(x => x.UserId);
                e.Property(x => x.ThemeColor).HasDefaultValue("#D4AF37");
                e.Property(x => x.EventType).HasDefaultValue(EventTypes.Wedding);
                e.Property(x => x.RequireModeration).HasDefaultValue(true);
                e.Property(x => x.AllowMessages).HasDefaultValue(true);
            });

            builder.Entity<GuestEntry>(e =>
            {
                // Albüm / moderasyon / slayt sorguları: EventId + IsApproved + UploadedAt
                e.HasIndex(x => new { x.EventId, x.IsApproved, x.UploadedAt });
                e.HasOne(x => x.WeddingEvent)
                    .WithMany()
                    .HasForeignKey(x => x.EventId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<PaymentRecord>(e =>
            {
                e.HasIndex(x => x.UserId);
                e.HasIndex(x => x.EventId);
            });
        }
    }
}
