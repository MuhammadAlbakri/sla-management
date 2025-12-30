using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Domain;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Infrastructure.Security;

public sealed class CurrentContext : ICurrentContext
{
    private readonly IHttpContextAccessor _http;
    private readonly AppDbContext _db;
    private readonly Lazy<SbuUser?> _sbuUser;

    public CurrentContext(IHttpContextAccessor http, AppDbContext db)
    {
        _http = http;
        _db = db;
        _sbuUser = new Lazy<SbuUser?>(LoadSbuUserForRequest);
    }

    public int UserId
    {
        get
        {
            var uid = GetClaim("uid") ?? GetClaim(ClaimTypes.NameIdentifier);
            return int.TryParse(uid, out var id) ? id : 0;
        }
    }

    public string UserUpn => GetClaim(ClaimTypes.Upn) ?? GetClaim(ClaimTypes.NameIdentifier) ?? string.Empty;

    public int? CurrentSbuId
    {
        get
        {
            // First try X-SBU header (for dynamic SBU switching)
            var headerSbu = _http.HttpContext?.Request.Headers["X-SBU"].FirstOrDefault();
            if (int.TryParse(headerSbu, out var headerId) && headerId > 0)
                return headerId;

            // Fallback to JWT claims (for backward compatibility)
            var s = GetClaim("sbu") ?? GetClaim("sbuId");
            return int.TryParse(s, out var id) ? id : (int?)null;
        }
    }


    // -------- Global roles (UserRole) --------
    public bool IsPlatformAdmin => User.IsInRole("Platform Admin");
    public bool IsItExecutive => User.IsInRole("IT Executive");

    // -------- SBU-scoped roles (SbuUser.Role evaluated for CurrentSbuId) --------
    public bool IsSbuAccountManager => IsPlatformAdmin || _sbuUser.Value?.Role == "SBU Account Manager";

    public bool IsSbuDemandManager => _sbuUser.Value?.Role == "SBU Demand Manager";

    // -------- Convenience flags / aliases used by controllers/UI --------
    // Viewer = any of the four roles that can read
    public bool IsViewer => IsPlatformAdmin || IsItExecutive || IsSbuAccountManager || IsSbuDemandManager;

    // Back-compat aliases in case some code uses these names:
    public bool IsAccountManager => IsSbuAccountManager;
    public bool IsSbuManager => IsSbuDemandManager;

    public int RequireSbuId() => CurrentSbuId ?? throw new InvalidOperationException("No SBU selected for this request.");

    private ClaimsPrincipal User => _http.HttpContext?.User ?? new ClaimsPrincipal();
    private string? GetClaim(string type) => User.FindFirst(type)?.Value;

    private SbuUser? LoadSbuUserForRequest()
    {
        var sbuId = CurrentSbuId;
        if (sbuId == null || UserId == 0) return null;

        return _db.SbuUsers
                  .AsNoTracking()
                  .FirstOrDefault(x => x.UserId == UserId && x.SbuId == sbuId.Value);
    }
}
