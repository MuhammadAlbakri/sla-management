namespace SLAMgmt.API.Dtos; // or SLAMgmt.API.Common if you prefer

public sealed class SlaQuery
{
    public string? Search { get; set; }
    public int? SbuId { get; set; }
    public string? Status { get; set; }
    public DateOnly? EffectiveFrom { get; set; }  
    public DateOnly? EffectiveTo { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}
