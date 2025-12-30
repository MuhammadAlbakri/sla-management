namespace SLAMgmt.API.Dtos;

public class SbuBoqListItemDto
{
    public int Id { get; set; }
    public int SbuId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string JsonDetails { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class SbuBoqCreateDto
{
    public int SbuId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string JsonDetails { get; set; } = "";
}

public class SbuBoqUpdateDto
{
    public int Id { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string JsonDetails { get; set; } = "";
}
