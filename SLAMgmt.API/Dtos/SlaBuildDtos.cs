namespace SLAMgmt.API.Dtos
{
    // Create a draft SLA
    public class CreateSlaDto
    {
        public int SbuId { get; set; }
        public string? Title { get; set; }
    }

    // Services
    public class AddSlaServiceDto
    {
        public int ServiceId { get; set; }
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = "Unit";
    }

    public class UpdateSlaServiceDto
    {
        public int Id { get; set; }               // SlaService.Id
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = "Unit";
    }

    // Clauses
    public class AddSlaClauseDto
    {
        public int ClauseId { get; set; }
        public string? TitleOverride { get; set; }
        public string? BodyOverride { get; set; }
    }

    // KPIs
    public class AddSlaKpiDto
    {
        public int KpiTypeId { get; set; }
        public decimal Target { get; set; }
        public string? MeasurementWindow { get; set; }
        public string? PenaltyText { get; set; }
    }

    public class UpdateSlaKpiDto
    {
        public int Id { get; set; }               // SlaKpi.Id
        public decimal Target { get; set; }
        public string? MeasurementWindow { get; set; }
        public string? PenaltyText { get; set; }
    }

    // Signing
    public class SignSlaDto
    {
        public DateOnly? EffectiveFrom { get; set; }
        public DateOnly? EffectiveTo { get; set; }
    }
}
