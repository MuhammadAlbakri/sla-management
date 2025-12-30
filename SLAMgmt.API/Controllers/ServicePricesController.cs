using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ServicePricesController : ControllerBase
{
    private readonly AppDbContext _db;
    public ServicePricesController(AppDbContext db) => _db = db;

    // GET: api/serviceprices?serviceId=1&activeOn=2025-08-24
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List([FromQuery] int? serviceId, [FromQuery] DateTime? activeOn)
    {
        var q = _db.ServicePrices.AsNoTracking();

        if (serviceId.HasValue)
            q = q.Where(x => x.ServiceId == serviceId.Value);

        if (activeOn is not null)
        {
            var day = activeOn.Value.Date;
            q = q.Where(x => x.EffectiveFrom <= day &&
                             (x.EffectiveTo == null || x.EffectiveTo >= day));
        }

        var rows = await q
            .OrderBy(x => x.ServiceId)
            .ThenByDescending(x => x.EffectiveFrom)
            .ToListAsync();

        return Ok(rows);
    }

    // GET: api/serviceprices/{id}
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var row = await _db.ServicePrices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return row is null ? NotFound() : Ok(row);
    }

    // GET: api/serviceprices/current?serviceId=1&on=2025-08-24
    [HttpGet("current")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Current([FromQuery] int serviceId, [FromQuery] DateTime? on = null)
    {
        var day = (on ?? DateTime.UtcNow).Date;

        var price = await _db.ServicePrices.AsNoTracking()
            .Where(x => x.ServiceId == serviceId
                        && x.EffectiveFrom <= day
                        && (x.EffectiveTo == null || x.EffectiveTo >= day))
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

        return price is null ? NotFound() : Ok(price);
    }

    // POST: api/serviceprices
    [HttpPost]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Create([FromBody] ServicePrice dto)
    {
        if (dto is null) return BadRequest("Body is required.");
        if (dto.Price <= 0) return BadRequest("Price must be > 0.");

        // normalize dates
        dto.EffectiveFrom = dto.EffectiveFrom.Date;
        if (dto.EffectiveTo is not null) dto.EffectiveTo = dto.EffectiveTo.Value.Date;

        if (dto.EffectiveTo is not null && dto.EffectiveTo.Value < dto.EffectiveFrom)
            return BadRequest("EffectiveTo must be >= EffectiveFrom.");

        if (!await _db.Services.AnyAsync(s => s.Id == dto.ServiceId))
            return BadRequest("Invalid ServiceId.");

        // Unique (ServiceId, EffectiveFrom)
        var exists = await _db.ServicePrices.AnyAsync(x =>
            x.ServiceId == dto.ServiceId && x.EffectiveFrom == dto.EffectiveFrom);
        if (exists) return Conflict("A price already exists for this ServiceId on that EffectiveFrom date.");

        // Prevent overlapping periods for the same service
        var from = dto.EffectiveFrom;
        DateTime? to = dto.EffectiveTo; // null means open-ended
        var overlap = await _db.ServicePrices.AnyAsync(x =>
            x.ServiceId == dto.ServiceId &&
            x.EffectiveFrom <= (to ?? DateTime.MaxValue) &&
            (x.EffectiveTo ?? DateTime.MaxValue) >= from);
        if (overlap) return Conflict("Overlapping price period exists for this service.");

        _db.ServicePrices.Add(dto);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    // PUT: api/serviceprices/{id}
    [HttpPut("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Update(int id, [FromBody] ServicePrice dto)
    {
        if (dto is null) return BadRequest("Body is required.");
        if (id != dto.Id) return BadRequest("ID mismatch.");
        if (dto.Price <= 0) return BadRequest("Price must be > 0.");

        // normalize dates
        dto.EffectiveFrom = dto.EffectiveFrom.Date;
        if (dto.EffectiveTo is not null) dto.EffectiveTo = dto.EffectiveTo.Value.Date;

        if (dto.EffectiveTo is not null && dto.EffectiveTo.Value < dto.EffectiveFrom)
            return BadRequest("EffectiveTo must be >= EffectiveFrom.");

        var row = await _db.ServicePrices.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();

        // uniqueness for (ServiceId, EffectiveFrom)
        var duplicate = await _db.ServicePrices.AnyAsync(x =>
            x.Id != id && x.ServiceId == dto.ServiceId && x.EffectiveFrom == dto.EffectiveFrom);
        if (duplicate) return Conflict("Another row already uses this ServiceId + EffectiveFrom.");

        // overlap check excluding self
        var from = dto.EffectiveFrom;
        DateTime? to = dto.EffectiveTo;
        var overlap = await _db.ServicePrices.AnyAsync(x =>
            x.Id != id &&
            x.ServiceId == dto.ServiceId &&
            x.EffectiveFrom <= (to ?? DateTime.MaxValue) &&
            (x.EffectiveTo ?? DateTime.MaxValue) >= from);
        if (overlap) return Conflict("Overlapping price period exists for this service.");

        row.ServiceId = dto.ServiceId;
        row.Price = dto.Price;
        row.Currency = dto.Currency;
        row.EffectiveFrom = dto.EffectiveFrom;
        row.EffectiveTo = dto.EffectiveTo;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // DELETE: api/serviceprices/{id}
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.ServicePrices.FindAsync(id);
        if (row is null) return NotFound();

        _db.ServicePrices.Remove(row);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
