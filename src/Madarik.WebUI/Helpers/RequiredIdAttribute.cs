using System.ComponentModel.DataAnnotations;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// [Required] for an id: a missing Guid binds to Guid.Empty, which plain [Required] accepts (it only refuses null), so the
/// form passed ModelState and failed later in the command with the typed text lost. A RequiredAttribute, so the message
/// is the site's Val_Required in the page language.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class RequiredIdAttribute : RequiredAttribute
{
    public override bool IsValid(object? value) => base.IsValid(value) && (value is not Guid id || id != Guid.Empty);
}
