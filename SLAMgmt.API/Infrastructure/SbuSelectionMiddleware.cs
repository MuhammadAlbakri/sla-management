using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;
using System.Security.Claims;

namespace SLAMgmt.API.Infrastructure;

public sealed class SbuSelectionMiddleware
{
    private readonly RequestDelegate _next;

    public SbuSelectionMiddleware(RequestDelegate next) => _next = next;

    public async Task Invoke(HttpContext ctx, AppDbContext db)
    {
        if (ctx.User?.Identity?.IsAuthenticated == true)
        {
            int? requestedSbu = null;

            // 1) Header X-SBU
            if (ctx.Request.Headers.TryGetValue("X-SBU", out var hv) && int.TryParse(hv, out var hvId))
                requestedSbu = hvId;

            // 2) ?sbuId= query
            if (requestedSbu == null && int.TryParse(ctx.Request.Query["sbuId"], out var qId))
                requestedSbu = qId;

            // 3) Fallback: if user has exactly one SBU
            var uidStr = ctx.User.FindFirst("uid")?.Value;
            if (requestedSbu == null && int.TryParse(uidStr, out var userId))
            {
                var sbus = await db.SbuUsers
                    .Where(x => x.UserId == userId)
                    .Select(x => x.SbuId)
                    .Distinct()
                    .ToListAsync();

                if (sbus.Count == 1)
                    requestedSbu = sbus[0];
            }

            if (requestedSbu != null)
            {
                var identity = ctx.User.Identities.First();
                var existing = identity.FindFirst("sbu");
                if (existing != null) identity.TryRemoveClaim(existing);
                identity.AddClaim(new Claim("sbu", requestedSbu.Value.ToString()));
            }
        }

        await _next(ctx);
    }
}
