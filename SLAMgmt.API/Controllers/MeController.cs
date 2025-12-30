using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Infrastructure.Security;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MeController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentContext _ctx;

    public MeController(AppDbContext db, ICurrentContext ctx)
    {
        _db = db;
        _ctx = ctx;
    }

    // GET /api/me
    // Read-only, available to anyone with Viewer access.
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> Get()
    {
        var uid = _ctx.UserId;

        var sbus = await _db.SbuUsers
            .Where(x => x.UserId == uid)
            .Select(x => new { x.SbuId, SbuName = x.Sbu!.Name, x.Role })
            .OrderBy(x => x.SbuName)
            .ToListAsync();

        return Ok(new
        {
            userId = uid,
            upn = _ctx.UserUpn,
            currentSbuId = _ctx.CurrentSbuId,
            roles = new
            {
                platformAdmin = _ctx.IsPlatformAdmin,
                sbuManager = _ctx.IsSbuManager,
                accountManager = _ctx.IsAccountManager,
                viewer = _ctx.IsViewer
            },
            sbus
        });
    }
}
