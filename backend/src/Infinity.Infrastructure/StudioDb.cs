using Infinity.Domain;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Infrastructure;

public sealed class StudioDb(DbContextOptions<StudioDb> options) : IdentityUserContext<StaffUser, Guid>(options)
{
    public DbSet<StaffSession> StaffSessions => Set<StaffSession>();
    public DbSet<AccessEvent> AccessEvents => Set<AccessEvent>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<Variant> Variants => Set<Variant>();
    public DbSet<StudioRequest> Requests => Set<StudioRequest>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<ContactTask> ContactTasks => Set<ContactTask>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerContact> CustomerContacts => Set<CustomerContact>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<CustomerVehicle> CustomerVehicles => Set<CustomerVehicle>();
    public DbSet<CustomerCommand> CustomerCommands => Set<CustomerCommand>();
    public DbSet<RequestEvent> Events => Set<RequestEvent>();
    public DbSet<InspectionShift> Shifts => Set<InspectionShift>();
    public DbSet<InspectionPlan> Plans => Set<InspectionPlan>();
    public DbSet<ResourceBlock> ResourceBlocks => Set<ResourceBlock>();
    public DbSet<VisitReminder> VisitReminders => Set<VisitReminder>();
    public DbSet<CalendarCommand> CalendarCommands => Set<CalendarCommand>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<InspectionReport> InspectionReports => Set<InspectionReport>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<WorkRecord> WorkRecords => Set<WorkRecord>();
    public DbSet<JobPhoto> Photos => Set<JobPhoto>();
    public DbSet<PhotoGrant> PhotoGrants => Set<PhotoGrant>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<MessageAttempt> Attempts => Set<MessageAttempt>();
    public DbSet<ServiceRule> ServiceRules => Set<ServiceRule>();
    public DbSet<StudioDay> StudioDays => Set<StudioDay>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.ConfigureCalendar();
        model.Entity<InspectionShift>().HasOne<InspectionShift>().WithMany().HasForeignKey(s => s.ResumeShiftId)
            .OnDelete(DeleteBehavior.Restrict);
        model.ConfigureQuotes();
        model.Entity<ServiceRule>().HasIndex(r => new { r.ServiceId, r.Revision }).IsUnique();
        model.Entity<ServiceRule>().HasOne<Service>().WithMany().HasForeignKey(r => r.ServiceId);
        model.Entity<StudioDay>().HasKey(r => new { r.Date, r.Revision });
        model.Entity<JobPhoto>().HasOne<InspectionPlan>().WithMany().HasForeignKey(p => p.PlanId);
        model.Entity<JobPhoto>().HasIndex(p => p.DeleteAt);
        model.Entity<PhotoGrant>().HasOne<JobPhoto>().WithMany().HasForeignKey(g => g.PhotoId);
        model.Entity<Delivery>().HasIndex(d => d.Key).IsUnique();
        model.Entity<Delivery>().HasIndex(d => new { d.Status, d.DueAt });
        model.Entity<Delivery>().HasOne<StudioRequest>().WithMany().HasForeignKey(d => d.RequestId);
        model.Entity<MessageAttempt>().HasOne<Delivery>().WithMany().HasForeignKey(a => a.DeliveryId);
        model.Entity<StudioRequest>().HasIndex(r => r.RestoresId).IsUnique();
        model.Entity<StudioRequest>().HasOne<StudioRequest>().WithMany().HasForeignKey(r => r.RestoresId)
            .OnDelete(DeleteBehavior.Restrict);
        model.Entity<StaffUser>().Property(u => u.Role).HasConversion<string>();
        model.Entity<StaffSession>().HasOne<StaffUser>().WithMany().HasForeignKey(s => s.UserId);
        model.Entity<StaffSession>().HasIndex(s => s.ExpiresAt);
        model.Entity<AccessEvent>().HasIndex(e => new { e.ActorId, e.At });
        model.Entity<Variant>().HasKey(v => new { v.ServiceId, v.Id });
        model.Entity<Service>().HasMany(s => s.Variants).WithOne().HasForeignKey(v => v.ServiceId);
        model.Entity<Submission>().HasKey(s => s.RequestId);
        model.Entity<Submission>().HasIndex(s => s.AttemptHash).IsUnique();
        var request = model.Entity<StudioRequest>();
        request.Property(r => r.GroupCode).HasDefaultValue("main");
        request.HasOne<StaffUser>().WithMany().HasForeignKey(r => r.AssignedManagerId).OnDelete(DeleteBehavior.Restrict);
        request.HasOne<Service>().WithMany().HasForeignKey(r => r.ServiceId).OnDelete(DeleteBehavior.Restrict);
        request.HasOne(r => r.Submission).WithOne().HasForeignKey<Submission>(s => s.RequestId);
        request.HasMany(r => r.Tasks).WithOne().HasForeignKey(t => t.RequestId);
        request.HasOne<StudioRequest>().WithMany().HasForeignKey(r => r.DuplicateOfId).OnDelete(DeleteBehavior.Restrict);
        request.HasIndex(r => new { r.GroupCode, r.Status, r.AssignedManagerId });
        var tasks = model.Entity<ContactTask>();
        tasks.HasIndex(t => t.RequestId, "UX_OpenTask").IsUnique().HasFilter("\"Status\" = 'open'");
        tasks.HasIndex(t => t.RequestId, "UX_FirstTask").IsUnique().HasFilter("\"Kind\" = 'first_contact'");
        tasks.HasIndex(t => t.DueAt).HasFilter("\"Status\" = 'open'");
        model.Entity<RequestEvent>().HasIndex(e => e.KeyHash).IsUnique().HasFilter("\"KeyHash\" IS NOT NULL");
        model.Entity<RequestNote>().HasKey(n => n.EventId);
        model.Entity<RequestEvent>().HasOne(e => e.Note).WithOne().HasForeignKey<RequestNote>(n => n.EventId);
        request.HasMany(r => r.Events).WithOne().HasForeignKey(e => e.RequestId);
        request.Property(r => r.Version).IsConcurrencyToken();
        request.HasOne(r => r.Customer).WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
        request.HasOne<Vehicle>().WithMany().HasForeignKey(r => r.VehicleId).OnDelete(DeleteBehavior.Restrict);
        request.HasMany(r => r.Contacts).WithOne().HasForeignKey(c => c.RequestId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ContactTask>().HasOne<StaffUser>().WithMany().HasForeignKey(t => t.AssignedManagerId)
            .OnDelete(DeleteBehavior.Restrict);
        model.Entity<Customer>().Property(c => c.Version).IsConcurrencyToken();
        model.Entity<Vehicle>().Property(v => v.Version).IsConcurrencyToken();
        model.Entity<CustomerCommand>().HasKey(c => c.KeyHash);
        var contact = model.Entity<CustomerContact>();
        contact.HasOne<Customer>().WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Restrict);
        contact.HasIndex(c => c.RequestId).IsUnique().HasFilter("\"EndedAt\" IS NULL");
        contact.HasIndex(c => c.Phone).HasFilter("\"EndedAt\" IS NULL");
        var link = model.Entity<CustomerVehicle>();
        link.HasOne<Customer>().WithMany().HasForeignKey(l => l.CustomerId).OnDelete(DeleteBehavior.Restrict);
        link.HasOne<Vehicle>().WithMany().HasForeignKey(l => l.VehicleId).OnDelete(DeleteBehavior.Restrict);
        link.HasIndex(l => new { l.CustomerId, l.VehicleId }).IsUnique().HasFilter("\"EndedAt\" IS NULL");

        void Seed(int position, string id, string name, bool multiple, params (string Id, string Name)[] variants)
        {
            model.Entity<Service>().HasData(new Service
            {
                Id = id, Name = name, Position = position, Multiple = multiple, Available = true
            });
            model.Entity<Variant>().HasData(variants.Select((v, i) => new Variant
            {
                Id = v.Id, Name = v.Name, ServiceId = id, Position = i, Available = true
            }));
        }

        Seed(1, "ppf", "Антигравийная пленка", false,
            ("zones", "Отдельные зоны"), ("front", "Передняя часть"), ("body", "Весь кузов"));
        Seed(2, "ceramic", "Керамическое покрытие", false,
            ("body", "Кузов"), ("wheels", "Диски"), ("both", "Кузов и диски"));
        Seed(3, "polishing", "Полировка кузова", true,
            ("haze", "Тусклость"), ("swirls", "Паутинка"), ("scratches", "Глубокие царапины"));
        Seed(4, "interior", "Детейлинг салона", true,
            ("seats", "Сиденья"), ("wheel", "Руль"), ("textile", "Текстиль"), ("trim", "Декор"));
        Seed(5, "vinyl", "Оклейка винилом", false,
            ("gloss", "Глянец"), ("satin", "Сатин"), ("matte", "Матовый"));
        Seed(6, "chrome-delete", "Антихром", true,
            ("trim", "Молдинги"), ("windows", "Окантовка окон"), ("grille", "Решетка"));
    }
}
