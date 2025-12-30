using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;
using SLAMgmt.API.Infrastructure.Security; // ICurrentContext

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "Viewer")] // Platform Admin, IT Exec, SBU AM, SBU DM
public class ActivitiesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentContext _ctx;

    public ActivitiesController(AppDbContext db, ICurrentContext ctx)
    {
        _db = db;
        _ctx = ctx;
    }

    // GET /api/activities/sla/123?page=1&pageSize=50
    [HttpGet("sla/{slaId:int}")]
    public async Task<IActionResult> ListForSla(
        [FromRoute] int slaId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 50;
        if (pageSize > 200) pageSize = 200;

        var isAdmin = _ctx.IsPlatformAdmin || _ctx.IsItExecutive;

        // Non-admins must have this SLA in their CURRENT SBU
        if (!isAdmin)
        {
            var sbuId = _ctx.RequireSbuId();
            var ok = await _db.SLAs.AsNoTracking()
                .AnyAsync(s => s.Id == slaId && s.SbuId == sbuId);
            if (!ok) return Forbid();
        }
        else
        {
            var exists = await _db.SLAs.AsNoTracking().AnyAsync(s => s.Id == slaId);
            if (!exists) return NotFound();
        }

        var q = _db.SlaActivities.AsNoTracking().Where(a => a.SlaId == slaId);

        var total = await q.CountAsync();

        var items = await q
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(); // return the entity as-is to avoid property-name mismatches

        return Ok(new { total, page, pageSize, items });
    }
}
