using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Dtos;
using SLAMgmt.Infrastructure;
using SLAMgmt.Domain;
using System.Text.Json;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class InvoicesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IPdfService _pdf;
    private readonly IFileStorage _fs;

    public InvoicesController(AppDbContext db, IPdfService pdf, IFileStorage fs)
    {
        _db = db;
        _pdf = pdf;
        _fs = fs;
    }

    private int CurrentUserId() =>
        int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    // --- SBU helpers -------------------------------------------------------
    // Require SBU id from caller’s claims. Adjust claim type if yours differs.
    private int RequireSbuId()
    {
        var sbuClaim = User.FindFirst("sbuId")?.Value ?? User.FindFirst("sbu")?.Value;
        if (!int.TryParse(sbuClaim, out var sbuId) || sbuId <= 0)
            throw new UnauthorizedAccessException("Missing SBU scope.");
        return sbuId;
    }
    private bool IsSameSbu(int entitySbuId) => entitySbuId == RequireSbuId();

    // ======================================================================
    // GET: api/invoices?from=2025-01-01&to=2025-12-31&page=1&pageSize=20
    // Policy: Viewer | SBU-scoped
    // ======================================================================
    [HttpGet]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> List(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        var sbud = RequireSbuId();

        var q = _db.Invoices.AsNoTracking().Where(x => x.SbuId == sbud);

        if (from.HasValue)
        {
            var f = DateOnly.FromDateTime(from.Value.Date);
            q = q.Where(x => x.PeriodEnd >= f);
        }
        if (to.HasValue)
        {
            var t = DateOnly.FromDateTime(to.Value.Date);
            q = q.Where(x => x.PeriodStart <= t);
        }

        var total = await q.CountAsync();

        var items = await q
            .OrderByDescending(x => x.PeriodStart)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new InvoiceListItemDto
            {
                Id = x.Id,
                SbuId = x.SbuId,
                PeriodStart = x.PeriodStart,
                PeriodEnd = x.PeriodEnd,
                Amount = x.Amount,
                Currency = x.Currency,
                JsonDetails = x.JsonDetails,
                PdfFileId = x.PdfFileId,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync();

        return Ok(new { total, page, pageSize, items });
    }

    // ======================================================================
    // GET: api/invoices/555
    // Policy: Viewer | SBU-scoped (entity must belong to caller’s SBU)
    // ======================================================================
    [HttpGet("{id:int}")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> Get(int id)
    {
        var sbud = RequireSbuId();
        var e = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.SbuId == sbud);
        return e is null ? NotFound() : Ok(e);
    }

    // ======================================================================
    // POST: api/invoices
    // Policy: SbuDataManager | SBU-scoped (payload SbuId must match caller)
    // ======================================================================
    [HttpPost]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Create([FromBody] InvoiceCreateDto dto)
    {
        var sbud = RequireSbuId();
        if (dto.SbuId != sbud) return Forbid(); // enforce SBU scope

        if (!await _db.SBUs.AnyAsync(s => s.Id == dto.SbuId))
            return BadRequest("Invalid SbuId.");

        if (dto.PeriodEnd < dto.PeriodStart)
            return BadRequest("PeriodEnd must be >= PeriodStart.");
        if (dto.Amount < 0) return BadRequest("Amount must be >= 0.");

        var e = new Invoice
        {
            SbuId = dto.SbuId,
            PeriodStart = dto.PeriodStart,
            PeriodEnd = dto.PeriodEnd,
            Amount = dto.Amount,
            Currency = string.IsNullOrWhiteSpace(dto.Currency) ? "SAR" : dto.Currency.Trim(),
            JsonDetails = dto.JsonDetails ?? string.Empty,
            PdfFileId = dto.PdfFileId,
            CreatedAt = DateTime.UtcNow
        };

        _db.Invoices.Add(e);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = e.Id }, new { e.Id });
    }

    // ======================================================================
    // PUT: api/invoices/555
    // Policy: SbuDataManager | SBU-scoped
    // ======================================================================
    [HttpPut("{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Update(int id, [FromBody] InvoiceUpdateDto dto)
    {
        if (id != dto.Id) return BadRequest("ID mismatch.");
        if (dto.PeriodEnd < dto.PeriodStart) return BadRequest("PeriodEnd must be >= PeriodStart.");
        if (dto.Amount < 0) return BadRequest("Amount must be >= 0.");

        var e = await _db.Invoices.FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        if (!IsSameSbu(e.SbuId)) return Forbid();

        e.PeriodStart = dto.PeriodStart;
        e.PeriodEnd = dto.PeriodEnd;
        e.Amount = dto.Amount;
        e.Currency = string.IsNullOrWhiteSpace(dto.Currency) ? e.Currency : dto.Currency.Trim();
        e.JsonDetails = dto.JsonDetails ?? string.Empty;
        e.PdfFileId = dto.PdfFileId;

        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ======================================================================
    // DELETE: api/invoices/555
    // Policy: SbuDataManager | SBU-scoped
    // ======================================================================
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await _db.Invoices.FindAsync(id);
        if (e is null) return NotFound();
        if (!IsSameSbu(e.SbuId)) return Forbid();

        _db.Invoices.Remove(e);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ======================================================================
    // POST: /api/invoices/generate
    // Body: { "sbuId": 1, "periodStart":"2025-01-01", "periodEnd":"2025-01-31", "currency":"SAR" }
    // Policy: SbuDataManager | SBU-scoped
    // ======================================================================
    public record GenerateInvoiceDto(int SbuId, DateOnly PeriodStart, DateOnly PeriodEnd, string? Currency);

    [HttpPost("generate")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> Generate([FromBody] GenerateInvoiceDto dto)
    {
        var sbud = RequireSbuId();
        if (dto.SbuId != sbud) return Forbid();
        if (dto.SbuId <= 0) return BadRequest("SbuId is required.");
        if (dto.PeriodEnd < dto.PeriodStart) return BadRequest("PeriodEnd must be >= PeriodStart.");

        var sbuName = await _db.SBUs
            .Where(x => x.Id == dto.SbuId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{dto.SbuId}";

        // Pull all Signed SLAs that overlap the period and belong to the SBU
        var slas = await _db.SLAs
            .Where(s => s.SbuId == dto.SbuId
                        && s.Status == "Signed"
                        && s.EffectiveFrom <= dto.PeriodEnd
                        && (s.EffectiveTo == null || s.EffectiveTo >= dto.PeriodStart))
            .Include(s => s.SlaServices)
            .AsNoTracking()
            .ToListAsync();

        // Resolve service names/units
        var svcIds = slas.SelectMany(s => s.SlaServices).Select(l => l.ServiceId).Distinct().ToList();
        var svcLookup = await _db.Services
            .Where(s => svcIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.Unit })
            .ToDictionaryAsync(s => s.Id, s => s);

        // Group lines by (ServiceId, Unit, PriceAtSignature)
        var buckets = new Dictionary<(int sid, string unit, decimal price), (string name, decimal qty)>();
        foreach (var sla in slas)
        {
            foreach (var row in sla.SlaServices)
            {
                svcLookup.TryGetValue(row.ServiceId, out var meta);
                var name = meta?.Name ?? $"Service #{row.ServiceId}";
                var unit = string.IsNullOrWhiteSpace(row.Unit) ? (meta?.Unit ?? "Unit") : row.Unit;
                var key = (row.ServiceId, unit, row.PriceAtSignature);
                if (buckets.TryGetValue(key, out var cur))
                    buckets[key] = (name, cur.qty + row.Quantity);
                else
                    buckets[key] = (name, row.Quantity);
            }
        }

        var items = buckets.Select(b =>
            new InvoiceLine(b.Value.name, b.Key.unit, b.Value.qty, b.Key.price)).ToList();

        var amount = items.Sum(i => i.Quantity * i.UnitPrice);
        var currency = string.IsNullOrWhiteSpace(dto.Currency) ? "SAR" : dto.Currency!.Trim();

        // Create invoice row
        var inv = new Invoice
        {
            SbuId = dto.SbuId,
            PeriodStart = dto.PeriodStart,
            PeriodEnd = dto.PeriodEnd,
            Amount = amount,
            Currency = currency,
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
        _db.Invoices.Add(inv);
        await _db.SaveChangesAsync();

        // Generate PDF
        var pdf = await _pdf.GenerateInvoiceAsync(
            sbuName: sbuName,
            periodStart: dto.PeriodStart,
            periodEnd: dto.PeriodEnd,
            currency: currency,
            items: items,
            invoiceId: inv.Id
        );

        // Register file and update invoice
        var file = await _fs.RegisterAsync(
            slaId: null,
            fileName: $"INV_{dto.SbuId}_{dto.PeriodStart:yyyyMMdd}-{dto.PeriodEnd:yyyyMMdd}_{inv.Id}.pdf",
            contentType: "application/pdf",
            content: pdf,
            by: CurrentUserId()
        );

        inv.PdfFileId = file.Id;
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = inv.Id }, new
        {
            invoiceId = inv.Id,
            fileId = inv.PdfFileId,
            amount,
            currency
        });
    }

    // ======================================================================
    // POST: /api/invoices/{id}/pdf
    // Policy: SbuDataManager | SBU-scoped (mutates fileId)
    // ======================================================================
    [HttpPost("{id:int}/pdf")]
    [Authorize(Policy = "SbuDataManager")]
    public async Task<IActionResult> GeneratePdfForInvoice(int id)
    {
        var inv = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id);
        if (inv is null) return NotFound(new { error = "Invoice not found." });
        if (!IsSameSbu(inv.SbuId)) return Forbid();

        var sbuName = await _db.SBUs.Where(x => x.Id == inv.SbuId).Select(x => x.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{inv.SbuId}";

        List<InvoiceLine> items;

        // Try parse items from JsonDetails if present
        if (!string.IsNullOrWhiteSpace(inv.JsonDetails))
        {
            try
            {
                using var doc = JsonDocument.Parse(inv.JsonDetails);
                var itemsEl = doc.RootElement.GetProperty("items");
                items = new List<InvoiceLine>();
                foreach (var el in itemsEl.EnumerateArray())
                {
                    var name = el.GetProperty("serviceName").GetString() ?? el.GetProperty("ServiceName").GetString() ?? "-";
                    var unit = el.GetProperty("unit").GetString() ?? el.GetProperty("Unit").GetString() ?? "Unit";
                    var qty = el.TryGetProperty("quantity", out var q1) ? q1.GetDecimal() : el.GetProperty("Quantity").GetDecimal();
                    var price = el.TryGetProperty("unitPrice", out var p1) ? p1.GetDecimal() : el.GetProperty("UnitPrice").GetDecimal();
                    items.Add(new InvoiceLine(name, unit, qty, price));
                }
            }
            catch
            {
                // fall back to recompute (schema might differ)
                items = await RecomputeInvoiceLines(inv.SbuId, inv.PeriodStart, inv.PeriodEnd);
            }
        }
        else
        {
            items = await RecomputeInvoiceLines(inv.SbuId, inv.PeriodStart, inv.PeriodEnd);
        }

        var pdf = await _pdf.GenerateInvoiceAsync(
            sbuName: sbuName,
            periodStart: inv.PeriodStart,
            periodEnd: inv.PeriodEnd,
            currency: string.IsNullOrWhiteSpace(inv.Currency) ? "SAR" : inv.Currency!,
            items: items,
            invoiceId: inv.Id
        );

        var file = await _fs.RegisterAsync(
            slaId: null,
            fileName: $"INV_{inv.SbuId}_{inv.PeriodStart:yyyyMMdd}-{inv.PeriodEnd:yyyyMMdd}_{inv.Id}.pdf",
            contentType: "application/pdf",
            content: pdf,
            by: CurrentUserId()
        );

        inv.PdfFileId = file.Id;
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = inv.Id }, new
        {
            invoiceId = inv.Id,
            fileId = file.Id
        });
    }

    // ======================================================================
    // GET: /api/invoices/{id}/pdf/preview
    // Policy: Viewer | SBU-scoped (read-only stream)
    // ======================================================================
    [HttpGet("{id:int}/pdf/preview")]
    [Authorize(Policy = "Viewer")]
    public async Task<IActionResult> PreviewPdf(int id)
    {
        var sbud = RequireSbuId();

        var inv = await _db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == id && i.SbuId == sbud);
        if (inv is null) return NotFound();

        var sbuName = await _db.SBUs.Where(x => x.Id == inv.SbuId).Select(x => x.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{inv.SbuId}";

        List<InvoiceLine> items;

        if (!string.IsNullOrWhiteSpace(inv.JsonDetails))
        {
            try
            {
                using var doc = JsonDocument.Parse(inv.JsonDetails);
                var itemsEl = doc.RootElement.GetProperty("items");
                items = new List<InvoiceLine>();
                foreach (var el in itemsEl.EnumerateArray())
                {
                    var name = el.GetProperty("serviceName").GetString() ?? el.GetProperty("ServiceName").GetString() ?? "-";
                    var unit = el.GetProperty("unit").GetString() ?? el.GetProperty("Unit").GetString() ?? "Unit";
                    var qty = el.TryGetProperty("quantity", out var q1) ? q1.GetDecimal() : el.GetProperty("Quantity").GetDecimal();
                    var price = el.TryGetProperty("unitPrice", out var p1) ? p1.GetDecimal() : el.GetProperty("UnitPrice").GetDecimal();
                    items.Add(new InvoiceLine(name, unit, qty, price));
                }
            }
            catch
            {
                items = await RecomputeInvoiceLines(inv.SbuId, inv.PeriodStart, inv.PeriodEnd);
            }
        }
        else
        {
            items = await RecomputeInvoiceLines(inv.SbuId, inv.PeriodStart, inv.PeriodEnd);
        }

        var pdf = await _pdf.GenerateInvoiceAsync(
            sbuName: sbuName,
            periodStart: inv.PeriodStart,
            periodEnd: inv.PeriodEnd,
            currency: string.IsNullOrWhiteSpace(inv.Currency) ? "SAR" : inv.Currency!,
            items: items,
            invoiceId: inv.Id
        );

        pdf.Position = 0;
        return File(pdf, "application/pdf", enableRangeProcessing: true);
    }

    // ---------- helpers ----------
    private async Task<List<InvoiceLine>> RecomputeInvoiceLines(int sbuId, DateOnly from, DateOnly to)
    {
        var slas = await _db.SLAs
            .Where(s => s.SbuId == sbuId
                        && s.Status == "Signed"
                        && s.EffectiveFrom <= to
                        && (s.EffectiveTo == null || s.EffectiveTo >= from))
            .Include(s => s.SlaServices)
            .AsNoTracking()
            .ToListAsync();

        var svcIds = slas.SelectMany(s => s.SlaServices).Select(l => l.ServiceId).Distinct().ToList();
        var svcLookup = await _db.Services
            .Where(s => svcIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.Unit })
            .ToDictionaryAsync(s => s.Id, s => s);

        var buckets = new Dictionary<(int sid, string unit, decimal price), (string name, decimal qty)>();
        foreach (var sla in slas)
        {
            foreach (var row in sla.SlaServices)
            {
                svcLookup.TryGetValue(row.ServiceId, out var meta);
                var name = meta?.Name ?? $"Service #{row.ServiceId}";
                var unit = string.IsNullOrWhiteSpace(row.Unit) ? (meta?.Unit ?? "Unit") : row.Unit;
                var key = (row.ServiceId, unit, row.PriceAtSignature);
                if (buckets.TryGetValue(key, out var cur))
                    buckets[key] = (name, cur.qty + row.Quantity);
                else
                    buckets[key] = (name, row.Quantity);
            }
        }

        return buckets.Select(b => new InvoiceLine(b.Value.name, b.Key.unit, b.Value.qty, b.Key.price)).ToList();
    }
}
