namespace SLAMgmt.API.Dtos
{
    // ===== CLAUSES (IsActive maps to IsStandard) =====
    public class ClauseCreateDto
    {
        public string Category { get; set; } = "";
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public bool IsActive { get; set; } = true; // -> Clause.IsStandard
    }
    public class ClauseUpdateDto : ClauseCreateDto { public int Id { get; set; } }
    public class ClauseResponseDto : ClauseUpdateDto { }

    // ===== KPI TYPES =====
    public class KpiTypeCreateDto
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Unit { get; set; } = "";
        public decimal? DefaultTarget { get; set; }
    }
    public class KpiTypeUpdateDto : KpiTypeCreateDto { public int Id { get; set; } }
    public class KpiTypeResponseDto : KpiTypeUpdateDto { }

    // ===== TEMPLATES (JsonDefinition + CreatedBy/At) =====
    public class TemplateCreateDto
    {
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string JsonDefinition { get; set; } = "";
    }
    public class TemplateUpdateDto : TemplateCreateDto { public int Id { get; set; } }
    public class TemplateResponseDto : TemplateUpdateDto
    {
        public int CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
