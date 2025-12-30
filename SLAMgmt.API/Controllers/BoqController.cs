using System.Text.Json;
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
    public class BoqController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IPdfService _pdf;
        private readonly IFileStorage _fs;
        private readonly ICurrentContext _ctx;

        public BoqController(AppDbContext db, IPdfService pdf, IFileStorage fs, ICurrentContext ctx)
        {
            _db = db; _pdf = pdf; _fs = fs; _ctx = ctx;
        }

        private int CurrentUserId() =>
            int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

        private void EnsureCurrentSbuMatches(int sbuId)
        {
            var cur = _ctx.RequireSbuId();
            if (cur != sbuId) throw new ForbidResult();
        }

        public record CreateBoqDto(int SbuId, DateOnly PeriodStart, DateOnly PeriodEnd);

        // POST /api/boq  — AccountManager
        [Authorize(Policy = "AccountManager")]
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateBoqDto dto)
        {
            if (dto is null || dto.SbuId <= 0) return BadRequest("SbuId is required.");
            if (dto.PeriodEnd < dto.PeriodStart) return BadRequest("PeriodEnd must be >= PeriodStart.");

            try { EnsureCurrentSbuMatches(dto.SbuId); } catch (ForbidResult) { return Forbid(); }

            var sbuName = await _db.SBUs
                .Where(x => x.Id == dto.SbuId)
                .Select(x => x.Name)
                .FirstOrDefaultAsync() ?? $"SBU #{dto.SbuId}";

            var start = dto.PeriodStart;
            var end = dto.PeriodEnd;

            // Overlapping, currently "Active" SLAs (use "Signed" if that's your convention)
            var slas = await _db.SLAs
                .Where(s => s.SbuId == dto.SbuId
                            && s.Status == "Active"
                            && s.EffectiveFrom <= end
                            && (s.EffectiveTo == null || s.EffectiveTo >= start))
                .Include(s => s.SlaServices)
                .AsNoTracking()
                .ToListAsync();

            if (slas.Count == 0)
                return BadRequest(new { error = "No Active SLAs found for the SBU in the selected period." });

            // Service metadata
            var svcIds = slas.SelectMany(s => s.SlaServices).Select(l => l.ServiceId).Distinct().ToList();
            var svcLookup = await _db.Services
                .Where(s => svcIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Name, s.Unit })
                .ToDictionaryAsync(s => s.Id, s => s);

            // Aggregate lines by (ServiceId, Unit, PriceAtSignature)
            var lineMap = new Dictionary<(int sid, string unit, decimal price), (string name, decimal qty)>();
            foreach (var sla in slas)
            {
                foreach (var row in sla.SlaServices)
                {
                    svcLookup.TryGetValue(row.ServiceId, out var meta);
                    var name = meta?.Name ?? $"Service #{row.ServiceId}";
                    var unit = string.IsNullOrWhiteSpace(row.Unit) ? (meta?.Unit ?? "Unit") : row.Unit;
                    var key = (row.ServiceId, unit, row.PriceAtSignature);
                    if (lineMap.TryGetValue(key, out var v))
                        lineMap[key] = (name, v.qty + row.Quantity);
                    else
                        lineMap[key] = (name, row.Quantity);
                }
            }

            var items = lineMap
                .Select(x => new InvoiceLine(x.Value.name, x.Key.unit, x.Value.qty, x.Key.price))
                .ToList();

            if (items.Count == 0)
                return BadRequest(new { error = "No BOQ lines found." });

            // Save BOQ JSON row
            var boq = new SbuBoq
            {
                SbuId = dto.SbuId,
                PeriodStart = dto.PeriodStart,
                PeriodEnd = dto.PeriodEnd,
                JsonDetails = JsonSerializer.Serialize(new
                {
                    items = items.Select(i => new
                    {
                        i.ServiceName,
                        i.Unit,
                        i.Quantity,
                        i.UnitPrice,
                        lineTotal = i.Quantity * i.UnitPrice
                    })
                }),
                CreatedAt = DateTime.UtcNow
            };

            _db.SbuBoq.Add(boq);
            await _db.SaveChangesAsync();

            // Generate PDF
            var pdfStream = await _pdf.GenerateBoqAsync(
                sbuName: sbuName,
                periodStart: dto.PeriodStart,
                periodEnd: dto.PeriodEnd,
                items: items
            );

            // Register file
            var file = await _fs.RegisterAsync(
                slaId: null,
                fileName: $"BOQ_{dto.SbuId}_{dto.PeriodStart:yyyyMMdd}-{dto.PeriodEnd:yyyyMMdd}.pdf",
                contentType: "application/pdf",
                content: pdfStream,
                by: CurrentUserId()
            );

            return Created("", new { boqId = boq.Id, fileId = file.Id, totalLines = items.Count });
        }

        // GET /api/boq?from=&to=&sbuId=&page=1&pageSize=50  — Viewer
        [Authorize(Policy = "Viewer")]
        [HttpGet]
        public async Task<IActionResult> List(
            [FromQuery] DateOnly? from = null,
            [FromQuery] DateOnly? to = null,
            [FromQuery] int? sbuId = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 50)
        {
            if (page < 1) page = 1;
            if (pageSize < 1 || pageSize > 200) pageSize = 50;

            var cur = _ctx.RequireSbuId();
            if (sbuId.HasValue && sbuId.Value != cur) return Forbid();

            var q = _db.SbuBoq.AsNoTracking().Where(x => x.SbuId == cur);

            if (from.HasValue) q = q.Where(x => x.PeriodEnd >= from.Value);   // overlap-friendly
            if (to.HasValue) q = q.Where(x => x.PeriodStart <= to.Value);     // overlap-friendly

            var total = await q.CountAsync();

            var items = await q
                .OrderByDescending(x => x.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return Ok(new { total, page, pageSize, items });
        }

        // local marker so we can throw+catch to return 403 cleanly
        private sealed class ForbidResult : Exception { }
    }
}
