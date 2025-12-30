using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ReportsController : ControllerBase
{
    private readonly AppDbContext _db;
    public ReportsController(AppDbContext db) => _db = db;

    // Pull SBU from caller claims (adjust claim type if yours differs)
    private int RequireSbuId()
    {
        var v = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
        if (!int.TryParse(v, out var id) || id <= 0)
            throw new UnauthorizedAccessException("Missing SBU scope.");
        return id;
    }

    // GET /api/reports/summary?from=2025-01-01&to=2025-12-31
    // Read-only, SBU-scoped.
    [HttpGet("summary")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Summary(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        var sbud = RequireSbuId();

        var qSlas = _db.SLAs.AsNoTracking().Where(s => s.SbuId == sbud);
        var qInv = _db.Invoices.AsNoTracking().Where(i => i.SbuId == sbud);

        // Date range filter for invoices (overlap-friendly)
        if (from.HasValue)
        {
            var f = DateOnly.FromDateTime(from.Value.Date);
            qInv = qInv.Where(i => i.PeriodEnd >= f);
        }
        if (to.HasValue)
        {
            var t = DateOnly.FromDateTime(to.Value.Date);
            qInv = qInv.Where(i => i.PeriodStart <= t);
        }

        var slasByStatus = await qSlas
            .GroupBy(s => s.Status)
            .Select(g => new { status = g.Key, count = g.Count() })
            .ToListAsync();

        var invoiceTotals = await qInv
            .GroupBy(i => i.Currency)
            .Select(g => new { currency = g.Key, total = g.Sum(x => x.Amount), count = g.Count() })
            .ToListAsync();

        // Top 10 services by summed quantity in SLAs FOR THIS SBU only
        var topServices = await _db.SlaServices.AsNoTracking()
            .Join(_db.SLAs.AsNoTracking().Where(s => s.SbuId == sbud),
                  ss => ss.SlaId,
                  s => s.Id,
                  (ss, s) => new { ss, s })
            .Join(_db.Services.AsNoTracking(),
                  x => x.ss.ServiceId,
                  svc => svc.Id,
                  (x, svc) => new { x.ss, svc })
            .GroupBy(x => new { x.svc.Id, x.svc.Name, x.ss.Unit })
            .Select(g => new
            {
                g.Key.Id,
                g.Key.Name,
                Unit = g.Key.Unit,
                Quantity = g.Sum(x => x.ss.Quantity)
            })
            .OrderByDescending(x => x.Quantity)
            .Take(10)
            .ToListAsync();

        return Ok(new
        {
            slasByStatus,
            invoiceTotals,
            topServices
        });
    }
}
