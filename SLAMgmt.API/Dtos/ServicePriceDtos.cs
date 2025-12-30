namespace SLAMgmt.API.Dtos
{
    public class ServicePriceResponseDto
    {
        public int Id { get; set; }
        public int ServiceId { get; set; }
        public decimal Price { get; set; }
        public string Currency { get; set; } = "SAR";
        public DateOnly EffectiveFrom { get; set; }
        public DateOnly? EffectiveTo { get; set; }
    }

    public class ServicePriceCreateDto
    {
        public int ServiceId { get; set; }
        public decimal Price { get; set; }
        public string Currency { get; set; } = "SAR";
        public DateOnly EffectiveFrom { get; set; }
        public DateOnly? EffectiveTo { get; set; }
    }

    public class ServicePriceUpdateDto
    {
        public int Id { get; set; }
        public int ServiceId { get; set; }
        public decimal Price { get; set; }
        public string Currency { get; set; } = "SAR";
        public DateOnly EffectiveFrom { get; set; }
        public DateOnly? EffectiveTo { get; set; }
    }
}

