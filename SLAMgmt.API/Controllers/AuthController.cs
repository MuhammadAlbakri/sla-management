using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _cfg;

    public AuthController(AppDbContext db, IConfiguration cfg)
    {
        _db = db;
        _cfg = cfg;
    }

    public record LoginDto(string Email);

    // ============================== DEV LOGIN ===============================
    // POST /api/auth/dev-login
    [AllowAnonymous]
    [HttpPost("dev-login")]
    public async Task<IActionResult> DevLogin([FromBody] LoginDto dto)
    {
        // Only allowed when "Auth:Mode" == "Dev"
        var mode = _cfg.GetSection("Auth")["Mode"];
        if (!string.Equals(mode, "Dev", StringComparison.OrdinalIgnoreCase))
            return Forbid();

        var email = (dto?.Email ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(email))
            return BadRequest("Email is required.");

        var user = await _db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .Include(u => u.SbuUsers).ThenInclude(su => su.Sbu)
            .FirstOrDefaultAsync(u => u.Email == email);

        if (user is null)
        {
            // Create user if not exists (DEV ONLY)
            user = new User
            {
                UPN = email,
                Email = email,
                DisplayName = email.Split('@')[0],
                IsActive = true
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            // Ensure default role exists and assign it
            var defaultRole = await _db.Roles.FirstOrDefaultAsync(r => r.Name == "ITAccountManager");
            if (defaultRole is null)
            {
                defaultRole = new Role { Name = "ITAccountManager" };
                _db.Roles.Add(defaultRole);
                await _db.SaveChangesAsync();
            }
            _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = defaultRole.Id });
            await _db.SaveChangesAsync();

            // (Optional, but useful in dev) ensure the user belongs to at least one SBU
            if (!await _db.SbuUsers.AnyAsync(su => su.UserId == user.Id))
            {
                var firstSbu = await _db.SBUs.OrderBy(s => s.Id).FirstOrDefaultAsync();
                if (firstSbu is not null)
                {
                    _db.SbuUsers.Add(new SbuUser { UserId = user.Id, SbuId = firstSbu.Id });
                    await _db.SaveChangesAsync();
                }
            }

            // Reload with nav properties
            user = await _db.Users
                .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .Include(u => u.SbuUsers).ThenInclude(su => su.Sbu)
                .FirstOrDefaultAsync(u => u.Email == email);
        }

        if (user is null || !user.IsActive)
            return Unauthorized("User not found or inactive.");

        // Pick an initial SBU (first membership if any; 0 otherwise)
        var initialSbuId = user.SbuUsers?.Select(su => su.SbuId).FirstOrDefault() ?? 0;

        var token = BuildJwt(
            userId: user.Id,
            upn: user.UPN,
            displayName: user.DisplayName,
            email: user.Email,
            roleNames: user.UserRoles.Select(ur => ur.Role!.Name).ToArray(),
            sbuId: initialSbuId,
            expiresUtc: DateTime.UtcNow.AddHours(8));

        return Ok(new { token });
    }

    // ============================ SWITCH SBU ================================
    // POST /api/auth/switch-sbu?sbuId=###
    [HttpPost("switch-sbu")]
    [Authorize(Policy = "Viewer")] // or your own policy; must be authenticated
    public async Task<IActionResult> SwitchSbu([FromQuery] int sbuId)
    {
        if (sbuId <= 0) return BadRequest("Valid sbuId is required.");

        var uidClaim = User.FindFirst("uid")?.Value;
        if (!int.TryParse(uidClaim, out var uid) || uid <= 0)
            return Unauthorized("Invalid user identity.");

        var belongs = await _db.SbuUsers.AsNoTracking()
            .AnyAsync(x => x.UserId == uid && x.SbuId == sbuId);
        if (!belongs) return Forbid();

        var user = await _db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == uid);

        if (user is null) return Unauthorized("User not found.");

        var token = BuildJwt(
            userId: user.Id,
            upn: user.UPN,
            displayName: user.DisplayName,
            email: user.Email,
            roleNames: user.UserRoles.Select(ur => ur.Role!.Name).ToArray(),
            sbuId: sbuId,
            expiresUtc: DateTime.UtcNow.AddHours(8));

        return Ok(new { token });
    }

    // ============================= HELPERS =================================
    private string BuildJwt(
        int userId,
        string? upn,
        string? displayName,
        string? email,
        string[] roleNames,
        int sbuId,
        DateTime expiresUtc)
    {
        var jwtSection = _cfg.GetSection("Jwt");
        var key = jwtSection["Key"];
        var issuer = jwtSection["Issuer"];
        var audience = jwtSection["Audience"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
            throw new InvalidOperationException("JWT configuration is missing.");

        var creds = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new("uid", userId.ToString()),
            new(ClaimTypes.Upn, upn ?? string.Empty),
            new(ClaimTypes.Name, displayName ?? string.Empty),
            new(ClaimTypes.Email, email ?? string.Empty),
        };

        // Add a Role claim per role so [Authorize(Roles="...")] works
        foreach (var r in roleNames.Distinct(StringComparer.OrdinalIgnoreCase))
            claims.Add(new Claim(ClaimTypes.Role, r));

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresUtc,
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
