using Madarik.Application.Features.Student;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Student.Controllers;

/// <summary>A printable receipt for a demo order. The /student/invoices/... URL stays as it is so old links do not break.</summary>
public sealed class InvoicesController(ISender sender) : StudentBaseController
{
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data: never kept by a browser or proxy cache
    [HttpGet("/student/invoices/{orderId:guid}")]
    public async Task<IActionResult> Details(Guid orderId, CancellationToken ct)
    {
        // The order owner or the admin only (inside GetOrderReceiptQuery)
        var receipt = await sender.Send(new GetOrderReceiptQuery(orderId), ct);
        return receipt is null ? NotFound() : View(receipt);
    }
}
