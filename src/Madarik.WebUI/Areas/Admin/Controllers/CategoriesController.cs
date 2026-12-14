using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Categories.Commands.CreateCategory;
using Madarik.Application.Features.Categories.Commands.DeleteCategory;
using Madarik.Application.Features.Dashboards.Queries.GetAdminDashboard;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

[Area("Admin")]
[Route("admin/Categories/[action]/{id?}")]
public sealed class CategoriesController(ISender sender) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await sender.Send(new GetAdminCategoriesQuery(), ct));

    [HttpPost]
    public async Task<IActionResult> Create(
        string nameEn,
        string nameAr,
        string slug,
        Guid? parentCategoryId,
        CancellationToken ct)
    {
        await sender.Send(new CreateCategoryCommand(nameEn, nameAr, slug, parentCategoryId), ct);
        Notify(Text("Ctl_AdminCategories_Created"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid categoryId, CancellationToken ct)
    {
        await sender.Send(new DeleteCategoryCommand(categoryId), ct);
        Notify(Text("Ctl_AdminCategories_Deleted"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Update(Guid categoryId, string nameEn, string nameAr, string slug, byte[]? rowVersion, CancellationToken ct)
    {
        await sender.Send(new UpdateCategoryCommand(categoryId, nameEn ?? "", nameAr ?? "", slug ?? "", rowVersion), ct);
        Notify(Text("Ctl_AdminCategories_Updated"));
        return RedirectToAction(nameof(Index));
    }
}
