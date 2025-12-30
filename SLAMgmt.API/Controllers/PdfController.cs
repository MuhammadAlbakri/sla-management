using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;
using System.IO;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PdfController : ControllerBase
{
    private readonly IPdfService _pdf;
    private readonly IFileStorage _fs;
    private readonly AppDbContext _db;

    public PdfController(IPdfService pdf, IFileStorage fs, AppDbContext db)
    {
        _pdf = pdf;
        _fs = fs;
        _db = db;
    }

    private int CurrentUserId() =>
        int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    // Require caller SBU from claims (adjust claim type if needed)
    private int RequireSbuId()
    {
        var s = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
        if (!int.TryParse(s, out var id) || id <= 0)
            throw new UnauthorizedAccessException("Missing SBU scope.");
        return id;
    }

    // POST: /api/pdf/sample  (platform test)
    // Policy: PlatformAdmin
    [HttpPost("sample")]
    [Authorize(Policy = "PlatformAdmin")]
    public async Task<IActionResult> CreateSample()
    {
        var id = await _pdf.GenerateSampleAsync(CurrentUserId());
        return Ok(new { fileId = id });
    }

    // GET: /api/pdf/sla/123  -> stream SLA PDF (not saved)
    // Policy: Viewer | SBU-scoped
    [HttpGet("sla/{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> GetSlaPdf(int id)
    {
        var sbud = RequireSbuId();

        // Enforce SBU scoping
        var slaExistsForSbu = await _db.SLAs.AsNoTracking()
            .AnyAsync(s => s.Id == id && s.SbuId == sbud);
        if (!slaExistsForSbu) return NotFound("SLA not found.");

        var (stream, fileName) = await BuildSlaPdfStreamAsync(id, expectedSbuId: sbud);
        if (stream is null) return NotFound("SLA not found.");
        return File(stream, "application/pdf", fileName);
    }

    // POST: /api/pdf/sla/123/save -> generate + save file
    // Policy: SbuDataManager | SBU-scoped
    [HttpPost("sla/{id:int}/save")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> SaveSlaPdf(int id)
    {
        var sbud = RequireSbuId();

        // Enforce SBU scoping
        var slaExistsForSbu = await _db.SLAs.AsNoTracking()
            .AnyAsync(s => s.Id == id && s.SbuId == sbud);
        if (!slaExistsForSbu) return NotFound("SLA not found.");

        var (stream, fileName) = await BuildSlaPdfStreamAsync(id, expectedSbuId: sbud);
        if (stream is null) return NotFound("SLA not found.");

        var file = await _fs.RegisterAsync(
            slaId: id,
            fileName: fileName,
            contentType: "application/pdf",
            content: stream,
            by: CurrentUserId()
        );

        return Created("", new { fileId = file.Id, fileName });
    }

    // ========================= Helpers =========================

    private async Task<(Stream? stream, string fileName)> BuildSlaPdfStreamAsync(int slaId, int? expectedSbuId = null)
    {
        var sla = await _db.SLAs
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == slaId);

        if (sla is null) return (null, "");
        if (expectedSbuId.HasValue && sla.SbuId != expectedSbuId.Value) return (null, "");

        var sbuName = await _db.SBUs
            .Where(x => x.Id == sla.SbuId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{sla.SbuId}";

        // Services metadata (names/units)
        var svcIds = sla.SlaServices.Select(l => l.ServiceId).Distinct().ToList();
        var svcLookup = await _db.Services
            .Where(s => svcIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.Unit })
            .ToDictionaryAsync(s => s.Id, s => s);

        // Determine pricing date for Drafts
        var priceDate = sla.EffectiveFrom ?? DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var isSignedOrActive = string.Equals(sla.Status, "Active", StringComparison.OrdinalIgnoreCase)
                               || string.Equals(sla.Status, "Signed", StringComparison.OrdinalIgnoreCase);

        // Build service lines for PDF
        var lines = new List<InvoiceLine>();
        foreach (var row in sla.SlaServices)
        {
            svcLookup.TryGetValue(row.ServiceId, out var meta);
            var name = meta?.Name ?? $"Service #{row.ServiceId}";
            var unit = string.IsNullOrWhiteSpace(row.Unit) ? (meta?.Unit ?? "Unit") : row.Unit;

            decimal unitPrice = isSignedOrActive
                ? row.PriceAtSignature
                : await GetCurrentPrice(row.ServiceId, priceDate) ?? 0m;

            lines.Add(new InvoiceLine(name, unit, row.Quantity, unitPrice));
        }

        // Clauses
        var clauses = sla.SlaClauses
            .OrderBy(c => c.Id)
            .Select(c =>
            {
                var title = string.IsNullOrWhiteSpace(c.Title) ? "" : c.Title.Trim();
                var body = string.IsNullOrWhiteSpace(c.Body) ? "" : c.Body.Trim();
                return string.IsNullOrEmpty(title) ? body : $"{title}: {body}";
            })
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        // KPIs
        var kpiTypeIds = sla.SlaKpis.Select(k => k.KpiTypeId).Distinct().ToList();
        var ktypes = await _db.KpiTypes
            .Where(k => kpiTypeIds.Contains(k.Id))
            .Select(k => new { k.Id, k.Code, k.Name, k.Unit })
            .ToDictionaryAsync(k => k.Id, k => k);

        var kpiLines = sla.SlaKpis.Select(k =>
        {
            ktypes.TryGetValue(k.KpiTypeId, out var meta);
            return new SlaKpiLine(
                Code: meta?.Code ?? "",
                Name: meta?.Name ?? "",
                Unit: meta?.Unit ?? "",
                Target: k.Target,
                Window: k.MeasurementWindow,
                Penalty: k.PenaltyText
            );
        }).ToList();

        var stream = await _pdf.GenerateSlaPdfAsync(
            sbuName: sbuName,
            slaTitle: sla.Title,
            services: lines,
            clauses: clauses,
            kpis: kpiLines,
            effectiveFrom: sla.EffectiveFrom,
            effectiveTo: sla.EffectiveTo
        );

        var fileName = $"SLA_{sla.Id}_{DateTime.UtcNow:yyyyMMddHHmm}.pdf";
        return (stream, fileName);
    }

    // Helper reused elsewhere too
    private async Task<decimal?> GetCurrentPrice(int serviceId, DateOnly onDate)
    {
        var at = onDate.ToDateTime(TimeOnly.MinValue);
        var price = await _db.ServicePrices.AsNoTracking()
            .Where(p => p.ServiceId == serviceId
                     && p.EffectiveFrom <= at
                     && (p.EffectiveTo == null || p.EffectiveTo >= at))
            .OrderByDescending(p => p.EffectiveFrom)
            .Select(p => (decimal?)p.Price)
            .FirstOrDefaultAsync();
        return price;
    }
}
