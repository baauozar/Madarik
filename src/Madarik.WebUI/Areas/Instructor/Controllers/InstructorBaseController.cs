using Madarik.Domain.Constants;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Instructor.Controllers;

[Area("Instructor")]
[Authorize(Policy = AppPolicies.InstructorOnly)]
public abstract class InstructorBaseController : MadarikControllerBase
{
}
