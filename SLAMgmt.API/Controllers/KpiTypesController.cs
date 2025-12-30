using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Dtos;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class KpiTypesController : ControllerBase
{
    private readonly AppDbContext _db;
    public KpiTypesController(AppDbContext db) => _db = db;

    // GET /api/kpitypes?search=...
    // Reference data is global; read allowed to Viewer.
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List([FromQuery] string? search = null)
    {
        var q = _db.KpiTypes.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            q = q.Where(k =>
                k.Code.Contains(search) ||
                k.Name.Contains(search) ||
                k.Unit.Contains(search));
        }

        var items = await q
            .OrderBy(k => k.Name)
            .Select(k => new KpiTypeResponseDto
            {
                Id = k.Id,
                Code = k.Code,
                Name = k.Name,
                Unit = k.Unit,
                DefaultTarget = k.DefaultTarget
            })
            .ToListAsync();

        return Ok(items);
    }

    // GET /api/kpitypes/{id}
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var k = await _db.KpiTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return k is null
            ? NotFound()
            : Ok(new KpiTypeResponseDto
            {
                Id = k.Id,
                Code = k.Code,
                Name = k.Name,
                Unit = k.Unit,
                DefaultTarget = k.DefaultTarget
            });
    }

    // POST /api/kpitypes
    // Mutations restricted to PlatformAdmin.
    [HttpPost]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Create([FromBody] KpiTypeCreateDto dto)
    {
        var e = new KpiType
        {
            Code = dto.Code,
            Name = dto.Name,
            Unit = dto.Unit,
            DefaultTarget = dto.DefaultTarget
        };
        _db.KpiTypes.Add(e);
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = e.Id }, new { e.Id });
    }

    // PUT /api/kpitypes/{id}
    [HttpPut("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Update(int id, [FromBody] KpiTypeUpdateDto dto)
    {
        if (id != dto.Id) return BadRequest("ID mismatch.");

        var e = await _db.KpiTypes.FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();

        e.Code = dto.Code;
        e.Name = dto.Name;
        e.Unit = dto.Unit;
        e.DefaultTarget = dto.DefaultTarget;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // DELETE /api/kpitypes/{id}
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await _db.KpiTypes.FindAsync(id);
        if (e is null) return NotFound();

        _db.KpiTypes.Remove(e);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
