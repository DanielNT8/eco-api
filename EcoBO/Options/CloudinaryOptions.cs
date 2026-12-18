using System.ComponentModel.DataAnnotations;

namespace EcoBO.Options;

public sealed class CloudinaryOptions
{
    public const string SectionName = "CloudinaryOptions";

    [Required(AllowEmptyStrings = false)]
    public string CloudName { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string ApiKey { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string ApiSecret { get; set; } = string.Empty;
}
