using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Infrastructure.Security;   // ICurrentContext
using SLAMgmt.Domain;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ChangeRequestsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IEmailService _email;
        private readonly IConfiguration _cfg;
        private readonly ICurrentContext _ctx;

        public ChangeRequestsController(
            AppDbContext db,
            IEmailService email,
            IConfiguration cfg,
            ICurrentContext ctx)
        {
            _db = db;
            _email = email;
            _cfg = cfg;
            _ctx = ctx;
        }

        private int CurrentUserId() =>
            int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

        public record CreateCrDto(int SlaId, string Title, string? Details);
        public record UpdateCrStatusDto(string Status);

        // POST /api/changerequests
        // Allowed: SBU Account Manager, SBU Demand Manager, Platform Admin
        [Authorize(Policy = "Viewer")]   // authenticated + viewer family
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateCrDto dto)
        {
            if (dto.SlaId <= 0 || string.IsNullOrWhiteSpace(dto.Title))
                return BadRequest(new { error = "SlaId and Title are required." });

            // Role gate: only AM, DM, or Platform Admin may create
            if (!(_ctx.IsSbuAccountManager || _ctx.IsSbuDemandManager || _ctx.IsPlatformAdmin))
                return Forbid();

            // SBU scope check: SLA must belong to current SBU
            var curSbu = _ctx.RequireSbuId();
            var sla = await _db.SLAs.AsNoTracking()
                .Where(s => s.Id == dto.SlaId)
                .Select(s => new { s.Id, s.SbuId })
                .FirstOrDefaultAsync();

            if (sla is null) return NotFound(new { error = "SLA not found." });
            if (sla.SbuId != curSbu) return Forbid();

            var now = DateTime.UtcNow;
            var cr = new ChangeRequest
            {
                SlaId = dto.SlaId,
                RequestedByUserId = CurrentUserId(),
                Status = "Open",
                Title = dto.Title.Trim(),
                Details = dto.Details?.Trim() ?? string.Empty,
                CreatedAt = now,
                UpdatedAt = now
            };

            _db.ChangeRequests.Add(cr);
            await _db.SaveChangesAsync();

            // Enhanced notification system: notify all active recipients for this SBU
            var recipients = await _db.SbuNotificationRecipients
                .Where(r => r.SbuId == curSbu
                    && r.NotificationType == "ChangeRequest"
                    && r.IsActive)
                .Select(r => new { r.Email, r.Name })
                .ToListAsync();

            if (recipients.Any())
            {
                var subject = $"SLA Change Request — #{cr.Id}: {cr.Title}";
                var body = "<h3>New SLA Change Request</h3>" +
                    $"<p><strong>Request ID:</strong> #{cr.Id}</p>" +
                    $"<p><strong>SLA ID:</strong> #{cr.SlaId}</p>" +
                    $"<p><strong>Title:</strong> {System.Net.WebUtility.HtmlEncode(cr.Title)}</p>" +
                    "<p><strong>Details:</strong></p>" +
                    $"<p>{System.Net.WebUtility.HtmlEncode(cr.Details)}</p>" +
                    "<p><em>Please review and take appropriate action.</em></p>";

                foreach (var recipient in recipients)
                {
                    try
                    {
                        await _email.SendAsync(recipient.Email, subject, body);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Failed to send email to {recipient.Email}: {ex.Message}");
                    }
                }
            }
            else
            {
                // Fallback: if no recipients configured, try the old config-based email
                var amEmail = _cfg["Notifications:AccountManagerEmail"];
                if (!string.IsNullOrWhiteSpace(amEmail))
                {
                    try
                    {
                        var subject = $"SLA Change Request — #{cr.Id}: {cr.Title}";
                        var body = $"A new change request was submitted for SLA #{cr.SlaId}.{ System.Net.WebUtility.HtmlEncode(cr.Details)}";
    await _email.SendAsync(amEmail, subject, body);
                    }

                    catch (Exception ex)
                    {
                        Console.WriteLine($"Failed to send fallback email: {ex.Message}");
                    }
                }
            }


            return CreatedAtAction(nameof(Get), new { id = cr.Id }, new { cr.Id });
        }


        // GET /api/changerequests/{id}
        // Any Viewer may read, within their selected SBU
        [Authorize(Policy = "Viewer")]
        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id)
        {
            var curSbu = _ctx.RequireSbuId();

            var cr = await (
                from c in _db.ChangeRequests.AsNoTracking()
                join s in _db.SLAs.AsNoTracking() on c.SlaId equals s.Id
                where c.Id == id && s.SbuId == curSbu
                select c
            ).FirstOrDefaultAsync();

            return cr is null ? NotFound() : Ok(cr);
        }

        // GET /api/changerequests/by-sla/{slaId}
        // Any Viewer may list CRs for an SLA in their SBU
        [Authorize(Policy = "Viewer")]
        [HttpGet("by-sla/{slaId:int}")]
        public async Task<IActionResult> ListForSla(int slaId)
        {
            var curSbu = _ctx.RequireSbuId();

            // Ensure SLA belongs to current SBU
            var ok = await _db.SLAs.AsNoTracking().AnyAsync(s => s.Id == slaId && s.SbuId == curSbu);
            if (!ok) return Forbid();

            var list = await _db.ChangeRequests.AsNoTracking()
                .Where(c => c.SlaId == slaId)
                .OrderByDescending(c => c.CreatedAt)
                .ToListAsync();

            return Ok(list);
        }

        // PUT /api/changerequests/{id}/status
        // Only SBU Account Manager (or Platform Admin via policy) can update statuses
        [Authorize(Policy = "AccountManager")]
        [HttpPut("{id:int}/status")]
        public async Task<IActionResult> UpdateStatus(int id, [FromBody] UpdateCrStatusDto dto)
        {
            if (dto is null || string.IsNullOrWhiteSpace(dto.Status))
                return BadRequest(new { error = "Status is required." });

            var curSbu = _ctx.RequireSbuId();

            var cr = await (
                from c in _db.ChangeRequests
                join s in _db.SLAs on c.SlaId equals s.Id
                where c.Id == id && s.SbuId == curSbu
                select c
            ).FirstOrDefaultAsync();

            if (cr is null) return NotFound();

            cr.Status = dto.Status.Trim();
            cr.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            return NoContent();
        }
    }
}
