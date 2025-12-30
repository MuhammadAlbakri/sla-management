using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Linq;
using System.Security.Claims;

namespace SLAMgmt.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SystemController : ControllerBase
    {
        // GET /api/system/health
        // Public endpoint for liveness/readiness probes.
        [HttpGet("health")]
        [AllowAnonymous]
        public IActionResult Health() => Ok(new { ok = true, utc = System.DateTime.UtcNow });

        // GET /api/system/whoami
        // Read-only: require Viewer (authenticated users in your app).
        [HttpGet("whoami")]
        [Authorize(Policy = "Viewer")]
        public IActionResult WhoAmI()
        {
            var uid = User.FindFirst("uid")?.Value;
            var upn = User.Identity?.Name;

            // SBU scope (if present in token)
            var sbuClaim = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;

            // Collect role claims for quick diagnostics
            var roles = User.Claims
                .Where(c => c.Type == ClaimTypes.Role || c.Type == "role")
                .Select(c => c.Value)
                .Distinct()
                .ToArray();

            return Ok(new
            {
                uid,
                upn,
                sbuId = sbuClaim,
                roles
            });
        }
    }
}
