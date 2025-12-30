namespace SLAMgmt.API.Dtos;

public class BoqItemDto
{
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal => Quantity * UnitPrice;
}

public class BoqSnapshotDto
{
    public int SbuId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public List<BoqItemDto> Items { get; set; } = new();
    public decimal Total => Items.Sum(i => i.LineTotal);
}

public class InvoiceSnapshotDto
{
    public int SbuId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string Currency { get; set; } = "SAR";
    public List<BoqItemDto> Items { get; set; } = new();
    public decimal Amount => Items.Sum(i => i.LineTotal);
}

/// <summary>
/// Used when calling /api/billing/{sbuId}/boq or /invoice
/// </summary>
public class GenerateRequestDto
{
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string Currency { get; set; } = "SAR"; // only relevant for invoices
}
