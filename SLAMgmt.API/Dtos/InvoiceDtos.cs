namespace SLAMgmt.API.Dtos;

public class InvoiceListItemDto
{
    public int Id { get; set; }
    public int SbuId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "SAR";
    public string JsonDetails { get; set; } = "";
    public int? PdfFileId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class InvoiceCreateDto
{
    public int SbuId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "SAR";
    public string JsonDetails { get; set; } = "";
    public int? PdfFileId { get; set; }
}

public class InvoiceUpdateDto
{
    public int Id { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "SAR";
    public string JsonDetails { get; set; } = "";
    public int? PdfFileId { get; set; }
}
