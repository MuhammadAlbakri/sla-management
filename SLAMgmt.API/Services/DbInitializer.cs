using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging; // <-- use this ILogger
using SLAMgmt.Domain;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Services;

public static class DbInitializer
{
    // Rename parameter to avoid name clashes with variables and folder "Services"
    public static async Task InitializeAsync(IServiceProvider provider, ILogger logger)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // 1) Apply migrations
        await db.Database.MigrateAsync();

        // 2) Roles
        var roles = new[] { "Platform Admin", "IT Executive", "SBU Account Manager", "SBU Demand Manager" };
        foreach (var name in roles)
        {
            if (!await db.Roles.AnyAsync(r => r.Name == name))
                db.Roles.Add(new Role { Name = name });
        }
        await db.SaveChangesAsync();

        var rPlatform = await db.Roles.SingleAsync(r => r.Name == "Platform Admin");
        var rItExec = await db.Roles.SingleAsync(r => r.Name == "IT Executive");
        var rSbuAM = await db.Roles.SingleAsync(r => r.Name == "SBU Account Manager");
        var rSbuDM = await db.Roles.SingleAsync(r => r.Name == "SBU Demand Manager");

        // 3) SBUs — real names
        var sbuNames = new[]
        {
            "Saudia Holding",
            "Saudia Technical",
            "Saudia Academy",
            "Saudia Real Estate",
            "Saudia Haj & Umrah",
            "Saudia Cargo",
            "Saudia Private",
            "Saudia Royal Fleet",
            "FlyAdeal",
            "SGS",
            "SAL",
            "Catrion",
            "Faqeeh Medical"
        };

        foreach (var name in sbuNames)
        {
            if (!await db.SBUs.AnyAsync(s => s.Name == name))
                db.SBUs.Add(new Sbu { Name = name });
        }
        await db.SaveChangesAsync();

        // Use Saudia Holding as your primary SBU for SBU-scoped membership
        var primarySbu = await db.SBUs.FirstAsync(s => s.Name == "Saudia Holding");

        // 4) YOUR REAL ACCOUNT
        var myEmail = "mualbakri@saudia.com";
        var myDisplay = "Muhammad Albakri";

        var me = await db.Users.FirstOrDefaultAsync(u => u.Email == myEmail);
        if (me is null)
        {
            me = new User { UPN = myEmail, Email = myEmail, DisplayName = myDisplay };
            db.Users.Add(me);
            await db.SaveChangesAsync();
        }

        await EnsureUserRole(db, me.Id, rPlatform.Id);                         // global admin
        await EnsureSbuUser(db, me.Id, primarySbu.Id, "SBU Account Manager");  // SBU-scoped AM

        // 5) Optional demo users (keep or remove)
        await SeedUserIfMissing(db, "admin@demo.local", "Platform Admin", rPlatform, primarySbu);
        await SeedUserIfMissing(db, "exec@demo.local", "IT Executive", rItExec, primarySbu, globalRoleAssign: true);
        await SeedUserIfMissing(db, "am@demo.local", "SBU Account Manager", rSbuAM, primarySbu);
        await SeedUserIfMissing(db, "dm@demo.local", "SBU Demand Manager", rSbuDM, primarySbu);

        // 6) DO NOT seed Services (dbo.Services already populated)

        // 6b) Seed default prices ONLY IF there are no prices yet (non-destructive)
        if (!await db.ServicePrices.AnyAsync())
        {
            var effectiveToday = DateOnly.FromDateTime(DateTime.UtcNow.Date).ToDateTime(TimeOnly.MinValue);
            var serviceIds = await db.Services.AsNoTracking().Select(s => s.Id).ToListAsync();

            foreach (var sid in serviceIds)
            {
                db.ServicePrices.Add(new ServicePrice
                {
                    ServiceId = sid,
                    Price = 100m,        // default; adjust if you like
                    Currency = "SAR",
                    EffectiveFrom = effectiveToday,
                    EffectiveTo = null
                });
            }

            await db.SaveChangesAsync();
            logger.LogInformation("Seeded default prices for {Count} services.", serviceIds.Count);
        }

        // 7) Clause library
        if (!await db.Clauses.AnyAsync())
        {
            db.Clauses.AddRange(
                new Clause { Category = "General", Title = "Confidentiality", Body = "Both parties shall keep information confidential.", IsStandard = true },
                new Clause { Category = "SLA", Title = "Availability", Body = "Service availability shall be 99.9% monthly.", IsStandard = true },
                new Clause { Category = "Support", Title = "Response Time", Body = "Critical incidents responded within 30 minutes.", IsStandard = true }
            );
            await db.SaveChangesAsync();
        }

        // 8) KPI types
        if (!await db.KpiTypes.AnyAsync())
        {
            db.KpiTypes.AddRange(
                new KpiType { Code = "AVAIL", Name = "Availability", Unit = "%", DefaultTarget = 99.90m },
                new KpiType { Code = "RESP", Name = "Response Time", Unit = "min", DefaultTarget = 30m },
                new KpiType { Code = "RESO", Name = "Resolution", Unit = "hrs", DefaultTarget = 4m }
            );
            await db.SaveChangesAsync();
        }

        // 9) Templates (for builder)
        if (!await db.Templates.AnyAsync())
        {
            db.Templates.Add(new Template
            {
                Name = "Standard IT SLA",
                Description = "Base template with common sections",
                JsonDefinition = "{\"sections\":[\"Services\",\"KPIs\",\"Clauses\"]}",
                CreatedBy = me.Id,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        logger.LogInformation("Database initialized.");
    }

    private static async Task EnsureUserRole(AppDbContext db, int userId, int roleId)
    {
        if (!await db.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.RoleId == roleId))
        {
            db.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleId });
            await db.SaveChangesAsync();
        }
    }

    private static async Task EnsureSbuUser(AppDbContext db, int userId, int sbuId, string roleName)
    {
        if (!await db.SbuUsers.AnyAsync(su => su.UserId == userId && su.SbuId == sbuId))
        {
            db.SbuUsers.Add(new SbuUser { UserId = userId, SbuId = sbuId, Role = roleName });
            await db.SaveChangesAsync();
        }
    }

    private static async Task SeedUserIfMissing(AppDbContext db, string email, string sbuRoleName, Role globalRole, Sbu sbu, bool globalRoleAssign = false)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Email == email);
        if (u is null)
        {
            u = new User { UPN = email, Email = email, DisplayName = email.Split('@')[0] };
            db.Users.Add(u);
            await db.SaveChangesAsync();
        }

        if (globalRoleAssign)
            await EnsureUserRole(db, u.Id, globalRole.Id);

        await EnsureSbuUser(db, u.Id, sbu.Id, sbuRoleName);
    }
}
