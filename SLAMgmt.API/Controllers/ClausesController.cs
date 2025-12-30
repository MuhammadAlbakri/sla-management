using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Dtos;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ClausesController : ControllerBase
{
    private readonly AppDbContext _db;
    public ClausesController(AppDbContext db) => _db = db;

    // GET: /api/clauses?search=...&page=1&pageSize=20
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 200) pageSize = 200;

        var q = _db.Clauses.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(c =>
                EF.Functions.Like(c.Title, $"%{s}%") ||
                EF.Functions.Like(c.Body, $"%{s}%") ||
                EF.Functions.Like(c.Category, $"%{s}%"));
        }

        var total = await q.CountAsync();

        var items = await q
            .OrderBy(c => c.Title)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new ClauseResponseDto
            {
                Id = c.Id,
                Title = c.Title,
                Body = c.Body,
                Category = c.Category,
                IsActive = c.IsStandard
            })
            .ToListAsync();

        return Ok(new { total, page, pageSize, items });
    }

    // GET: /api/clauses/123
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var c = await _db.Clauses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return c is null
            ? NotFound()
            : Ok(new ClauseResponseDto
            {
                Id = c.Id,
                Title = c.Title,
                Body = c.Body,
                Category = c.Category,
                IsActive = c.IsStandard
            });
    }

    // POST: /api/clauses
    [HttpPost]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Create([FromBody] ClauseCreateDto dto)
    {
        if (dto is null) return BadRequest("Body is required.");
        if (string.IsNullOrWhiteSpace(dto.Title)) return BadRequest("Title is required.");
        if (string.IsNullOrWhiteSpace(dto.Body)) return BadRequest("Body is required.");
        if (string.IsNullOrWhiteSpace(dto.Category)) return BadRequest("Category is required.");

        var title = dto.Title.Trim();
        var category = dto.Category.Trim();

        // Optional uniqueness: prevent exact dup of (Title, Category)
        var dup = await _db.Clauses.AnyAsync(c =>
            c.Title == title && c.Category == category);
        if (dup) return Conflict("A clause with the same Title and Category already exists.");

        var e = new Clause
        {
            Title = title,
            Body = dto.Body,
            Category = category,
            IsStandard = dto.IsActive
        };

        _db.Clauses.Add(e);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = e.Id }, new { e.Id });
    }

    // PUT: /api/clauses/123
    [HttpPut("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Update(int id, [FromBody] ClauseUpdateDto dto)
    {
        if (dto is null) return BadRequest("Body is required.");
        if (id != dto.Id) return BadRequest("ID mismatch.");
        if (string.IsNullOrWhiteSpace(dto.Title)) return BadRequest("Title is required.");
        if (string.IsNullOrWhiteSpace(dto.Body)) return BadRequest("Body is required.");
        if (string.IsNullOrWhiteSpace(dto.Category)) return BadRequest("Category is required.");

        var e = await _db.Clauses.FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();

        var title = dto.Title.Trim();
        var category = dto.Category.Trim();

        // Optional uniqueness: exclude self
        var dup = await _db.Clauses.AnyAsync(c =>
            c.Id != id && c.Title == title && c.Category == category);
        if (dup) return Conflict("Another clause with the same Title and Category exists.");

        e.Title = title;
        e.Body = dto.Body;
        e.Category = category;
        e.IsStandard = dto.IsActive;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // DELETE: /api/clauses/123
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await _db.Clauses.FindAsync(id);
        if (e is null) return NotFound();

        _db.Clauses.Remove(e);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
