using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.RegularExpressions;

[ApiController]
[Route("api/smtp")]
public class SmtpTestController : ControllerBase
{
    private readonly IEmailService _mail;
    public SmtpTestController(IEmailService mail) { _mail = mail; }

    // POST /api/smtp/test?to=dev@example.com
    // Platform-wide side effect -> PlatformAdmin only.
    [HttpPost("test")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> Test([FromQuery] string to = "dev@example.com")
    {
        if (string.IsNullOrWhiteSpace(to))
            return BadRequest("Query parameter 'to' is required.");

        // light email sanity check (let your IEmailService do the real validation)
        var ok = Regex.IsMatch(to, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");
        if (!ok) return BadRequest("Invalid email format for 'to'.");

        await _mail.SendAsync(to, "SMTP test", "<b>It works.</b>");

        return Ok(new
        {
            sent = true,
            to,
            atUtc = DateTime.UtcNow
        });
    }
}
