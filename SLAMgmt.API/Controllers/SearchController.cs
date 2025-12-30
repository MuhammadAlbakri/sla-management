using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SearchController : ControllerBase
    {
        private readonly AppDbContext _db;
        public SearchController(AppDbContext db) => _db = db;

        // --- helpers -------------------------------------------------------
        private int RequireSbuId()
        {
            var v = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
            if (!int.TryParse(v, out var id) || id <= 0)
                throw new UnauthorizedAccessException("Missing SBU scope.");
            return id;
        }

        // GET /api/search?term=network
        // Global libs (services/clauses/kpis/templates) are not SBU-bound.
        // SLAs must be filtered to caller's SBU.
        [HttpGet]
        [Authorize(Policy = "Viewer")]
        public async Task<IActionResult> Find([FromQuery] string term)
        {
            if (string.IsNullOrWhiteSpace(term))
                return BadRequest("term is required");

            term = term.Trim();

            // Services (master catalogue)
            var services = await _db.Services.AsNoTracking()
                .Where(s =>
                    s.Name.Contains(term) ||
                    s.Code.Contains(term) ||
                    (s.Description != null && s.Description.Contains(term)) ||
                    (s.Owner != null && s.Owner.Contains(term)) ||
                    (s.Portfolio != null && s.Portfolio.Contains(term))
                )
                .OrderBy(s => s.Name)
                .Take(20)
                .Select(s => new { type = "service", s.Id, s.Code, s.Name, s.Owner, s.Portfolio, s.Unit })
                .ToListAsync();

            // Clauses (library)
            var clauses = await _db.Clauses.AsNoTracking()
                .Where(c => c.Title.Contains(term) || c.Body.Contains(term) || c.Category.Contains(term))
                .OrderBy(c => c.Title)
                .Take(20)
                .Select(c => new { type = "clause", c.Id, c.Title, c.Category })
                .ToListAsync();

            // KPI types (library)
            var kpis = await _db.KpiTypes.AsNoTracking()
                .Where(k => k.Code.Contains(term) || k.Name.Contains(term) || k.Unit.Contains(term))
                .OrderBy(k => k.Name)
                .Take(20)
                .Select(k => new { type = "kpi", k.Id, k.Code, k.Name, k.Unit, k.DefaultTarget })
                .ToListAsync();

            // Templates (builder)
            var templates = await _db.Templates.AsNoTracking()
                .Where(t => t.Name.Contains(term) || (t.Description != null && t.Description.Contains(term)))
                .OrderBy(t => t.Name)
                .Take(20)
                .Select(t => new { type = "template", t.Id, t.Name, t.Description })
                .ToListAsync();

            // SLAs (documents) — SBU scoped
            var sbud = RequireSbuId();
            var slas = await _db.SLAs.AsNoTracking()
                .Where(s => s.SbuId == sbud && (s.Title.Contains(term) || s.Status.Contains(term)))
                .OrderByDescending(s => s.CreatedAt)
                .Take(20)
                .Select(s => new
                {
                    type = "sla",
                    s.Id,
                    s.Title,
                    s.Status,
                    s.SbuId,
                    s.MajorVersion,
                    s.MinorVersion,
                    s.EffectiveFrom,
                    s.EffectiveTo
                })
                .ToListAsync();

            return Ok(new { term, services, clauses, kpis, templates, slas });
        }

        // GET /api/search/sla/{slaId}?term=...
        // Search INSIDE a single SLA (must belong to caller's SBU)
        [HttpGet("sla/{slaId:int}")]
        [Authorize(Policy = "Viewer")]
        public async Task<IActionResult> Inside(int slaId, [FromQuery] string term)
        {
            if (string.IsNullOrWhiteSpace(term))
                return BadRequest(new { error = "term is required" });

            term = term.Trim();
            var sbud = RequireSbuId();

            // Enforce SLA ownership by SBU
            var allowed = await _db.SLAs.AsNoTracking()
                .AnyAsync(s => s.Id == slaId && s.SbuId == sbud);
            if (!allowed) return NotFound(new { error = "SLA not found." });

            // Services inside SLA (join SlaServices -> Services for names/desc)
            var svcMatches = await (
                from ss in _db.SlaServices.AsNoTracking().Where(x => x.SlaId == slaId)
                join s in _db.Services.AsNoTracking() on ss.ServiceId equals s.Id
                where s.Name.Contains(term)
                   || s.Code.Contains(term)
                   || (s.Description != null && s.Description.Contains(term))
                select new
                {
                    type = "service",
                    serviceId = s.Id,
                    s.Name,
                    s.Code,
                    unit = ss.Unit ?? s.Unit,
                    quantity = ss.Quantity,
                    priceAtSignature = ss.PriceAtSignature
                }
            )
            .Take(50)
            .ToListAsync();

            // Clauses inside SLA (use denormalized Title/Body on SlaClauses)
            var clauseMatches = await _db.SlaClauses.AsNoTracking()
                .Where(c => c.SlaId == slaId && (c.Title.Contains(term) || c.Body.Contains(term)))
                .OrderBy(c => c.Title)
                .Take(50)
                .Select(c => new { type = "clause", c.Id, c.Title })
                .ToListAsync();

            // KPIs inside SLA (SlaKpis -> KpiTypes for code/name/unit)
            var kpiMatches = await (
                from sk in _db.SlaKpis.AsNoTracking().Where(k => k.SlaId == slaId)
                join kt in _db.KpiTypes.AsNoTracking() on sk.KpiTypeId equals kt.Id
                where kt.Code.Contains(term) || kt.Name.Contains(term) || kt.Unit.Contains(term)
                select new
                {
                    type = "kpi",
                    kpiTypeId = kt.Id,
                    kt.Code,
                    kt.Name,
                    kt.Unit,
                    target = sk.Target,
                    window = sk.MeasurementWindow
                }
            )
            .Take(50)
            .ToListAsync();

            return Ok(new { term, slaId, services = svcMatches, clauses = clauseMatches, kpis = kpiMatches });
        }
    }
}
