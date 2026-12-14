using System.ComponentModel.DataAnnotations;

namespace Madarik.Application.Common.Options;

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    [Required]
    [RegularExpression("^Demo$", ErrorMessage = "Only 'Demo' mode is supported in this configuration.")]
    public string Mode { get; init; } = "Demo";
}
