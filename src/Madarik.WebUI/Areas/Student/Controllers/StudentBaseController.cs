using Madarik.Domain.Constants;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Student.Controllers;

[Area("Student")]
[Authorize(Policy = AppPolicies.StudentOnly)]
public abstract class StudentBaseController : MadarikControllerBase
{
}
