using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Dtos;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class TemplatesController : ControllerBase
{
    private readonly AppDbContext _db;
    public TemplatesController(AppDbContext db) => _db = db;

    private int CurrentUserId() =>
        int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    // GET /api/templates?search=...
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List([FromQuery] string? search = null)
    {
        var q = _db.Templates.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(t => t.Name.Contains(s) ||
                             (t.Description != null && t.Description.Contains(s)));
        }

        var items = await q
            .OrderBy(t => t.Name)
            .Select(t => new TemplateResponseDto
            {
                Id = t.Id,
                Name = t.Name,
                Description = t.Description,
                JsonDefinition = t.JsonDefinition,
                CreatedBy = t.CreatedBy,
                CreatedAt = t.CreatedAt
            })
            .ToListAsync();

        return Ok(items);
    }

    // GET /api/templates/{id}
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var t = await _db.Templates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return t is null
            ? NotFound()
            : Ok(new TemplateResponseDto
            {
                Id = t.Id,
                Name = t.Name,
                Description = t.Description,
                JsonDefinition = t.JsonDefinition,
                CreatedBy = t.CreatedBy,
                CreatedAt = t.CreatedAt
            });
    }

    // POST /api/templates
    [HttpPost]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Create([FromBody] TemplateCreateDto dto)
    {
        if (dto is null) return BadRequest("Body is required.");
        if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest("Name is required.");

        // Optional uniqueness on Name
        var dup = await _db.Templates.AnyAsync(t => t.Name == dto.Name);
        if (dup) return Conflict("A template with this Name already exists.");

        var e = new Template
        {
            Name = dto.Name.Trim(),
            Description = dto.Description,
            JsonDefinition = dto.JsonDefinition,
            CreatedBy = CurrentUserId(),
            CreatedAt = DateTime.UtcNow
        };

        _db.Templates.Add(e);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = e.Id }, new { e.Id });
    }

    // PUT /api/templates/{id}
    [HttpPut("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Update(int id, [FromBody] TemplateUpdateDto dto)
    {
        if (dto is null) return BadRequest("Body is required.");
        if (id != dto.Id) return BadRequest("ID mismatch.");
        if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest("Name is required.");

        var e = await _db.Templates.FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();

        // Optional uniqueness on Name
        var dup = await _db.Templates.AnyAsync(t => t.Id != id && t.Name == dto.Name);
        if (dup) return Conflict("Another template with this Name already exists.");

        e.Name = dto.Name.Trim();
        e.Description = dto.Description;
        e.JsonDefinition = dto.JsonDefinition;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // DELETE /api/templates/{id}
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await _db.Templates.FindAsync(id);
        if (e is null) return NotFound();

        _db.Templates.Remove(e);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
