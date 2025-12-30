namespace SLAMgmt.API.Dtos;

// CREATE
public sealed class SlaCreateDto
{
    public int SbuId { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "Draft"; // Draft | Active | Expired
    public int MajorVersion { get; set; } = 1;
    public int MinorVersion { get; set; } = 0;
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
}

// UPDATE
public sealed class SlaUpdateDto
{
    public int Id { get; set; }
    public int? SbuId { get; set; }
    public string? Title { get; set; }
    public string? Status { get; set; }          // Draft | Active | Expired
    public int? MajorVersion { get; set; }
    public int? MinorVersion { get; set; }
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
}

// LIST / GRID
public sealed class SlaListDto
{
    public int Id { get; set; }
    public int SbuId { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "";
    public int MajorVersion { get; set; }
    public int MinorVersion { get; set; }
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }

    // convenience for UI
    public string Version { get; set; } = "";     // e.g. "1.0"

    // file info
    public bool HasPdf { get; set; }
    public int? LatestFileId { get; set; }
}

// VERSION CONTROL
public sealed record CreateSlaVersionDto(bool IsMajorVersion);

