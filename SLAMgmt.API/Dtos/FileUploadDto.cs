using Microsoft.AspNetCore.Http;

namespace SLAMgmt.API.Dtos
{
    public class FileUploadDto
    {
        public int? SlaId { get; set; }
        public string? Category { get; set; }
        public string? Notes { get; set; }
        public IFormFile? File { get; set; }
    }
}
