using Infinity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Infrastructure;

public static class QuoteStore
{
    public static void ConfigureQuotes(this ModelBuilder model)
    {
        var inspection = model.Entity<Inspection>();
        inspection.HasKey(i => i.PlanId);
        inspection.HasOne<InspectionPlan>().WithOne().HasForeignKey<Inspection>(i => i.PlanId)
            .OnDelete(DeleteBehavior.Restrict);
        inspection.HasOne<Vehicle>().WithMany().HasForeignKey(i => i.VehicleId).OnDelete(DeleteBehavior.Restrict);
        inspection.HasMany(i => i.Reports).WithOne().HasForeignKey(r => r.PlanId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<InspectionReport>().HasIndex(r => new { r.PlanId, r.Revision }).IsUnique();

        var quote = model.Entity<Quote>();
        quote.HasKey(q => new { q.RequestId, q.Number });
        quote.HasOne<StudioRequest>().WithMany().HasForeignKey(q => q.RequestId).OnDelete(DeleteBehavior.Restrict);
        quote.HasOne<InspectionReport>().WithMany().HasForeignKey(q => q.ReportId).OnDelete(DeleteBehavior.Restrict);
        quote.HasOne<Quote>().WithMany().HasForeignKey(q => new { q.RequestId, q.BaseNumber })
            .OnDelete(DeleteBehavior.Restrict);
        quote.HasIndex(q => q.RequestId, "UX_OfferedQuote").IsUnique().HasFilter("\"Status\" = 'offered'");
        quote.HasIndex(q => q.RequestId, "UX_AcceptedQuote").IsUnique().HasFilter("\"Status\" = 'accepted'");
        quote.Property(q => q.Total).HasPrecision(18, 2);
        quote.HasMany(q => q.Lines).WithOne().HasForeignKey(l => new { l.RequestId, l.QuoteNumber });
        var line = model.Entity<QuoteLine>();
        line.HasKey(l => new { l.RequestId, l.QuoteNumber, l.Position });
        line.Property(l => l.UnitPrice).HasPrecision(18, 2);
        model.Entity<InspectionShift>().Property(s => s.Purpose).HasDefaultValue("inspection");
        var work = model.Entity<WorkRecord>();
        work.HasIndex(w => new { w.PlanId, w.Sequence }).IsUnique();
        work.HasOne<InspectionPlan>().WithMany().HasForeignKey(w => w.PlanId).OnDelete(DeleteBehavior.Restrict);
        work.HasOne<Quote>().WithMany().HasForeignKey(w => new { w.RequestId, w.QuoteNumber })
            .OnDelete(DeleteBehavior.Restrict);
        model.Entity<InspectionPlan>().HasOne<Quote>().WithMany()
            .HasForeignKey(p => new { p.RequestId, p.QuoteNumber }).OnDelete(DeleteBehavior.Restrict);
    }

    public static Task<bool> HasQuote(this StudioDb db, long id, DateTimeOffset now, CancellationToken ct) =>
        db.Quotes.AnyAsync(q => q.RequestId == id &&
            (q.Status == "accepted" || (q.Status == "offered" && q.ValidUntil > now)), ct);
}
