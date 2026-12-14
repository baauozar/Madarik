using Madarik.Domain.Constants;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = AppPolicies.AdminOnly)]
    public abstract class AdminBaseController : MadarikControllerBase
    {
    }
}
