using System.Globalization;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Exceptions;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Areas.Admin.Controllers;

public sealed record AdminCouponsAndOutboxPageViewModel(
    IReadOnlyList<CouponAdminItemDto> Coupons,
    IReadOnlyList<OutboxAdminItemDto> OutboxMessages,
    GeneratedCouponCode NewCode);

public sealed class CouponsAndOutboxController(
    ISender sender,
    TimeProvider clock) : AdminBaseController
{
    [HttpGet("/admin/couponsandoutbox")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var coupons = await sender.Send(new GetAdminCouponsQuery(), ct);
        var outbox = await sender.Send(new GetAdminOutboxMonitorQuery(40), ct);
        // The create form arrives with a code and its token already filled, so it works without JavaScript
        // A failed suggestion must not take the coupon list and the outbox monitor down with it
        GeneratedCouponCode newCode;
        try
        {
            newCode = await sender.Send(new GenerateCouponCodeQuery(), ct);
        }
        catch (BusinessRuleException)
        {
            newCode = new GeneratedCouponCode("", "");
            Notify(Text("AdminCouponsAndOutboxIndex_GenerateCodeFailed"), ToastKind.Warning);
        }

        return View(new AdminCouponsAndOutboxPageViewModel(coupons, outbox, newCode));
    }

    // Called by the create form's "generate" button (fetch with the RequestVerificationToken header); nothing is saved
    [HttpPost("/admin/couponsandoutbox/generate-code")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateCode(CancellationToken ct)
    {
        var generated = await sender.Send(new GenerateCouponCodeQuery(), ct);
        return Json(new { code = generated.Code, token = generated.Token });
    }

    [HttpPost("/admin/couponsandoutbox/create-coupon")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCoupon(
        string code,
        string? codeToken,
        int discountPercentage,
        int maxUses,
        int validDays = 30,
        CancellationToken ct = default)
    {
        await sender.Send(new CreateCouponCommand(
            code,
            codeToken,
            discountPercentage,  // The 1..100 range is checked by CreateCouponCommandValidator and answered with a clear message (it used to be clamped silently: 150 became 100)
            maxUses,
            clock.GetUtcNow().UtcDateTime.AddDays(Math.Clamp(validDays, 1, 3650))), ct);

        Notify(Text("Ctl_AdminCouponsAndOutbox_PromoCouponCreated", code.ToUpperInvariant()));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/couponsandoutbox/toggle-coupon")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCoupon(Guid couponId, CancellationToken ct)
    {
        var code = await sender.Send(new ToggleCouponCommand(couponId), ct);
        Notify(code is null ? Text("Ctl_AdminCoupons_NotFound") : Text("Ctl_AdminCoupons_Toggled", code),
            code is null ? ToastKind.Warning : ToastKind.Success);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/couponsandoutbox/update-coupon")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCoupon(
        Guid couponId,
        string? expiresOn,
        int maxUses,
        string? assignedEmail,
        byte[]? rowVersion,
        CancellationToken ct)
    {
        // A date input always posts yyyy-MM-dd; it is read with the invariant culture (the Arabic page's culture must not
        // decide the calendar). Anything else becomes no date, which the validator refuses with its own message.
        var day = DateOnly.TryParseExact(expiresOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : default;

        var code = await sender.Send(new UpdateCouponCommand(couponId, day, maxUses, assignedEmail, rowVersion), ct);
        Notify(Text("Ctl_AdminCoupons_Edited", code));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/couponsandoutbox/delete-coupon")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCoupon(Guid couponId, CancellationToken ct)
    {
        await sender.Send(new DeleteCouponCommand(couponId), ct);

        Notify(Text("Ctl_AdminCoupons_Deleted"));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/couponsandoutbox/replay-deadletters")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplayDeadLetters(CancellationToken ct)
    {

        var replayedCount = await sender.Send(new ReplayOutboxDeadLettersCommand(), ct);

        Notify(Text("Ctl_AdminCouponsAndOutbox_ReQueuedOutboxMessagesForBackground", replayedCount));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/admin/couponsandoutbox/evict-cache")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EvictPlatformCache(CancellationToken ct)
    {
        await sender.Send(new EvictPlatformCacheCommand(), ct);

        Notify(Text("Ctl_AdminCouponsAndOutbox_PlatformCachesHybridCacheOutputCacheEvictedAnd"));

        return RedirectToAction(nameof(Index));
    }
}
