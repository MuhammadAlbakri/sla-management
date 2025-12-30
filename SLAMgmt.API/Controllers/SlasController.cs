using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using SLAMgmt.API.Common; // PagedResult<T>
using SLAMgmt.API.Dtos;
using SLAMgmt.API.Infrastructure.Security;
using SLAMgmt.Domain;
using SLAMgmt.Infrastructure;
using SLAMgmt.Infrastructure.Services;
using System.Security.Claims;


namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "SbuDataManager")]
public class SlasController : ControllerBase
{
    private int CurrentUserId() =>
        int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    private int RequireSbuId()
    {
        // Try JWT claims first
        var v = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
        if (int.TryParse(v, out var id) && id > 0)
            return id;

        // Fallback to localStorage value from X-SBU header
        var headerSbu = Request.Headers["X-SBU"].FirstOrDefault();
        if (int.TryParse(headerSbu, out var headerId) && headerId > 0)
            return headerId;

        throw new UnauthorizedAccessException("Missing SBU scope.");
    }

    [HttpGet("debug/token")]
    [Authorize]
    public IActionResult DebugToken()
    {
        var claims = User.Claims.Select(c => new { c.Type, c.Value }).ToList();
        var sbuClaim = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;

        return Ok(new
        {
            claims,
            sbuClaim,
            hasSbuClaim = !string.IsNullOrEmpty(sbuClaim)
        });
    }

    [HttpGet("debug/auth")]
    [Authorize]
    public IActionResult DebugAuth()
    {
        // Get the current context from DI
        var currentContext = HttpContext.RequestServices.GetService<ICurrentContext>();

        if (currentContext == null)
        {
            return Ok(new { error = "CurrentContext is null" });
        }

        return Ok(new
        {
            isPlatformAdmin = currentContext.IsPlatformAdmin,
            isSbuAccountManager = currentContext.IsSbuAccountManager,
            currentSbuId = currentContext.CurrentSbuId,
            userId = currentContext.UserId,
            userRoles = User.Claims.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToList(),
            sbuClaim = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value
        });
    }

    private static DateOnly UtcToday() => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private readonly AppDbContext _db;
    private readonly IPdfService _pdf;
    private readonly IFileStorage _fs;
    private readonly IActivityLogger _log;
    private readonly IExcelExportService _excel;

    public SlasController(AppDbContext db, IActivityLogger log, IPdfService pdf, IFileStorage fs, IExcelExportService excel)
    {
        _db = db;
        _log = log;
        _pdf = pdf;
        _fs = fs;
        _excel = excel;
    }

    // GET /api/slas/{id}  (Viewer, SBU-scoped)
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs
            .AsNoTracking()
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == id && s.SbuId == sbud);

        return sla is null ? NotFound() : Ok(sla);
    }

    // POST /api/slas  -> create Draft (SbuDataManager, SBU-scoped)
    [HttpPost]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Create([FromBody] CreateSlaDto dto)
    {
        var sbud = RequireSbuId();
        if (dto.SbuId <= 0) return BadRequest("SbuId is required.");
        if (dto.SbuId != sbud) return Forbid();

        var now = DateTime.UtcNow;
        var sla = new Sla
        {
            SbuId = dto.SbuId,
            Title = string.IsNullOrWhiteSpace(dto.Title) ? "Draft SLA" : dto.Title!.Trim(),
            Status = "Draft",
            MajorVersion = 1,
            MinorVersion = 0,
            CreatedBy = CurrentUserId(),
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.SLAs.Add(sla);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = sla.Id }, new { sla.Id });
    }

    // ================= SERVICES (SbuDataManager, SBU-scoped, Draft only) =================

    [HttpPost("{slaId:int}/services")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> AddService(int slaId, [FromBody] AddSlaServiceDto dto)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.Include(s => s.SlaServices).FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify services on a Draft SLA.");

        if (dto.Quantity <= 0) return BadRequest("Quantity must be > 0.");
        if (string.IsNullOrWhiteSpace(dto.Unit)) dto.Unit = "Unit";

        if (sla.SlaServices.Any(x => x.ServiceId == dto.ServiceId))
            return Conflict("Service already added to this SLA.");

        var row = new SlaService
        {
            SlaId = slaId,
            ServiceId = dto.ServiceId,
            Quantity = dto.Quantity,
            Unit = dto.Unit,
            PriceAtSignature = 0m // set at signing
        };

        _db.SlaServices.Add(row);
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = slaId }, new { row.Id });
    }

    [HttpPut("{slaId:int}/services/{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> UpdateService(int slaId, int id, [FromBody] UpdateSlaServiceDto dto)
    {
        if (id != dto.Id) return BadRequest("ID mismatch.");
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify services on a Draft SLA.");

        var row = await _db.SlaServices.FirstOrDefaultAsync(x => x.Id == id && x.SlaId == slaId);
        if (row is null) return NotFound("SLA service row not found.");

        if (dto.Quantity <= 0) return BadRequest("Quantity must be > 0.");
        if (string.IsNullOrWhiteSpace(dto.Unit)) dto.Unit = "Unit";

        row.Quantity = dto.Quantity;
        row.Unit = dto.Unit;
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{slaId:int}/services/{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> RemoveService(int slaId, int id)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify services on a Draft SLA.");

        var row = await _db.SlaServices.FirstOrDefaultAsync(x => x.Id == id && x.SlaId == slaId);
        if (row is null) return NotFound("SLA service row not found.");

        _db.SlaServices.Remove(row);
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ================= CLAUSES (SbuDataManager, SBU-scoped, Draft only) =================

    [HttpPost("{slaId:int}/clauses")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> AddClause(int slaId, [FromBody] AddSlaClauseDto dto)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify clauses on a Draft SLA.");

        var clause = await _db.Clauses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.ClauseId);
        if (clause is null) return NotFound("Clause not found.");

        var row = new SlaClause
        {
            SlaId = slaId,
            ClauseId = clause.Id,
            Title = string.IsNullOrWhiteSpace(dto.TitleOverride) ? clause.Title : dto.TitleOverride!,
            Body = string.IsNullOrWhiteSpace(dto.BodyOverride) ? clause.Body : dto.BodyOverride!
        };

        _db.SlaClauses.Add(row);
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = slaId }, new { row.Id });
    }

    [HttpDelete("{slaId:int}/clauses/{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> RemoveClause(int slaId, int id)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify clauses on a Draft SLA.");

        var row = await _db.SlaClauses.FirstOrDefaultAsync(x => x.Id == id && x.SlaId == slaId);
        if (row is null) return NotFound("SLA clause row not found.");

        _db.SlaClauses.Remove(row);
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ================= KPIs (SbuDataManager, SBU-scoped, Draft only) =================

    [HttpPost("{slaId:int}/kpis")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> AddKpi(int slaId, [FromBody] AddSlaKpiDto dto)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify KPIs on a Draft SLA.");

        var kpiType = await _db.KpiTypes.AsNoTracking().FirstOrDefaultAsync(k => k.Id == dto.KpiTypeId);
        if (kpiType is null) return NotFound("KPI type not found.");

        var row = new SlaKpi
        {
            SlaId = slaId,
            KpiTypeId = dto.KpiTypeId,
            Target = dto.Target,
            MeasurementWindow = dto.MeasurementWindow,
            PenaltyText = dto.PenaltyText
        };

        _db.SlaKpis.Add(row);
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = slaId }, new { row.Id });
    }

    [HttpPut("{slaId:int}/kpis/{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> UpdateKpi(int slaId, int id, [FromBody] UpdateSlaKpiDto dto)
    {
        if (id != dto.Id) return BadRequest("ID mismatch.");
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify KPIs on a Draft SLA.");

        var row = await _db.SlaKpis.FirstOrDefaultAsync(x => x.Id == id && x.SlaId == slaId);
        if (row is null) return NotFound("SLA KPI row not found.");

        row.Target = dto.Target;
        row.MeasurementWindow = dto.MeasurementWindow;
        row.PenaltyText = dto.PenaltyText;

        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{slaId:int}/kpis/{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> RemoveKpi(int slaId, int id)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("You can only modify KPIs on a Draft SLA.");

        var row = await _db.SlaKpis.FirstOrDefaultAsync(x => x.Id == id && x.SlaId == slaId);
        if (row is null) return NotFound("SLA KPI row not found.");

        _db.SlaKpis.Remove(row);
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ================= SIGNING (SbuDataManager, SBU-scoped) =================

    [HttpPost("{slaId:int}/sign")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Sign(int slaId, [FromBody] SignSlaDto dto)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs.Include(s => s.SlaServices)
                                .FirstOrDefaultAsync(s => s.Id == slaId && s.SbuId == sbud);

        if (sla is null) return NotFound("SLA not found.");
        if (!string.Equals(sla.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Only Draft SLAs can be signed.");

        var effectiveFrom = dto.EffectiveFrom ?? UtcToday();
        sla.EffectiveFrom = effectiveFrom;
        sla.EffectiveTo = dto.EffectiveTo;

        var missingPrices = new List<int>();
        foreach (var row in sla.SlaServices)
        {
            var unitPrice = await GetCurrentPrice(row.ServiceId, effectiveFrom);
            if (unitPrice is null)
                missingPrices.Add(row.ServiceId);
            else
                row.PriceAtSignature = unitPrice.Value;
        }

        if (missingPrices.Count > 0)
        {
            var serviceNames = await _db.Services
                .Where(s => missingPrices.Contains(s.Id))
                .Select(s => new { s.Id, s.Code, s.Name })
                .ToListAsync();

            return BadRequest(new
            {
                error = "Cannot sign. One or more services have no current price.",
                effectiveFrom,
                servicesMissingPrices = serviceNames
            });
        }

        sla.Status = "Signed";
        sla.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return Ok(new { message = "SLA signed", sla.Id, sla.Status, sla.EffectiveFrom, sla.EffectiveTo });
    }

    // ================= VERSIONING (SbuDataManager, SBU-scoped) =================

    [HttpPost("{id:int}/version")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> CreateNewVersion(int id)
    {
        var sbud = RequireSbuId();

        var src = await _db.SLAs
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == id && s.SbuId == sbud);

        if (src is null) return NotFound("SLA not found.");

        var now = DateTime.UtcNow;

        var v = new Sla
        {
            SbuId = src.SbuId,
            Title = $"{src.Title} (v{src.MajorVersion + 1})",
            Status = "Draft",
            EffectiveFrom = null,
            EffectiveTo = null,
            SupersedesSlaId = src.Id,
            CreatedBy = CurrentUserId(),
            CreatedAt = now,
            UpdatedAt = now,
            MajorVersion = src.MajorVersion + 1,
            MinorVersion = 0
        };

        v.SlaServices = src.SlaServices?.Select(ss => new SlaService
        {
            ServiceId = ss.ServiceId,
            Quantity = ss.Quantity,
            Unit = ss.Unit,
            PriceAtSignature = ss.PriceAtSignature
        }).ToList() ?? new List<SlaService>();

        v.SlaClauses = src.SlaClauses?.Select(sc => new SlaClause
        {
            ClauseId = sc.ClauseId,
            Title = sc.Title,
            Body = sc.Body
        }).ToList() ?? new List<SlaClause>();

        v.SlaKpis = src.SlaKpis?.Select(sk => new SlaKpi
        {
            KpiTypeId = sk.KpiTypeId,
            Target = sk.Target,
            MeasurementWindow = sk.MeasurementWindow,
            PenaltyText = sk.PenaltyText
        }).ToList() ?? new List<SlaKpi>();

        _db.SLAs.Add(v);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = v.Id }, new { v.Id });
    }

    // ================= PDF (Viewer for preview; SbuDataManager for registered file) =================

    // POST /api/slas/{id}/pdf  -> generates and registers a file
    [HttpPost("{id:int}/pdf")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> GeneratePdf(int id)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == id && s.SbuId == sbud);

        if (sla is null) return NotFound(new { error = "SLA not found." });

        var sbuName = await _db.SBUs.Where(x => x.Id == sla.SbuId).Select(x => x.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{sla.SbuId}";

        var serviceIds = sla.SlaServices.Select(x => x.ServiceId).Distinct().ToList();
        var serviceMeta = await _db.Services
            .Where(s => serviceIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.Unit })
            .ToDictionaryAsync(s => s.Id, s => s);

        var svcLines = new List<InvoiceLine>();
        foreach (var row in sla.SlaServices.OrderBy(x => x.Id))
        {
            serviceMeta.TryGetValue(row.ServiceId, out var meta);
            var name = meta?.Name ?? $"Service #{row.ServiceId}";
            var unit = string.IsNullOrWhiteSpace(row.Unit) ? (meta?.Unit ?? "Unit") : row.Unit;
            var unitPrice = row.PriceAtSignature;
            svcLines.Add(new InvoiceLine(name, unit, row.Quantity, unitPrice));
        }

        var clauseBodies = sla.SlaClauses
            .OrderBy(c => c.Id)
            .Select(c =>
            {
                var title = string.IsNullOrWhiteSpace(c.Title) ? null : c.Title.Trim();
                var body = string.IsNullOrWhiteSpace(c.Body) ? "" : c.Body.Trim();
                return title is null ? body : $"{title}\n{body}";
            })
            .ToList();

        var kpiTypeIds = sla.SlaKpis.Select(k => k.KpiTypeId).Distinct().ToList();
        var kpiTypes = await _db.KpiTypes
            .Where(k => kpiTypeIds.Contains(k.Id))
            .Select(k => new { k.Id, k.Code, k.Name, k.Unit })
            .ToDictionaryAsync(k => k.Id, k => k);

        var kpiLines = new List<SlaKpiLine>();
        foreach (var k in sla.SlaKpis.OrderBy(x => x.Id))
        {
            kpiTypes.TryGetValue(k.KpiTypeId, out var kt);
            var code = kt?.Code ?? $"KPI#{k.KpiTypeId}";
            var name = kt?.Name ?? "-";
            var unit = kt?.Unit ?? "-";
            kpiLines.Add(new SlaKpiLine(code, name, unit, k.Target, k.MeasurementWindow, k.PenaltyText));
        }

        var pdf = await _pdf.GenerateSlaPdfAsync(
            sbuName: sbuName,
            slaTitle: sla.Title ?? $"SLA #{sla.Id}",
            services: svcLines,
            clauses: clauseBodies,
            kpis: kpiLines,
            effectiveFrom: sla.EffectiveFrom,
            effectiveTo: sla.EffectiveTo
        );

        var fileName = $"SLA_{sla.Id}_{DateTime.UtcNow:yyyyMMddHHmm}.pdf";
        var rec = await _fs.RegisterAsync(
            slaId: sla.Id,
            fileName: fileName,
            contentType: "application/pdf",
            content: pdf,
            by: CurrentUserId()
        );

        return CreatedAtAction(nameof(Get), new { id = sla.Id }, new
        {
            slaId = sla.Id,
            fileId = rec.Id,
            fileName = rec.FileName
        });
    }

    // GET /api/slas/{id}/pdf/preview  -> streams a fresh SLA PDF (not registered)
    [HttpGet("{id:int}/pdf/preview")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> PreviewPdf(int id)
    {
        var sbud = RequireSbuId();

        var sla = await _db.SLAs
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == id && s.SbuId == sbud);

        if (sla is null) return NotFound();

        var sbuName = await _db.SBUs.Where(x => x.Id == sla.SbuId).Select(x => x.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{sla.SbuId}";

        var serviceIds = sla.SlaServices.Select(x => x.ServiceId).Distinct().ToList();
        var serviceMeta = await _db.Services
            .Where(s => serviceIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.Unit })
            .ToDictionaryAsync(s => s.Id, s => s);

        var svcLines = sla.SlaServices
            .OrderBy(x => x.Id)
            .Select(row =>
            {
                serviceMeta.TryGetValue(row.ServiceId, out var meta);
                var name = meta?.Name ?? $"Service #{row.ServiceId}";
                var unit = string.IsNullOrWhiteSpace(row.Unit) ? (meta?.Unit ?? "Unit") : row.Unit;
                var unitPrice = row.PriceAtSignature;
                return new InvoiceLine(name, unit, row.Quantity, unitPrice);
            })
            .ToList();

        var clauseBodies = sla.SlaClauses
            .OrderBy(c => c.Id)
            .Select(c =>
            {
                var title = string.IsNullOrWhiteSpace(c.Title) ? null : c.Title.Trim();
                var body = string.IsNullOrWhiteSpace(c.Body) ? "" : c.Body.Trim();
                return title is null ? body : $"{title}\n{body}";
            })
            .ToList();

        var kpiTypeIds = sla.SlaKpis.Select(k => k.KpiTypeId).Distinct().ToList();
        var kpiTypes = await _db.KpiTypes
            .Where(k => kpiTypeIds.Contains(k.Id))
            .Select(k => new { k.Id, k.Code, k.Name, k.Unit })
            .ToDictionaryAsync(k => k.Id, k => k);

        var kpiLines = sla.SlaKpis
            .OrderBy(x => x.Id)
            .Select(k =>
            {
                kpiTypes.TryGetValue(k.KpiTypeId, out var kt);
                var code = kt?.Code ?? $"KPI#{k.KpiTypeId}";
                var name = kt?.Name ?? "-";
                var unit = kt?.Unit ?? "-";
                return new SlaKpiLine(code, name, unit, k.Target, k.MeasurementWindow, k.PenaltyText);
            })
            .ToList();

        var pdf = await _pdf.GenerateSlaPdfAsync(
            sbuName: sbuName,
            slaTitle: sla.Title ?? $"SLA #{sla.Id}",
            services: svcLines,
            clauses: clauseBodies,
            kpis: kpiLines,
            effectiveFrom: sla.EffectiveFrom,
            effectiveTo: sla.EffectiveTo
        );

        pdf.Position = 0;
        return File(pdf, "application/pdf", enableRangeProcessing: true);
    }

    // ===== Helpers =====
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

    // GET /api/slas/{slaId}/search?term=network  (Viewer, SBU-scoped)
    [HttpGet("{slaId:int}/search")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> SearchInside(int slaId, [FromQuery] string term)
    {
        if (string.IsNullOrWhiteSpace(term))
            return BadRequest("term is required");
        term = term.Trim();

        var sbud = RequireSbuId();
        var exists = await _db.SLAs.AsNoTracking()
            .AnyAsync(s => s.Id == slaId && s.SbuId == sbud);
        if (!exists) return NotFound("SLA not found.");

        var serviceMatches = await _db.SlaServices.AsNoTracking()
            .Where(r => r.SlaId == slaId)
            .Join(_db.Services, r => r.ServiceId, s => s.Id, (r, s) => new { r, s })
            .Where(x =>
                x.s.Name.Contains(term) ||
                x.s.Code.Contains(term) ||
                (x.s.Description != null && x.s.Description.Contains(term)))
            .Select(x => new
            {
                type = "service",
                id = x.r.Id,
                x.s.Code,
                x.s.Name,
                x.r.Unit,
                x.r.Quantity,
                x.r.PriceAtSignature
            })
            .Take(20)
            .ToListAsync();

        var clauseMatches = await _db.SlaClauses.AsNoTracking()
            .Where(c => c.SlaId == slaId &&
                ((c.Title != null && c.Title.Contains(term)) ||
                 (c.Body != null && c.Body.Contains(term))))
            .Select(c => new { type = "clause", id = c.Id, c.Title })
            .Take(20)
            .ToListAsync();

        var kpiMatches = await _db.SlaKpis.AsNoTracking()
            .Where(k => k.SlaId == slaId)
            .Join(_db.KpiTypes, k => k.KpiTypeId, t => t.Id, (k, t) => new { k, t })
            .Where(x =>
                x.t.Code.Contains(term) ||
                x.t.Name.Contains(term) ||
                x.t.Unit.Contains(term))
            .Select(x => new
            {
                type = "kpi",
                id = x.k.Id,
                x.t.Code,
                x.t.Name,
                x.t.Unit,
                x.k.Target,
                x.k.MeasurementWindow
            })
            .Take(20)
            .ToListAsync();

        return Ok(new { slaId, term, services = serviceMatches, clauses = clauseMatches, kpis = kpiMatches });
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<SlaListDto>>> List([FromQuery] SlaQuery query)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? 50 : query.PageSize, 1, 200);

        // Use Set<Sla>() so it works regardless of DbSet property name (SLAs, Slas, etc.)
        IQueryable<Sla> q = _db.Set<Sla>().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
            q = q.Where(s => s.Title.Contains(query.Search));

        if (query.SbuId.HasValue)
            q = q.Where(s => s.SbuId == query.SbuId.Value);

        if (!string.IsNullOrWhiteSpace(query.Status))
            q = q.Where(s => s.Status == query.Status);

        // Date range filtering
        if (query.EffectiveFrom.HasValue)
            q = q.Where(s => !s.EffectiveTo.HasValue || s.EffectiveTo >= query.EffectiveFrom);

        if (query.EffectiveTo.HasValue)
            q = q.Where(s => !s.EffectiveFrom.HasValue || s.EffectiveFrom <= query.EffectiveTo);

        var shaped = q.Select(s => new SlaListDto
        {
            Id = s.Id,
            SbuId = s.SbuId,
            Title = s.Title,
            Status = s.Status,
            MajorVersion = s.MajorVersion,
            MinorVersion = s.MinorVersion,
            EffectiveFrom = s.EffectiveFrom,
            EffectiveTo = s.EffectiveTo,
            LatestFileId = _db.Files
        .Where(f => f.SlaId == s.Id
                 && f.ContentType != null
                 && EF.Functions.Like(f.ContentType, "application/pdf%"))
        .OrderByDescending(f => f.UploadedAt)
        .Select(f => (int?)f.Id)
        .FirstOrDefault()
        });


        var total = await shaped.CountAsync();

        var items = await shaped
            .OrderByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        foreach (var i in items)
        {
            i.HasPdf = i.LatestFileId.HasValue;
            i.Version = $"{i.MajorVersion}.{i.MinorVersion}";
        }

        return Ok(new PagedResult<SlaListDto>
        {
            Items = items,
            Total = total,
            Page = page,
            PageSize = pageSize
        });
    }

    // DELETE /api/slas/{id}/force
    [HttpDelete("{id:int}/force")]
    [Authorize(Roles = "Platform Admin,PlatformAdmin")]
    public async Task<IActionResult> ForceDeleteSla(int id)
    {
        var sla = await _db.SLAs.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == id);
        if (sla is null) return NotFound();

        // 1) Delete physical files (disk + DB Files row via IFileStorage)
        var fileIds = await _db.Files.IgnoreQueryFilters()
            .Where(f => f.SlaId == id)
            .Select(f => f.Id)
            .ToListAsync();

        foreach (var fid in fileIds)
            await _fs.DeleteAsync(fid);

        // 2) Dynamically delete ALL direct dependents that FK to dbo.SLAs (no guessing table names)
        using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            var sql = @"
DECLARE @SlaId INT = {0};
DECLARE @sql  NVARCHAR(MAX) = N'';
DECLARE @crlf NVARCHAR(2) = CHAR(13)+CHAR(10);

-- If Files table still has rows (in case storage delete failed), wipe them.
IF EXISTS (SELECT 1 FROM sys.tables t WHERE t.name = 'Files' AND SCHEMA_NAME(t.schema_id) = 'dbo')
BEGIN
    IF EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = OBJECT_ID(N'dbo.Files') AND c.name = 'SlaId')
        SET @sql = @sql + N'DELETE FROM dbo.Files WHERE SlaId = @SlaId;' + @crlf;
END

;WITH fks AS (
    SELECT
        sch.name  AS schema_name,
        t.name    AS table_name,
        c.name    AS col_name
    FROM sys.foreign_keys fk
    JOIN sys.tables      t   ON t.object_id = fk.parent_object_id
    JOIN sys.schemas     sch ON sch.schema_id = t.schema_id
    JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
    JOIN sys.columns     c   ON c.object_id = t.object_id AND c.column_id = fkc.parent_column_id
    JOIN sys.tables      rt  ON rt.object_id = fk.referenced_object_id
    JOIN sys.schemas     rsch ON rsch.schema_id = rt.schema_id
    WHERE rsch.name = 'dbo' AND rt.name = 'SLAs'
)
SELECT @sql = @sql +
       N'DELETE FROM ' + QUOTENAME(schema_name) + N'.' + QUOTENAME(table_name) +
       N' WHERE '      + QUOTENAME(col_name)     + N' = @SlaId;' + @crlf
FROM fks
WHERE NOT (schema_name = 'dbo' AND table_name = 'Files' AND col_name = 'SlaId');

SET @sql = @sql + N'DELETE FROM dbo.SLAs WHERE Id = @SlaId;' + @crlf;

EXEC sp_executesql @sql, N'@SlaId int', @SlaId=@SlaId;
";
            await _db.Database.ExecuteSqlRawAsync(sql, id);
            await tx.CommitAsync();
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return Problem(title: "Force delete failed",
                           detail: ex.GetBaseException().Message,
                           statusCode: StatusCodes.Status409Conflict);
        }

        try { await _log.LogAsync(id, "ForceDelete", "Platform Admin force-deleted SLA", GetUserId()); } catch { }
        return NoContent();
    }

    private int GetUserId() =>
    int.TryParse(User.FindFirst("uid")?.Value, out var uid) ? uid : 0;

    // ========== VERSION CONTROL METHODS ==========

    // POST /api/slas/{id}/new-version
    [HttpPost("{id:int}/new-version")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> CreateNewVersion(int id, [FromBody] CreateSlaVersionDto dto)
    {
        var sbuId = RequireSbuId();

        // Get the original SLA
        var originalSla = await _db.SLAs
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == id && s.SbuId == sbuId);

        if (originalSla == null) return NotFound();

        // Create new version
        var newSla = new Sla
        {
            SbuId = originalSla.SbuId,
            Title = originalSla.Title,
            Status = "Draft",
            MajorVersion = dto.IsMajorVersion ? originalSla.MajorVersion + 1 : originalSla.MajorVersion,
            MinorVersion = dto.IsMajorVersion ? 0 : originalSla.MinorVersion + 1,
            SupersedesSlaId = originalSla.Id,
            CreatedBy = CurrentUserId(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        // Copy services
        foreach (var svc in originalSla.SlaServices)
        {
            newSla.SlaServices.Add(new SlaService
            {
                ServiceId = svc.ServiceId,
                Quantity = svc.Quantity,
                Unit = svc.Unit,
                PriceAtSignature = svc.PriceAtSignature
            });
        }

        // Copy clauses
        foreach (var clause in originalSla.SlaClauses)
        {
            newSla.SlaClauses.Add(new SlaClause
            {
                ClauseId = clause.ClauseId,
                Title = clause.Title,
                Body = clause.Body,
                Category = clause.Category
            });
        }

        // Copy KPIs
        foreach (var kpi in originalSla.SlaKpis)
        {
            newSla.SlaKpis.Add(new SlaKpi
            {
                KpiTypeId = kpi.KpiTypeId,
                Target = kpi.Target,
                MeasurementWindow = kpi.MeasurementWindow,
                PenaltyText = kpi.PenaltyText
            });
        }

        _db.SLAs.Add(newSla);
        await _db.SaveChangesAsync();

        await _log.LogAsync(newSla.Id, "Version Created",
    $"Created version {newSla.MajorVersion}.{newSla.MinorVersion} from SLA #{originalSla.Id}", CurrentUserId());

        return CreatedAtAction(nameof(Get), new { id = newSla.Id }, new { id = newSla.Id, version = $"{newSla.MajorVersion}.{newSla.MinorVersion}" });
    }

    // GET /api/slas/{id}/history
    [HttpGet("{id:int}/history")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> GetVersionHistory(int id)
    {
        var sbuId = RequireSbuId();

        // Get the SLA and verify ownership
        var sla = await _db.SLAs.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && s.SbuId == sbuId);

        if (sla == null) return NotFound();

        // Build a list of all related versions
        var allVersions = new List<Sla>();
        var visited = new HashSet<int>();

        // Find the root SLA (the one with no SupersedesSlaId)
        var current = sla;
        while (current.SupersedesSlaId.HasValue && !visited.Contains(current.Id))
        {
            visited.Add(current.Id);
            var parent = await _db.SLAs.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == current.SupersedesSlaId.Value && s.SbuId == sbuId);
            if (parent == null) break;
            current = parent;
        }

        // Now get all versions from this root
        var rootId = current.Id;
        var versions = await _db.SLAs.AsNoTracking()
            .Where(s => s.SbuId == sbuId && (s.Id == rootId || s.SupersedesSlaId == rootId))
            .OrderByDescending(s => s.MajorVersion)
            .ThenByDescending(s => s.MinorVersion)
            .Select(s => new
            {
                s.Id,
                s.Title,
                s.Status,
                Version = $"{s.MajorVersion}.{s.MinorVersion}",
                s.MajorVersion,
                s.MinorVersion,
                s.EffectiveFrom,
                s.EffectiveTo,
                s.CreatedAt,
                s.SupersedesSlaId,
                IsCurrent = s.Id == id
            })
            .ToListAsync();

        // Also check for versions that supersede any of these
        var allIds = versions.Select(v => v.Id).ToList();
        var children = await _db.SLAs.AsNoTracking()
            .Where(s => s.SbuId == sbuId && s.SupersedesSlaId.HasValue && allIds.Contains(s.SupersedesSlaId.Value))
            .OrderByDescending(s => s.MajorVersion)
            .ThenByDescending(s => s.MinorVersion)
            .Select(s => new
            {
                s.Id,
                s.Title,
                s.Status,
                Version = $"{s.MajorVersion}.{s.MinorVersion}",
                s.MajorVersion,
                s.MinorVersion,
                s.EffectiveFrom,
                s.EffectiveTo,
                s.CreatedAt,
                s.SupersedesSlaId,
                IsCurrent = s.Id == id
            })
            .ToListAsync();

        var allResults = versions.Concat(children)
            .OrderByDescending(v => v.MajorVersion)
            .ThenByDescending(v => v.MinorVersion)
            .ToList();

        return Ok(allResults);
    }

    // GET /api/slas/export/excel
    [HttpGet("export/excel")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> ExportToExcel([FromQuery] SlaQuery query)
    {
        var sbuId = RequireSbuId();

        IQueryable<Sla> q = _db.Set<Sla>().AsNoTracking();

        // Apply same filters as List endpoint
        if (!string.IsNullOrWhiteSpace(query.Search))
            q = q.Where(s => s.Title.Contains(query.Search));

        if (query.SbuId.HasValue)
            q = q.Where(s => s.SbuId == query.SbuId.Value);
        else
            q = q.Where(s => s.SbuId == sbuId); // Default to current SBU

        if (!string.IsNullOrWhiteSpace(query.Status))
            q = q.Where(s => s.Status == query.Status);

        if (query.EffectiveFrom.HasValue)
            q = q.Where(s => !s.EffectiveTo.HasValue || s.EffectiveTo >= query.EffectiveFrom);

        if (query.EffectiveTo.HasValue)
            q = q.Where(s => !s.EffectiveFrom.HasValue || s.EffectiveFrom <= query.EffectiveTo);

        var data = await q
            .OrderByDescending(s => s.Id)
            .Select(s => new SlaReportRow(
                s.Id,
                s.SbuId,
                s.Title,
                s.Status,
                s.MajorVersion,
                s.MinorVersion,
                s.EffectiveFrom,
                s.EffectiveTo,
                s.CreatedAt
            ))
            .ToListAsync();

        var stream = _excel.GenerateSlaReport(data);
        var fileName = $"SLA_Report_{DateTime.UtcNow:yyyyMMdd_HHmmss}.xlsx";

        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    // GET /api/slas/compare?slaId1={id1}&slaId2={id2}
    [HttpGet("compare")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> CompareSlas([FromQuery] int slaId1, [FromQuery] int slaId2)
    {
        var sbuId = RequireSbuId();

        var sla1 = await _db.SLAs
            .AsNoTracking()
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == slaId1 && s.SbuId == sbuId);

        var sla2 = await _db.SLAs
            .AsNoTracking()
            .Include(s => s.SlaServices)
            .Include(s => s.SlaClauses)
            .Include(s => s.SlaKpis)
            .FirstOrDefaultAsync(s => s.Id == slaId2 && s.SbuId == sbuId);

        if (sla1 is null || sla2 is null)
            return NotFound(new { error = "One or both SLAs not found" });

        var comparison = new
        {
            sla1 = new
            {
                id = sla1.Id,
                title = sla1.Title,
                version = $"{sla1.MajorVersion}.{sla1.MinorVersion}",
                status = sla1.Status,
                effectiveFrom = sla1.EffectiveFrom,
                effectiveTo = sla1.EffectiveTo,
                servicesCount = sla1.SlaServices.Count,
                clausesCount = sla1.SlaClauses.Count,
                kpisCount = sla1.SlaKpis.Count,
                services = sla1.SlaServices.Select(s => new { s.ServiceId, s.Quantity, s.Unit }).ToList(),
                clauses = sla1.SlaClauses.Select(c => new { c.ClauseId, c.Title, c.Body }).ToList(),
                kpis = sla1.SlaKpis.Select(k => new { k.KpiTypeId, k.Target, k.MeasurementWindow }).ToList()
            },
            sla2 = new
            {
                id = sla2.Id,
                title = sla2.Title,
                version = $"{sla2.MajorVersion}.{sla2.MinorVersion}",
                status = sla2.Status,
                effectiveFrom = sla2.EffectiveFrom,
                effectiveTo = sla2.EffectiveTo,
                servicesCount = sla2.SlaServices.Count,
                clausesCount = sla2.SlaClauses.Count,
                kpisCount = sla2.SlaKpis.Count,
                services = sla2.SlaServices.Select(s => new { s.ServiceId, s.Quantity, s.Unit }).ToList(),
                clauses = sla2.SlaClauses.Select(c => new { c.ClauseId, c.Title, c.Body }).ToList(),
                kpis = sla2.SlaKpis.Select(k => new { k.KpiTypeId, k.Target, k.MeasurementWindow }).ToList()
            },
            differences = new
            {
                servicesAdded = sla2.SlaServices.Count - sla1.SlaServices.Count,
                clausesAdded = sla2.SlaClauses.Count - sla1.SlaClauses.Count,
                kpisAdded = sla2.SlaKpis.Count - sla1.SlaKpis.Count
            }
        };

        return Ok(comparison);
    }

}
