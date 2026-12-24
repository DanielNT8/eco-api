using System.ComponentModel.DataAnnotations;

namespace EcoBO.Options;

public sealed class PayOSOptions
{
    public const string SectionName = "PayOSOptions";

    [Required(AllowEmptyStrings = false)]
    public string ClientId { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string ApiKey { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string ChecksumKey { get; set; } = string.Empty;

    public string? PartnerCode { get; set; }

    [Required(AllowEmptyStrings = false)]
    [Url]
    public string ReturnUrl { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [Url]
    public string CancelUrl { get; set; } = string.Empty;
}
