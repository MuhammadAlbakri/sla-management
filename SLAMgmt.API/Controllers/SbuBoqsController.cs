using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Dtos;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SbuBoqController : ControllerBase
{
    private readonly AppDbContext _db;
    public SbuBoqController(AppDbContext db) => _db = db;

    // --- helpers -----------------------------------------------------------
    private int RequireSbuId()
    {
        var v = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
        if (!int.TryParse(v, out var id) || id <= 0)
            throw new UnauthorizedAccessException("Missing SBU scope.");
        return id;
    }
    private bool IsSameSbu(int sbuId) => sbuId == RequireSbuId();

    // GET: /api/SbuBoq?from=2025-01-01&to=2025-12-31&page=1&pageSize=20
    // Read-only, SBU-scoped
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        var sbud = RequireSbuId();

        var q = _db.SbuBoq.AsNoTracking().Where(x => x.SbuId == sbud);

        if (from.HasValue)
        {
            var f = DateOnly.FromDateTime(from.Value.Date);
            q = q.Where(x => x.PeriodEnd >= f);
        }
        if (to.HasValue)
        {
            var t = DateOnly.FromDateTime(to.Value.Date);
            q = q.Where(x => x.PeriodStart <= t);
        }

        var total = await q.CountAsync();

        var items = await q
            .OrderByDescending(x => x.PeriodStart)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new SbuBoqListItemDto
            {
                Id = x.Id,
                SbuId = x.SbuId,
                PeriodStart = x.PeriodStart,
                PeriodEnd = x.PeriodEnd,
                JsonDetails = x.JsonDetails,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync();

        return Ok(new { total, page, pageSize, items });
    }

    // GET: /api/SbuBoq/123  (read-only, SBU-scoped)
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var sbud = RequireSbuId();
        var e = await _db.SbuBoq.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.SbuId == sbud);
        return e is null ? NotFound() : Ok(e);
    }

    // POST: /api/SbuBoq  (create, SBU-scoped)
    [HttpPost]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Create([FromBody] SbuBoqCreateDto dto)
    {
        var sbud = RequireSbuId();
        if (dto.SbuId != sbud) return Forbid();

        if (!await _db.SBUs.AnyAsync(s => s.Id == dto.SbuId))
            return BadRequest("Invalid SbuId.");
        if (dto.PeriodEnd < dto.PeriodStart)
            return BadRequest("PeriodEnd must be >= PeriodStart.");

        var e = new SbuBoq
        {
            SbuId = dto.SbuId,
            PeriodStart = dto.PeriodStart,
            PeriodEnd = dto.PeriodEnd,
            JsonDetails = dto.JsonDetails ?? string.Empty,
            CreatedAt = DateTime.UtcNow
        };

        _db.SbuBoq.Add(e);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = e.Id }, new { e.Id });
    }

    // PUT: /api/SbuBoq/123  (update, SBU-scoped)
    [HttpPut("{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Update(int id, [FromBody] SbuBoqUpdateDto dto)
    {
        if (id != dto.Id) return BadRequest("ID mismatch.");
        if (dto.PeriodEnd < dto.PeriodStart)
            return BadRequest("PeriodEnd must be >= PeriodStart.");

        var e = await _db.SbuBoq.FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        if (!IsSameSbu(e.SbuId)) return Forbid();

        e.PeriodStart = dto.PeriodStart;
        e.PeriodEnd = dto.PeriodEnd;
        e.JsonDetails = dto.JsonDetails ?? string.Empty;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // DELETE: /api/SbuBoq/123  (delete, SBU-scoped)
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await _db.SbuBoq.FindAsync(id);
        if (e is null) return NotFound();
        if (!IsSameSbu(e.SbuId)) return Forbid();

        _db.SbuBoq.Remove(e);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
