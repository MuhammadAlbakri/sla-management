using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SbusController : ControllerBase
{
    private readonly AppDbContext _db;
    public SbusController(AppDbContext db) => _db = db;

    // GET: /api/sbus
    // Global reference data, read-only
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List()
    {
        var items = await _db.SBUs
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Name })
            .ToListAsync();

        return Ok(items);
    }
}
