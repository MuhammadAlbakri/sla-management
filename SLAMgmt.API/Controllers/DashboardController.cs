using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;
using SLAMgmt.API.Infrastructure.Security; // ICurrentContext

namespace SLAMgmt.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "Viewer")]
    public class DashboardController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly ICurrentContext _ctx;

        public DashboardController(AppDbContext db, ICurrentContext ctx)
        {
            _db = db;
            _ctx = ctx;
        }

        // GET /api/dashboard/overview
        // Summaries: Admins see all SBUs; SBU AM/DMs see only their SBUs.
        [HttpGet("overview")]
        public async Task<IActionResult> Overview([FromQuery] int expiringWithinDays = 60)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.Date);
            var until = today.AddDays(expiringWithinDays);

            IQueryable<Domain.Sla> slas = _db.SLAs.AsNoTracking();
            IQueryable<Domain.ChangeRequest> crs = _db.ChangeRequests.AsNoTracking();
            IQueryable<Domain.Invoice> invoices = _db.Invoices.AsNoTracking();

            // Scope to caller's SBUs unless Platform Admin / IT Executive
            if (!(_ctx.IsPlatformAdmin || _ctx.IsItExecutive))
            {
                var mySbus = await GetUserSbuIdsAsync();
                slas = slas.Where(s => mySbus.Contains(s.SbuId));
                crs = crs.Where(c => _db.SLAs.Where(s => mySbus.Contains(s.SbuId)).Select(s => s.Id).Contains(c.SlaId));
                invoices = invoices.Where(i => mySbus.Contains(i.SbuId));
            }

            var total = await slas.CountAsync();
            var drafts = await slas.CountAsync(s => s.Status == "Draft");
            var signed = await slas.CountAsync(s => s.Status == "Signed");
            var active = await slas.CountAsync(s => s.Status == "Signed" &&
                                                          s.EffectiveFrom <= today &&
                                                          (s.EffectiveTo == null || s.EffectiveTo >= today));
            var expired = await slas.CountAsync(s => s.Status == "Signed" &&
                                                          s.EffectiveTo != null &&
                                                          s.EffectiveTo < today);
            var expiringSoon = await slas.CountAsync(s => s.Status == "Signed" &&
                                                          s.EffectiveTo != null &&
                                                          s.EffectiveTo >= today &&
                                                          s.EffectiveTo <= until);

            var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
            var invoicesThisMonthTotal = await invoices
                .Where(i => i.PeriodStart.Year == firstOfMonth.Year && i.PeriodStart.Month == firstOfMonth.Month)
                .SumAsync(i => (decimal?)i.Amount) ?? 0m;

            var openCr = await crs.CountAsync(c => c.Status == "Open");

            return Ok(new
            {
                total,
                drafts,
                signed,
                active,
                expired,
                expiringSoon,
                openChangeRequests = openCr,
                invoicesThisMonthTotal
            });
        }

        // GET /api/dashboard/by-sbu
        [HttpGet("by-sbu")]
        public async Task<IActionResult> BySbu()
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.Date);

            IQueryable<Domain.Sla> slas = _db.SLAs.AsNoTracking();

            if (!(_ctx.IsPlatformAdmin || _ctx.IsItExecutive))
            {
                var mySbus = await GetUserSbuIdsAsync();
                slas = slas.Where(s => mySbus.Contains(s.SbuId));
            }

            var data = await slas
                .GroupBy(s => s.SbuId)
                .Select(g => new
                {
                    sbuId = g.Key,
                    total = g.Count(),
                    drafts = g.Count(x => x.Status == "Draft"),
                    signed = g.Count(x => x.Status == "Signed"),
                    active = g.Count(x => x.Status == "Signed" &&
                                          x.EffectiveFrom <= today &&
                                          (x.EffectiveTo == null || x.EffectiveTo >= today)),
                    expired = g.Count(x => x.Status == "Signed" &&
                                           x.EffectiveTo != null &&
                                           x.EffectiveTo < today)
                })
                .ToListAsync();

            var ids = data.Select(d => d.sbuId).ToList();
            var sbuLookup = await _db.SBUs
                .Where(x => ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Name })
                .ToDictionaryAsync(x => x.Id, x => x.Name);

            var withNames = data.Select(d => new
            {
                d.sbuId,
                sbu = sbuLookup.TryGetValue(d.sbuId, out var name) ? name : $"SBU #{d.sbuId}",
                d.total,
                d.drafts,
                d.signed,
                d.active,
                d.expired
            });

            return Ok(withNames);
        }

        // GET /api/dashboard/expiring-slas?withinDays=60&sbuId=1
        [HttpGet("expiring-slas")]
        public async Task<IActionResult> ExpiringSlas([FromQuery] int withinDays = 60, [FromQuery] int? sbuId = null)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.Date);
            var until = today.AddDays(Math.Max(1, withinDays));

            IQueryable<Domain.Sla> q = _db.SLAs.AsNoTracking()
                .Where(s => s.Status == "Signed" &&
                            s.EffectiveTo != null &&
                            s.EffectiveTo >= today &&
                            s.EffectiveTo <= until);

            if (sbuId.HasValue)
            {
                // forbid if caller can't see this SBU
                if (!await CanSeeSbuAsync(sbuId.Value)) return Forbid();
                q = q.Where(s => s.SbuId == sbuId.Value);
            }
            else if (!(_ctx.IsPlatformAdmin || _ctx.IsItExecutive))
            {
                var mySbus = await GetUserSbuIdsAsync();
                q = q.Where(s => mySbus.Contains(s.SbuId));
            }

            var items = await q
                .OrderBy(s => s.EffectiveTo)
                .Select(s => new { s.Id, s.SbuId, s.Title, s.EffectiveFrom, s.EffectiveTo })
                .Take(200)
                .ToListAsync();

            return Ok(new { today, until, items });
        }

        // GET /api/dashboard/invoices-series?months=12&sbuId=1
        [HttpGet("invoices-series")]
        public async Task<IActionResult> InvoicesSeries([FromQuery] int months = 12, [FromQuery] int? sbuId = null)
        {
            months = Math.Clamp(months, 1, 36);
            var today = DateOnly.FromDateTime(DateTime.UtcNow.Date);
            var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-(months - 1));

            IQueryable<Domain.Invoice> q = _db.Invoices.AsNoTracking().Where(i => i.PeriodStart >= start);

            if (sbuId.HasValue)
            {
                if (!await CanSeeSbuAsync(sbuId.Value)) return Forbid();
                q = q.Where(i => i.SbuId == sbuId.Value);
            }
            else if (!(_ctx.IsPlatformAdmin || _ctx.IsItExecutive))
            {
                var mySbus = await GetUserSbuIdsAsync();
                q = q.Where(i => mySbus.Contains(i.SbuId));
            }

            var series = await q
                .GroupBy(i => new { i.PeriodStart.Year, i.PeriodStart.Month })
                .Select(g => new { year = g.Key.Year, month = g.Key.Month, total = g.Sum(x => x.Amount) })
                .OrderBy(x => x.year).ThenBy(x => x.month)
                .ToListAsync();

            return Ok(new { startMonth = start, months, series });
        }

        // ---------- helpers ----------
        private Task<List<int>> GetUserSbuIdsAsync() =>
            _db.SbuUsers.AsNoTracking()
                .Where(x => x.UserId == _ctx.UserId)
                .Select(x => x.SbuId)
                .Distinct()
                .ToListAsync();

        private async Task<bool> CanSeeSbuAsync(int sbuId)
        {
            if (_ctx.IsPlatformAdmin || _ctx.IsItExecutive) return true;
            var mySbus = await GetUserSbuIdsAsync();
            return mySbus.Contains(sbuId);
        }
    }
}
