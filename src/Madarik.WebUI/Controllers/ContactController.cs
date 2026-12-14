using Madarik.Application.Features.LeadsAndContact.Commands.CreateContactMessage;
using Madarik.Application.Features.Messages;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Models.Contact;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous]
[AddsSignedInContactOrders]
public sealed class ContactController(ISender sender) : MadarikControllerBase
{
    /// <summary>The signed-in sender's message list, where a sent message shows as New (UX 7b.12).</summary>
    public const string StudentMessagesPath = "/student/messages";

    // One canonical address: /contact. The old URLs redirect permanently so links and the sitemap never disagree.
    [HttpGet("/contact")]
    [ShowsHumanCheck]
    public IActionResult Index() => View(new ContactFormViewModel());

    [HttpGet("/contact-us")]
    [HttpGet("/Contact/Index")]
    public IActionResult LegacyIndex() => RedirectPermanent("/contact");

    [HttpPost("/contact")]
    [HttpPost("/contact-us/send")] // legacy form action kept so an open page can still submit
    [RequireHumanCheck(HumanCheckActions.Contact, nameof(Index))]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendMessage(ContactFormViewModel model, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(model.WebsiteHoneypot))
        {
            Notify(Text("Ctl_SiteContact_YourMessageHasBeenReceived"));
            return RedirectToAction(nameof(Index));
        }

        if (IsSignedIn)
            return await SendAsSignedInAsync(model, ct);

        // A refused message is shown again with what was typed and an error under each field (it used to redirect to
        // an empty form). The command's validator is the backstop: ValidationExceptionFilter re-renders Index the same way.
        if (!ModelState.IsValid)
        {
            Notify(Text("Ctl_SiteContact_PleaseFillInAllRequiredFields"), ToastKind.Error);
            return View(nameof(Index), model);
        }

        await sender.Send(new CreateContactMessageCommand(
            model.FullName.Trim(),
            (model.Phone ?? string.Empty).Trim(),
            model.Email.Trim(),
            model.Subject.Trim(),
            model.Message.Trim()), ct);

        return Redirect("/thank-you");
    }

    /// <summary>
    /// A signed-in sender: the name, email and phone come from the account, so those visitor fields are
    /// not asked for; the order, the 2000 limit, the daily limit and the open-per-order rule are the command's.
    /// </summary>
    private async Task<IActionResult> SendAsSignedInAsync(ContactFormViewModel model, CancellationToken ct)
    {
        ModelState.Remove(nameof(ContactFormViewModel.FullName));
        ModelState.Remove(nameof(ContactFormViewModel.Email));
        ModelState.Remove(nameof(ContactFormViewModel.Phone));
        if (!ModelState.IsValid)
        {
            Notify(Text("Ctl_SiteContact_PleaseFillInAllRequiredFields"), ToastKind.Error);
            return View(nameof(Index), model);
        }

        var result = await sender.Send(new CreateStudentMessageCommand(
            model.Topic, model.OrderId, model.Subject.Trim(), model.Message.Trim(), IsRtl), ct);

        if (result.Outcome == CreateStudentMessageOutcome.DailyLimitReached)
        {
            Notify(Text("Ctl_SiteContact_DailyMessageLimit", CreateStudentMessageCommandHandler.PerDay, (int)CreateStudentMessageCommandHandler.Window.TotalHours), ToastKind.Warning);
            RespondTooManyRequests(result.RetryAfter);
            return View(nameof(Index), model);
        }

        Notify(Text("Ctl_SiteContact_StudentMessageSent"));
        return Redirect(StudentMessagesPath);
    }

    private bool IsSignedIn => User.Identity?.IsAuthenticated == true;
}
