using System.ComponentModel.DataAnnotations;

namespace EcoBO.Options;

public sealed class JwtOptions
{
    public const string SectionName = "JwtOptions";

    [Required(AllowEmptyStrings = false)]
    [MinLength(32)]
    public string Key { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Issuer { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Audience { get; set; } = string.Empty;

    [Range(0, int.MaxValue)]
    public int AccessTokenExpirationMinutes { get; set; }

    [Range(0, int.MaxValue)]
    public int RefreshTokenExpirationDays { get; set; }
}
