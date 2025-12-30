using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Domain;
using SLAMgmt.Infrastructure;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "SbuDataManager")]
public class NotificationRecipientsController : ControllerBase
{
    private readonly AppDbContext _db;

    public NotificationRecipientsController(AppDbContext db) => _db = db;

    private int RequireSbuId()
    {
        var v = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
        if (!int.TryParse(v, out var id) || id <= 0)
            throw new UnauthorizedAccessException("Missing SBU scope.");
        return id;
    }

    // GET /api/notificationrecipients
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? type = null)
    {
        var sbuId = RequireSbuId();
        var q = _db.SbuNotificationRecipients.AsNoTracking()
            .Where(r => r.SbuId == sbuId);

        if (!string.IsNullOrWhiteSpace(type))
            q = q.Where(r => r.NotificationType == type);

        var items = await q.OrderBy(r => r.Name).ToListAsync();
        return Ok(items);
    }

    // POST /api/notificationrecipients
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateRecipientDto dto)
    {
        var sbuId = RequireSbuId();

        if (string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest("Email and Name are required.");

        var recipient = new SbuNotificationRecipient
        {
            SbuId = sbuId,
            Email = dto.Email.Trim(),
            Name = dto.Name.Trim(),
            NotificationType = dto.NotificationType ?? "ChangeRequest",
            IsActive = true
        };

        _db.SbuNotificationRecipients.Add(recipient);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = recipient.Id }, recipient);
    }

    // GET /api/notificationrecipients/{id}
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var sbuId = RequireSbuId();
        var recipient = await _db.SbuNotificationRecipients
            .FirstOrDefaultAsync(r => r.Id == id && r.SbuId == sbuId);

        return recipient is null ? NotFound() : Ok(recipient);
    }

    // PUT /api/notificationrecipients/{id}
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateRecipientDto dto)
    {
        var sbuId = RequireSbuId();
        var recipient = await _db.SbuNotificationRecipients
            .FirstOrDefaultAsync(r => r.Id == id && r.SbuId == sbuId);

        if (recipient is null) return NotFound();

        if (!string.IsNullOrWhiteSpace(dto.Email))
            recipient.Email = dto.Email.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Name))
            recipient.Name = dto.Name.Trim();
        if (!string.IsNullOrWhiteSpace(dto.NotificationType))
            recipient.NotificationType = dto.NotificationType;
        if (dto.IsActive.HasValue)
            recipient.IsActive = dto.IsActive.Value;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // DELETE /api/notificationrecipients/{id}
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var sbuId = RequireSbuId();
        var recipient = await _db.SbuNotificationRecipients
            .FirstOrDefaultAsync(r => r.Id == id && r.SbuId == sbuId);

        if (recipient is null) return NotFound();

        _db.SbuNotificationRecipients.Remove(recipient);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}

public record CreateRecipientDto(string Email, string Name, string? NotificationType);
public record UpdateRecipientDto(string? Email, string? Name, string? NotificationType, bool? IsActive);
