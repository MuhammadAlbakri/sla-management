using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SLAMgmt.API.Dtos;
using SLAMgmt.API.Infrastructure.Security;   // ICurrentContext
using SLAMgmt.Infrastructure;
using System.Text;
using System.Text.Json;

namespace SLAMgmt.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BillingController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IPdfService _pdf;
    private readonly IFileStorage _files;
    private readonly ICurrentContext _ctx;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public BillingController(AppDbContext db, IPdfService pdf, IFileStorage files, ICurrentContext ctx)
    {
        _db = db;
        _pdf = pdf;
        _files = files;
        _ctx = ctx;
    }

    private int CurrentUserId() =>
        int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    private int EnsureCurrentSbuMatches(int sbuId)
    {
        var cur = _ctx.RequireSbuId();
        if (cur != sbuId) throw new ForbidResultException();
        return cur;
    }

    // ---------------------------------------------------------------------
    // PREVIEW (no DB writes)  — Viewer
    // ---------------------------------------------------------------------

    // GET: api/billing/{sbuId}/boq/preview?periodStart=2025-08-01&periodEnd=2025-08-31
    [Authorize(Policy = "Viewer")]
    [HttpGet("{sbuId:int}/boq/preview")]
    public async Task<IActionResult> PreviewBoq(int sbuId, [FromQuery] DateOnly periodStart, [FromQuery] DateOnly periodEnd)
    {
        try { EnsureCurrentSbuMatches(sbuId); } catch (ForbidResultException) { return Forbid(); }
        if (periodEnd < periodStart) return BadRequest("periodEnd must be >= periodStart.");

        var sla = await FindOverlappingSignedSla(sbuId, periodStart, periodEnd);
        if (sla is null) return NotFound("No signed SLA overlaps the specified period.");

        var items = await ProjectItemsFromSlaAsync(sla.Id);

        return Ok(new
        {
            sbuId,
            periodStart,
            periodEnd,
            total = items.Sum(i => i.Quantity * i.UnitPrice),
            items
        });
    }

    // GET: api/billing/{sbuId}/invoice/preview?periodStart=2025-08-01&periodEnd=2025-08-31&currency=SAR
    [Authorize(Policy = "Viewer")]
    [HttpGet("{sbuId:int}/invoice/preview")]
    public async Task<IActionResult> PreviewInvoice(int sbuId, [FromQuery] DateOnly periodStart, [FromQuery] DateOnly periodEnd, [FromQuery] string? currency = "SAR")
    {
        try { EnsureCurrentSbuMatches(sbuId); } catch (ForbidResultException) { return Forbid(); }
        if (periodEnd < periodStart) return BadRequest("periodEnd must be >= periodStart.");

        var sla = await FindOverlappingSignedSla(sbuId, periodStart, periodEnd);
        if (sla is null) return NotFound("No signed SLA overlaps the specified period.");

        var items = await ProjectItemsFromSlaAsync(sla.Id);
        var cur = string.IsNullOrWhiteSpace(currency) ? "SAR" : currency!.Trim().ToUpperInvariant();
        var amount = items.Sum(i => i.Quantity * i.UnitPrice);

        return Ok(new
        {
            sbuId,
            periodStart,
            periodEnd,
            currency = cur,
            amount = decimal.Round(amount, 2),
            items
        });
    }

    // ---------------------------------------------------------------------
    // BOQ  — AccountManager
    // ---------------------------------------------------------------------

    // POST: api/billing/{sbuId}/boq
    // Body: { "periodStart": "2025-08-01", "periodEnd":"2025-08-31" }
    [Authorize(Policy = "AccountManager")]
    [HttpPost("{sbuId:int}/boq")]
    public async Task<IActionResult> GenerateBoq(int sbuId, [FromBody] GenerateRequestDto req)
    {
        try { EnsureCurrentSbuMatches(sbuId); } catch (ForbidResultException) { return Forbid(); }

        var start = req.PeriodStart;
        var end = req.PeriodEnd;
        if (end < start) return BadRequest("PeriodEnd must be >= PeriodStart.");

        // Prevent duplicates for the same SBU/period
        var exists = await _db.SbuBoq.AnyAsync(b => b.SbuId == sbuId && b.PeriodStart == start && b.PeriodEnd == end);
        if (exists) return Conflict(new { error = "BOQ already exists for this SBU and period." });

        var sla = await FindOverlappingSignedSla(sbuId, start, end);
        if (sla is null) return NotFound("No signed SLA overlaps the specified period.");

        var items = await ProjectItemsFromSlaAsync(sla.Id);

        var snapshot = new BoqSnapshotDto
        {
            SbuId = sbuId,
            PeriodStart = start,
            PeriodEnd = end,
            Items = items
        };

        var row = new SLAMgmt.Domain.SbuBoq
        {
            SbuId = sbuId,
            PeriodStart = start,
            PeriodEnd = end,
            JsonDetails = JsonSerializer.Serialize(snapshot, _json),
            CreatedAt = DateTime.UtcNow
        };

        _db.SbuBoq.Add(row);
        await _db.SaveChangesAsync();

        // Generate PDF
        var sbuName = await _db.SBUs.Where(s => s.Id == sbuId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync() ?? $"SBU #{sbuId}";

        var pdfStream = await _pdf.GenerateBoqAsync(
            sbuName,
            start,
            end,
            items.Select(i => new InvoiceLine(i.ServiceName, i.Unit, i.Quantity, i.UnitPrice))
        );

        var fileName = $"BOQ_{sbuId}_{start:yyyyMMdd}_{end:yyyyMMdd}.pdf";
        var fileRecord = await _files.RegisterAsync(sla.Id, fileName, "application/pdf", pdfStream, CurrentUserId());

        // Update the row with file ID
        row.FileId = fileRecord.Id;

        // Update the row with PDF path
        
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetBoq), new { id = row.Id }, new { row.Id, snapshot.Total, fileId = fileRecord.Id });
    }

    // GET: api/billing/boq/{id}
    [Authorize(Policy = "Viewer")]
    [HttpGet("boq/{id:int}")]
    public async Task<IActionResult> GetBoq(int id)
    {
        var row = await _db.SbuBoq.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        // SBU scope
        var cur = _ctx.RequireSbuId();
        if (row.SbuId != cur) return Forbid();

        return Ok(new
        {
            row.Id,
            row.SbuId,
            row.PeriodStart,
            row.PeriodEnd,
            row.CreatedAt,
            Details = JsonSerializer.Deserialize<BoqSnapshotDto>(row.JsonDetails, _json)
        });
    }

    // GET: api/billing/boq/{id}/download
    [Authorize(Policy = "Viewer")]
    [HttpGet("boq/{id:int}/download")]
    public async Task<IActionResult> DownloadBoq(int id)
    {
        var row = await _db.SbuBoq.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();

        // SBU scope check
        var cur = _ctx.RequireSbuId();
        if (row.SbuId != cur) return Forbid();

        if (!row.FileId.HasValue)
            return NotFound("PDF not generated for this BOQ.");

        var (stream, _, _) = await _files.OpenAsync(row.FileId.Value);

        if (stream == null) return NotFound("PDF file not found.");

        var fileName = $"BOQ_{row.SbuId}_{row.PeriodStart:yyyyMMdd}_{row.PeriodEnd:yyyyMMdd}.pdf";
        return File(stream, "application/pdf", fileName);
    }


    // ---------------------------------------------------------------------
    // INVOICE — AccountManager for create; Viewer for reads
    // ---------------------------------------------------------------------

    // POST: api/billing/{sbuId}/invoice
    // Body: { "periodStart": "2025-08-01", "periodEnd":"2025-08-31", "currency":"SAR" }
    [Authorize(Policy = "AccountManager")]
    [HttpPost("{sbuId:int}/invoice")]
    public async Task<IActionResult> GenerateInvoice(int sbuId, [FromBody] GenerateRequestDto req)
    {
        try { EnsureCurrentSbuMatches(sbuId); } catch (ForbidResultException) { return Forbid(); }

        var start = req.PeriodStart;
        var end = req.PeriodEnd;
        if (end < start) return BadRequest("PeriodEnd must be >= PeriodStart.");

        // Prevent duplicates
        var invExists = await _db.Invoices.AnyAsync(i => i.SbuId == sbuId && i.PeriodStart == start && i.PeriodEnd == end);
        if (invExists) return Conflict(new { error = "Invoice already exists for this SBU and period." });

        var sla = await FindOverlappingSignedSla(sbuId, start, end);
        if (sla is null) return NotFound("No signed SLA overlaps the specified period.");

        var items = await ProjectItemsFromSlaAsync(sla.Id);

        var invoiceSnap = new InvoiceSnapshotDto
        {
            SbuId = sbuId,
            PeriodStart = start,
            PeriodEnd = end,
            Currency = string.IsNullOrWhiteSpace(req.Currency) ? "SAR" : req.Currency!.Trim().ToUpperInvariant(),
            Items = items
        };

        var inv = new SLAMgmt.Domain.Invoice
        {
            SbuId = sbuId,
            PeriodStart = start,
            PeriodEnd = end,
            Amount = decimal.Round(invoiceSnap.Amount, 2),
            Currency = invoiceSnap.Currency,
            JsonDetails = JsonSerializer.Serialize(invoiceSnap, _json),
            PdfFileId = null,
            CreatedAt = DateTime.UtcNow
        };

        _db.Invoices.Add(inv);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetInvoice), new { id = inv.Id }, new { inv.Id, inv.Amount, inv.Currency });
    }

    // GET: api/billing/invoices/{id}
    [Authorize(Policy = "Viewer")]
    [HttpGet("invoices/{id:int}")]
    public async Task<IActionResult> GetInvoice(int id)
    {
        var row = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        // SBU scope
        var cur = _ctx.RequireSbuId();
        if (row.SbuId != cur) return Forbid();

        return Ok(new
        {
            row.Id,
            row.SbuId,
            row.Amount,
            row.Currency,
            row.PeriodStart,
            row.PeriodEnd,
            row.PdfFileId,
            row.CreatedAt,
            Details = JsonSerializer.Deserialize<InvoiceSnapshotDto>(row.JsonDetails, _json)
        });
    }

    // GET: api/billing/invoices?sbuId=1
    [Authorize(Policy = "Viewer")]
    [HttpGet("invoices")]
    public async Task<IActionResult> ListInvoices([FromQuery] int? sbuId = null)
    {
        var cur = _ctx.RequireSbuId();
        if (sbuId.HasValue && sbuId.Value != cur) return Forbid();

        var rows = await _db.Invoices.AsNoTracking()
            .Where(x => x.SbuId == cur)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

        return Ok(rows);
    }

    // GET: api/billing/boq?sbuId=1
    [Authorize(Policy = "Viewer")]
    [HttpGet("boq")]
    public async Task<IActionResult> ListBoq([FromQuery] int? sbuId = null)
    {
        var cur = _ctx.RequireSbuId();
        if (sbuId.HasValue && sbuId.Value != cur) return Forbid();

        var rows = await _db.SbuBoq.AsNoTracking()
            .Where(x => x.SbuId == cur)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

        return Ok(rows);
    }

    // ---------------------------------------------------------------------
    // PDF generation & open
    // ---------------------------------------------------------------------

    // POST: api/billing/invoices/{id}/pdf  — AccountManager
    [Authorize(Policy = "AccountManager")]
    [HttpPost("invoices/{id:int}/pdf")]
    public async Task<IActionResult> GenerateInvoicePdf(int id)
    {
        var inv = await _db.Invoices.FirstOrDefaultAsync(x => x.Id == id);
        if (inv is null) return NotFound("Invoice not found.");
        if (inv.SbuId != _ctx.RequireSbuId()) return Forbid();

        var sbu = await _db.SBUs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == inv.SbuId);
        var sbuName = sbu?.Name ?? $"SBU #{inv.SbuId}";

        var snapshot = JsonSerializer.Deserialize<InvoiceSnapshotDto>(inv.JsonDetails, _json);
        if (snapshot is null) return BadRequest("Invalid invoice snapshot JSON.");

        var lines = snapshot.Items.Select(i =>
            new SLAMgmt.Infrastructure.InvoiceLine(i.ServiceName, i.Unit, i.Quantity, i.UnitPrice));

        await using var pdfStream = await _pdf.GenerateInvoiceAsync(
            sbuName,
            snapshot.PeriodStart,
            snapshot.PeriodEnd,
            snapshot.Currency,
            lines,
            inv.Id
        );

        var rec = await _files.RegisterAsync(
            slaId: null,
            fileName: $"Invoice-{inv.Id}.pdf",
            contentType: "application/pdf",
            content: pdfStream,
            by: CurrentUserId()
        );

        inv.PdfFileId = rec.Id;
        await _db.SaveChangesAsync();

        return Ok(new { inv.Id, inv.PdfFileId });
    }

    // GET: api/billing/invoices/{id}/pdf  — Viewer
    [Authorize(Policy = "Viewer")]
    [HttpGet("invoices/{id:int}/pdf")]
    public async Task<IActionResult> OpenInvoicePdf(int id)
    {
        var inv = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (inv is null) return NotFound("Invoice not found.");
        if (inv.SbuId != _ctx.RequireSbuId()) return Forbid();
        if (inv.PdfFileId is null) return NotFound("Invoice has no attached PDF. Use POST /api/billing/invoices/{id}/pdf first.");

        return Redirect($"/api/files/{inv.PdfFileId.Value}/inline");
    }

    // POST: api/billing/boq/{id}/pdf  — AccountManager
    [Authorize(Policy = "AccountManager")]
    [HttpPost("boq/{id:int}/pdf")]
    public async Task<IActionResult> GenerateBoqPdf(int id)
    {
        var row = await _db.SbuBoq.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound("BOQ snapshot not found.");
        if (row.SbuId != _ctx.RequireSbuId()) return Forbid();

        var sbu = await _db.SBUs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == row.SbuId);
        var sbuName = sbu?.Name ?? $"SBU #{row.SbuId}";

        var snap = JsonSerializer.Deserialize<BoqSnapshotDto>(row.JsonDetails, _json);
        if (snap is null) return BadRequest("Invalid BOQ snapshot JSON.");

        var lines = snap.Items.Select(i =>
            new SLAMgmt.Infrastructure.InvoiceLine(i.ServiceName, i.Unit, i.Quantity, i.UnitPrice));

        await using var pdfStream = await _pdf.GenerateBoqAsync(
            sbuName,
            snap.PeriodStart,
            snap.PeriodEnd,
            lines
        );

        var rec = await _files.RegisterAsync(
            slaId: null,
            fileName: $"BOQ-{row.Id}.pdf",
            contentType: "application/pdf",
            content: pdfStream,
            by: CurrentUserId()
        );

        return Ok(new { boqId = row.Id, fileId = rec.Id, inlineUrl = $"/api/files/{rec.Id}/inline" });
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    // Pick the latest Signed SLA that overlaps the given window
    private Task<SLAMgmt.Domain.Sla?> FindOverlappingSignedSla(int sbuId, DateOnly start, DateOnly end)
    {
        return _db.SLAs.AsNoTracking()
            .Where(s => s.SbuId == sbuId
                        && s.Status == "Signed"
                        && s.EffectiveFrom <= end
                        && (s.EffectiveTo == null || s.EffectiveTo >= start))
            .OrderByDescending(s => s.MajorVersion)
            .ThenByDescending(s => s.MinorVersion)
            .FirstOrDefaultAsync();
    }

    // Project SLA services (snapshot: Quantity, Unit, PriceAtSignature) + service names
    private Task<List<BoqItemDto>> ProjectItemsFromSlaAsync(int slaId)
    {
        return (from ss in _db.SlaServices.AsNoTracking().Where(x => x.SlaId == slaId)
                join s in _db.Services.AsNoTracking() on ss.ServiceId equals s.Id
                select new BoqItemDto
                {
                    ServiceId = ss.ServiceId,
                    ServiceName = s.Name,
                    Unit = ss.Unit,
                    Quantity = ss.Quantity,
                    UnitPrice = ss.PriceAtSignature
                }).ToListAsync();
    }

    // (Kept for future use if you want HTML -> PDF flow)
    private static string BuildInvoiceHtml(string sbuName, InvoiceSnapshotDto snapshot, int invoiceId)
    {
        var sb = new StringBuilder();
        sb.Append("""
<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>Invoice</title>
<style>
  body { font-family: Arial, Helvetica, sans-serif; font-size: 12px; color: #222; }
  .header { display:flex; justify-content: space-between; align-items: center; margin-bottom: 20px; }
  .title { font-size: 20px; font-weight: 700; }
  table { width: 100%; border-collapse: collapse; margin-top: 10px; }
  th, td { border: 1px solid #ccc; padding: 6px 8px; text-align: left; }
  th { background: #f4f4f4; }
  .right { text-align: right; }
  .totals { margin-top: 12px; width: 100%; }
  .muted { color: #666; font-size: 11px; }
</style>
</head>
<body>
""");
        sb.Append($@"
<div class=""header"">
  <div class=""title"">Invoice #{invoiceId}</div>
  <div>
    <div><strong>SBU:</strong> {System.Net.WebUtility.HtmlEncode(sbuName)}</div>
    <div><strong>Period:</strong> {snapshot.PeriodStart:yyyy-MM-dd} → {snapshot.PeriodEnd:yyyy-MM-dd}</div>
    <div><strong>Currency:</strong> {snapshot.Currency}</div>
  </div>
</div>
<table>
  <thead>
    <tr>
      <th style=""width:48px"">ID</th>
      <th>Service</th>
      <th style=""width:120px"">Unit</th>
      <th class=""right"" style=""width:100px"">Qty</th>
      <th class=""right"" style=""width:120px"">Unit Price</th>
      <th class=""right"" style=""width:120px"">Line Total</th>
    </tr>
  </thead>
  <tbody>");
        foreach (var it in snapshot.Items)
        {
            sb.Append($@"
    <tr>
      <td>{it.ServiceId}</td>
      <td>{System.Net.WebUtility.HtmlEncode(it.ServiceName)}</td>
      <td>{System.Net.WebUtility.HtmlEncode(it.Unit)}</td>
      <td class=""right"">{it.Quantity:#,0.####}</td>
      <td class=""right"">{it.UnitPrice:#,0.00}</td>
      <td class=""right"">{(it.Quantity * it.UnitPrice):#,0.00}</td>
    </tr>");
        }
        sb.Append($@"
  </tbody>
</table>
<table class=""totals"">
  <tr>
    <td class=""right""><strong>Total:</strong> {snapshot.Amount:#,0.00} {snapshot.Currency}</td>
  </tr>
</table>
<p class=""muted"">Generated by SLAMgmt — amounts are calculated from the SLA service snapshot (PriceAtSignature × Quantity).</p>
</body>
</html>");
        return sb.ToString();
    }

    // Used to throw inside helper and map to 403 quickly
    private sealed class ForbidResultException : Exception { }
}
