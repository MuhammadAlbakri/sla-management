using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using SLAMgmt.API.Dtos;
using SLAMgmt.API.Infrastructure.Security; // ICurrentContext
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class FilesController : ControllerBase
{
    private readonly IFileStorage _fs;
    private readonly AppDbContext _db;
    private readonly ICurrentContext _ctx;

    public FilesController(IFileStorage fs, AppDbContext db, ICurrentContext ctx)
    {
        _fs = fs;
        _db = db;
        _ctx = ctx;
    }

    private int CurrentUserId() =>
        int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    // =========================================================
    // UPLOAD  (SbuDataManager only; must be allowed on that SBU)
    // =========================================================
    [HttpPost("upload")]
    [Authorize(Policy = "SbuDataManager")]
    [RequestSizeLimit(100_000_000)] // 100 MB
    [Consumes("multipart/form-data")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Upload([FromForm] FileUploadDto form)
    {
        if (form?.File is null || form.File.Length == 0)
            return BadRequest("empty file");

        // If tied to an SLA, enforce SBU scope
        if (form.SlaId is int slaId && slaId > 0)
        {
            if (!await CanAccessSlaAsync(slaId)) return Forbid();
        }

        var originalName = string.IsNullOrWhiteSpace(form.File.FileName) ? "upload.bin" : form.File.FileName.Trim();
        if (originalName.Length > 255) originalName = originalName[..255];

        var contentType = string.IsNullOrWhiteSpace(form.File.ContentType)
            ? "application/octet-stream"
            : form.File.ContentType;

        await using var stream = form.File.OpenReadStream();

        var rec = await _fs.RegisterAsync(
            form.SlaId,
            originalName,
            contentType,
            stream,
            CurrentUserId()
        );

        return CreatedAtAction(nameof(Download), new { id = rec.Id }, new
        {
            rec.Id,
            rec.OriginalName,
            rec.FileName,
            rec.ContentType,
            form.SlaId,
            form.Category,
            form.Notes
        });
    }

    // =========================================================
    // DOWNLOAD (Viewer) — enforces scope if file is tied to an SLA
    // =========================================================
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Download(int id)
    {
        // look up metadata to decide access
        var meta = await _db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        if (meta is null) return NotFound();

        if (meta.SlaId is int slaId && slaId > 0)
        {
            if (!await CanAccessSlaAsync(slaId)) return Forbid();
        }

        try
        {
            var (stream, contentType, downloadName) = await _fs.OpenAsync(id);
            if (stream == null) return NotFound();

            return File(stream,
                string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
                string.IsNullOrWhiteSpace(downloadName) ? $"file-{id}" : downloadName);
        }
        catch (FileNotFoundException)
        {
            return NotFound();
        }
    }

    // Inline view (Viewer)
    [HttpGet("{id:int}/inline")]
    [Authorize(Policy = "Viewer")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Inline(int id)
    {
        var meta = await _db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        if (meta is null) return NotFound();

        if (meta.SlaId is int slaId && slaId > 0)
        {
            if (!await CanAccessSlaAsync(slaId)) return Forbid();
        }

        try
        {
            var (stream, contentType, downloadName) = await _fs.OpenAsync(id);
            if (stream == null) return NotFound();

            var name = string.IsNullOrWhiteSpace(downloadName) ? $"file-{id}" : downloadName;
            var result = new FileStreamResult(stream, string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

            Response.Headers[HeaderNames.ContentDisposition] =
                $"inline; filename=\"{name}\"; filename*=UTF-8''{Uri.EscapeDataString(name)}";

            return result;
        }
        catch (FileNotFoundException)
        {
            return NotFound();
        }
    }

    // =========================================================
    // LIST (Viewer) — if slaId is provided, enforce scope to that SLA
    // If no slaId, non-admins see only files for their CURRENT SBU’s SLAs.
    // =========================================================
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] int? slaId = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 200) pageSize = 20;

        IQueryable<SLAMgmt.Domain.FileRecord> q;

        if (slaId.HasValue && slaId.Value > 0)
        {
            // Specific SLA listing — enforce access then filter by SLA
            if (!await CanAccessSlaAsync(slaId.Value)) return Forbid();
            q = _db.Files.AsNoTracking().Where(f => f.SlaId == slaId.Value);
        }
        else
        {
            // General listing — scope by current SBU (unless admin/executive)
            if (_ctx.IsPlatformAdmin || _ctx.IsItExecutive)
            {
                q = _db.Files.AsNoTracking();
            }
            else
            {
                if (_ctx.CurrentSbuId <= 0) return Forbid();

                q = from f in _db.Files.AsNoTracking()
                    join s in _db.SLAs.AsNoTracking() on f.SlaId equals s.Id
                    where s.SbuId == _ctx.CurrentSbuId
                    select f;
            }
        }

        var total = await q.CountAsync();

        var items = await q
            .OrderByDescending(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(f => new
            {
                f.Id,
                f.SlaId,
                f.FileName,
                f.OriginalName,
                f.ContentType,
                UploadedAt = f.UploadedAt
            })
            .ToListAsync();

        return Ok(new { total, page, pageSize, items });
    }

    // =========================================================
    // DELETE (SbuDataManager) — only allowed if caller can access that SLA
    // =========================================================
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Delete(int id)
    {
        var meta = await _db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        if (meta is null) return NotFound();

        if (meta.SlaId is int slaId && slaId > 0)
        {
            if (!await CanAccessSlaAsync(slaId)) return Forbid();
        }

        var ok = await _fs.DeleteAsync(id);
        return ok ? NoContent() : NotFound();
    }

    // ---------- helpers ----------
    // Platform Admin / IT Executive: always allowed.
    // Otherwise: the SLA must belong to the caller's CURRENT SBU.
    private async Task<bool> CanAccessSlaAsync(int slaId)
    {
        var sla = await _db.SLAs.AsNoTracking()
            .Select(s => new { s.Id, s.SbuId })
            .FirstOrDefaultAsync(s => s.Id == slaId);

        if (sla is null) return false;

        if (_ctx.IsPlatformAdmin || _ctx.IsItExecutive) return true;

        return _ctx.CurrentSbuId > 0 && sla.SbuId == _ctx.CurrentSbuId;
    }
}
