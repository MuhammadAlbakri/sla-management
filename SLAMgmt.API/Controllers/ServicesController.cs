using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ServicesController : ControllerBase
    {
        private readonly AppDbContext _context;
        public ServicesController(AppDbContext context) => _context = context;

        // GET: /api/services?search=&portfolio=&owner=&active=&page=1&pageSize=20
        [HttpGet]
        [Authorize(Policy = "Viewer")]
        public async Task<IActionResult> GetServices(
            [FromQuery] string? search = null,
            [FromQuery] string? portfolio = null,
            [FromQuery] string? owner = null,
            [FromQuery] bool? active = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20)
        {
            page = page < 1 ? 1 : page;
            pageSize = pageSize < 1 ? 20 : pageSize;

            var q = _context.Services.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                q = q.Where(x =>
                    x.Name.Contains(s) ||
                    x.Code.Contains(s) ||
                    (x.Description != null && x.Description.Contains(s)) ||
                    (x.Owner != null && x.Owner.Contains(s)) ||
                    (x.Portfolio != null && x.Portfolio.Contains(s)));
            }

            if (!string.IsNullOrWhiteSpace(portfolio))
            {
                var p = portfolio.Trim();
                q = q.Where(x => x.Portfolio != null && x.Portfolio.Contains(p));
            }

            if (!string.IsNullOrWhiteSpace(owner))
            {
                var o = owner.Trim();
                q = q.Where(x => x.Owner != null && x.Owner.Contains(o));
            }

            if (active.HasValue)
                q = q.Where(x => x.IsActive == active.Value);

            var total = await q.CountAsync();

            var items = await q
                .OrderBy(x => x.Name)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return Ok(new { total, page, pageSize, items });
        }

        // GET: /api/services/{id}
        [HttpGet("{id:int}")]
        [Authorize(Policy = "Viewer")]
        public async Task<IActionResult> GetService(int id)
        {
            var service = await _context.Services
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == id);

            return service is null ? NotFound() : Ok(service);
        }

        // POST: /api/services
        [HttpPost]
        [Authorize(Policy = "PlatformAdmin")]
        public async Task<IActionResult> CreateService([FromBody] Service service)
        {
            if (service is null) return BadRequest("Body is required.");
            if (string.IsNullOrWhiteSpace(service.Code) || string.IsNullOrWhiteSpace(service.Name))
                return BadRequest("Code and Name are required.");

            // unique Code or Name
            var exists = await _context.Services
                .AnyAsync(x => x.Code == service.Code || x.Name == service.Name);
            if (exists) return Conflict("A service with the same Code or Name already exists.");

            // sane defaults
            if (string.IsNullOrWhiteSpace(service.Unit)) service.Unit = "Unit";
            if (!service.IsActive) service.IsActive = true;

            _context.Services.Add(service);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(GetService), new { id = service.Id }, service);
        }

        // PUT: /api/services/{id}
        [HttpPut("{id:int}")]
        [Authorize(Policy = "PlatformAdmin")]
        public async Task<IActionResult> UpdateService(int id, [FromBody] Service service)
        {
            if (service is null) return BadRequest("Body is required.");
            if (id != service.Id) return BadRequest("Service ID mismatch.");
            if (string.IsNullOrWhiteSpace(service.Code) || string.IsNullOrWhiteSpace(service.Name))
                return BadRequest("Code and Name are required.");

            var e = await _context.Services.FirstOrDefaultAsync(x => x.Id == id);
            if (e is null) return NotFound();

            // prevent duplicate Code/Name (excluding self)
            var dup = await _context.Services
                .AnyAsync(x => x.Id != id && (x.Code == service.Code || x.Name == service.Name));
            if (dup) return Conflict("Another service with the same Code or Name exists.");

            // update allowed fields
            e.Code = service.Code;
            e.Name = service.Name;
            e.Description = service.Description;
            e.Unit = string.IsNullOrWhiteSpace(service.Unit) ? e.Unit : service.Unit;
            e.IsActive = service.IsActive;
            e.Owner = service.Owner;
            e.Portfolio = service.Portfolio;

            await _context.SaveChangesAsync();
            return NoContent();
        }

        // DELETE: /api/services/{id}
        [HttpDelete("{id:int}")]
        [Authorize(Policy = "PlatformAdmin")]
        public async Task<IActionResult> DeleteService(int id)
        {
            var e = await _context.Services.FindAsync(id);
            if (e is null) return NotFound();

            _context.Services.Remove(e);
            await _context.SaveChangesAsync();
            return NoContent();
        }
    }
}
