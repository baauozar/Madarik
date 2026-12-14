using Madarik.Application.Features.Messages;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Student.Controllers;

/// <summary>
/// The student's own messages to the staff and the replies. The "team replied" notice links to a
/// thread here. Every query is scoped to the signed-in account; another student's thread is not found.
/// </summary>
public sealed class MessagesController(ISender sender) : StudentBaseController
{
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal messages: never kept by a cache
    [HttpGet("/student/messages")]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
        => View(await sender.Send(new GetMyMessagesQuery(Math.Max(1, page)), ct));

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/student/messages/{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
        => View(await sender.Send(new GetMyMessageThreadQuery(id), ct));
}
