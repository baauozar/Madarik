using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Areas.Admin.Controllers;

/// <summary>
/// The official email composer: compose, preview (renders the email and issues the send tokens),
/// send (or a test to the admin's own address) and the sent list. One path for a standalone email and for the reply to a
/// contact message. Thin: the handlers check the admin again, the tokens, the limits and the recipient.
/// </summary>
public sealed partial class MailController(ISender sender) : AdminBaseController
{
    private const string ComposeView = "Compose";
    private const string PreviewView = "Preview";

    /// <summary>A new email, or the reply to <paramref name="messageId"/> with To, subject and language fixed from the message.</summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/admin/mail/compose")]
    public async Task<IActionResult> Compose(Guid? messageId, CancellationToken ct)
    {
        var draft = new MailDraftViewModel();
        if (messageId is { } id)
        {
            var message = await sender.Send(new GetAdminMessageDetailsQuery(id), ct);
            if (!message.CanReply)
            {
                Notify(Text("Ctl_AdminMail_MessageClosed"), ToastKind.Warning);
                return RedirectToMessage(id);
            }

            draft.ContactMessageId = id;
            draft.RowVersion = message.RowVersion;
            draft.ReplyTo = message;
            // A visitor writing in English gets the reply left to right; a student's language is the account's, which the server sets.
            if (!message.IsFromStudent && !ArabicLetter().IsMatch(message.Subject + message.Message))
                draft.Direction = MailDirection.LeftToRight;
        }

        return View(ComposeView, draft);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpPost("/admin/mail/preview")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Preview(MailDraftViewModel model, CancellationToken ct)
    {
        try
        {
            return View(PreviewView, await PreviewOfAsync(model, needsConfirmation: false, ct));
        }
        catch (Exception refused) when (refused is ValidationException or BusinessRuleException)
        {
            return await RefuseAsync(model, refused, ct);
        }
    }

    [HttpPost("/admin/mail/send")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(MailDraftViewModel model, CancellationToken ct)
    {
        SendOfficialEmailResult result;
        try
        {
            result = await sender.Send(model.ToSendCommand(), ct);
        }
        catch (Exception refused) when (refused is ValidationException or BusinessRuleException)
        {
            return await RefuseAsync(model, refused, ct);
        }

        switch (result.Outcome)
        {
            case SendOfficialEmailOutcome.Queued when model.IsTest:
                // A test leaves the real send to do: the preview again, with fresh tokens.
                Notify(Text("Ctl_AdminMail_TestQueued"));
                return await PreviewAgainAsync(model, needsConfirmation: false, ct);
            case SendOfficialEmailOutcome.Queued:
                Notify(Text("Ctl_AdminMail_Queued"));
                return AfterSend(model);
            case SendOfficialEmailOutcome.AlreadyQueued:
                Notify(Text("Ctl_AdminMail_AlreadyQueued"), ToastKind.Warning);
                return AfterSend(model);
            case SendOfficialEmailOutcome.ConfirmationRequired:
                return await PreviewAgainAsync(model, needsConfirmation: true, ct);
            case SendOfficialEmailOutcome.HourlyLimitReached:
            case SendOfficialEmailOutcome.DailyLimitReached:
                Notify(LimitText(result), ToastKind.Warning);
                RespondTooManyRequests(result.RetryAfter);
                return await ComposeAgainAsync(model, ct);
            case SendOfficialEmailOutcome.RecipientBlocked:
                Notify(Text("Ctl_AdminMail_RecipientBlocked"), ToastKind.Error);
                return await ComposeAgainAsync(model, ct);
            case SendOfficialEmailOutcome.MessageChanged when model.ContactMessageId is { } staleId:
                // Another admin answered or closed the message after this page was opened: show its current state.
                Notify(Text("Notice_ConcurrentEdit"), ToastKind.Warning);
                return RedirectToMessage(staleId);
            default:
                // PreviewInvalid: missing, tampered, expired, another admin's or a changed draft.
                Notify(Text("Ctl_AdminMail_PreviewAgain"), ToastKind.Warning);
                return await ComposeAgainAsync(model, ct);
        }
    }

    /// <summary>"Back to edit" on the preview: the draft goes back to the compose form exactly as it was typed.</summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpPost("/admin/mail/edit")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(MailDraftViewModel model, CancellationToken ct) => ComposeAgainAsync(model, ct);

    /// <summary>Real sends only, newest first, filter by status; no body.</summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/admin/mail/sent")]
    public async Task<IActionResult> Sent(int page = 1, OfficialEmailStatus? status = null, CancellationToken ct = default)
    {
        ViewData["Status"] = status;
        return View(await sender.Send(new GetSentEmailsPageQuery(Math.Max(1, page), status), ct));
    }

    private async Task<MailPreviewViewModel> PreviewOfAsync(MailDraftViewModel model, bool needsConfirmation, CancellationToken ct)
    {
        var preview = await sender.Send(model.ToPreviewQuery(), ct);
        model.SendToken = null;
        model.IsTest = false;
        model.ConfirmedUnknownRecipient = false;
        return new MailPreviewViewModel { Draft = model, Preview = preview, NeedsConfirmation = needsConfirmation };
    }

    private async Task<IActionResult> PreviewAgainAsync(MailDraftViewModel model, bool needsConfirmation, CancellationToken ct)
    {
        try
        {
            return View(PreviewView, await PreviewOfAsync(model, needsConfirmation, ct));
        }
        catch (Exception refused) when (refused is ValidationException or BusinessRuleException)
        {
            return await RefuseAsync(model, refused, ct);
        }
    }

    /// <summary>
    /// A refused draft goes back to the compose form: field errors under their fields (400), and a rule (a closed message,
    /// a deleted account, an address that cannot receive mail, another send holding the lock) as a notice.
    /// </summary>
    private async Task<IActionResult> RefuseAsync(MailDraftViewModel model, Exception refused, CancellationToken ct)
    {
        if (refused is ValidationException invalid)
            KeepRefusedForm(invalid);
        else if (refused is BusinessRuleException rule)
            Notify(IsRtl ? rule.MessageAr : rule.MessageEn, ToastKind.Error);
        return await ComposeAgainAsync(model, ct);
    }

    /// <summary>The compose form with what was typed (and, for a reply, the message above it).</summary>
    private async Task<IActionResult> ComposeAgainAsync(MailDraftViewModel model, CancellationToken ct)
    {
        model.SendToken = null;
        model.IsTest = false;
        model.ConfirmedUnknownRecipient = false;
        if (model.ContactMessageId is { } id)
            model.ReplyTo = await sender.Send(new GetAdminMessageDetailsQuery(id), ct);
        return View(ComposeView, model);
    }

    /// <summary>
    /// The limit notice with its number and the time to try again (UX 7b.15). The numbers are the constants the handler enforces,
    /// so the text cannot drift; the time is the clock time at which the oldest send leaves the window.
    /// </summary>
    public static string LimitText(IStringLocalizer<SharedResource> localizer, SendOfficialEmailResult result, DateTime nowUtc)
    {
        var hourly = result.Outcome == SendOfficialEmailOutcome.HourlyLimitReached;
        var retryAt = nowUtc + (result.RetryAfter ?? TimeSpan.Zero);
        return localizer[hourly ? "Ctl_AdminMail_HourlyLimit" : "Ctl_AdminMail_DailyLimit",
            (hourly ? SendOfficialEmailCommandHandler.PerAdminPerHour : SendOfficialEmailCommandHandler.SitePerDay).ToString(CultureInfo.InvariantCulture),
            retryAt.ToString("HH:mm", CultureInfo.CurrentUICulture)].Value;
    }

    private string LimitText(SendOfficialEmailResult result)
        => LimitText(HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>(), result, UtcNow);

    [GeneratedRegex(@"\p{IsArabic}")]
    private static partial Regex ArabicLetter();

    private IActionResult AfterSend(MailDraftViewModel model)
        => model.ContactMessageId is { } id ? RedirectToMessage(id) : RedirectToAction(nameof(Sent));

    private IActionResult RedirectToMessage(Guid id) => RedirectToAction("Details", "Messages", new { area = "Admin", id });
}
