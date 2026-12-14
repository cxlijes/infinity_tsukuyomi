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
    public DbSet<RequestEvent> Events => Set<RequestEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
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
        request.HasOne(r => r.FirstContact).WithOne().HasForeignKey<ContactTask>(t => t.RequestId);
        request.HasMany(r => r.Events).WithOne().HasForeignKey(e => e.RequestId);
        request.Property(r => r.Version).IsConcurrencyToken();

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
