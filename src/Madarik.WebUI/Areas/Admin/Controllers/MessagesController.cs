using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.Domain.Enums;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>
/// One inbox for visitors' and students' messages. A reply goes through the composer
/// (<see cref="MailController"/>) with To, subject and language fixed from the message; there is no mailto: link.
/// </summary>
[Area("Admin")]
[Route("admin/Messages/[action]/{id?}")]
public sealed class MessagesController(ISender sender) : AdminBaseController
{
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data
    [HttpGet("")]                    // /admin/messages/index
    [HttpGet("/admin/messages")]     // the address the docs and the sidebar name
    public async Task<IActionResult> Index(
        int page = 1, string? q = null, bool unread = false, ContactMessageStatus? status = null, CancellationToken ct = default)
    {
        ViewData["Search"] = q;
        ViewData["Unread"] = unread;
        ViewData["Status"] = status;
        return View(await sender.Send(new GetAdminMessagesPageQuery(Math.Max(1, page), q, unread, Status: status), ct));
    }

    /// <summary>The message, its order card (age, completion, policy warning) and the replies sent so far.</summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]   // personal data
    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
        => View(await sender.Send(new GetAdminMessageDetailsQuery(id), ct));

    [HttpPost]
    public async Task<IActionResult> MarkRead(Guid messageId, CancellationToken ct)
    {
        await sender.Send(new MarkContactMessageReadCommand(messageId), ct);
        Notify(Text("Ctl_AdminMessages_MarkedRead"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid messageId, CancellationToken ct)
    {
        await sender.Send(new DeleteContactMessageCommand(messageId), ct);
        Notify(Text("Ctl_AdminMessages_Deleted"));
        return RedirectToAction(nameof(Index));
    }

    /// <summary>A Closed message takes no reply; the sender writes a new message instead.</summary>
    [HttpPost]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(Guid messageId, byte[]? rowVersion, CancellationToken ct)
    {
        var closed = await sender.Send(new CloseContactMessageCommand(messageId, rowVersion), ct);
        Notify(Text(closed ? "Ctl_AdminMessages_Closed" : "Ctl_AdminMessages_AlreadyClosed"), closed ? ToastKind.Success : ToastKind.Warning);
        return RedirectToAction(nameof(Details), new { id = messageId });
    }

    /// <summary>
    /// "Refund" on the message page: the form carries the message id and its version only; the order is the one
    /// stored on the message, and the refund, the status and the audit link are saved together.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Refund(Guid messageId, byte[]? rowVersion, string? reason, CancellationToken ct)
    {
        var refunded = await sender.Send(new RefundOrderCommand(null, reason, IsRtl, messageId, rowVersion), ct);
        if (refunded)
            Notify(Text("Ctl_AdminAuditAndFinance_OrderRefundedAndEnrollmentRevokedAtomically"));
        else
            Notify(Text("Ctl_AdminAuditAndFinance_OrderNotFoundOrAlreadyRefunded"), ToastKind.Warning);
        return RedirectToAction(nameof(Details), new { id = messageId });
    }
}
