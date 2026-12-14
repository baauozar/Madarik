using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>
/// The admin edits a coupon's expiry date, seat limit and assigned email. The code is not part of the command: orders
/// reference it, and the signer and the unique index decided it when it was created.
/// </summary>
public sealed record UpdateCouponCommand(
    Guid CouponId,
    DateOnly ExpiresOn,
    int MaxUses,
    string? AssignedEmail,
    byte[]? RowVersion) : ICommand<string>;

public sealed class UpdateCouponCommandValidator : AbstractValidator<UpdateCouponCommand>
{
    /// <summary>The longest validity the create form allows (3650 days).</summary>
    public const int MaxDaysAhead = 3650;

    public UpdateCouponCommandValidator(TimeProvider clock)
    {
        RuleFor(x => x.CouponId).Id();
        RuleFor(x => x.ExpiresOn)
            .Must(day =>
            {
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                return day >= today && day <= today.AddDays(MaxDaysAhead);
            })
            .WithText("Val_CouponExpiryRange", "Choose an expiry date from today up to ten years ahead.");
        RuleFor(x => x.MaxUses).InclusiveBetween(1, 100_000);
        RuleFor(x => x.AssignedEmail!)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(256)
            .StrictEmail()
            .When(x => !string.IsNullOrWhiteSpace(x.AssignedEmail));   // the same rule as sign-up and coupon creation
    }
}

public sealed class UpdateCouponCommandHandler(IAppDbContext dbContext, TimeProvider clock)
    : ICommandHandler<UpdateCouponCommand, string>
{
    /// <summary>Saves the edited coupon.</summary>
    /// <returns>The coupon's code, for the notice.</returns>
    public async ValueTask<string> Handle(UpdateCouponCommand request, CancellationToken ct)
    {
        // The soft-delete filter applies: a deleted coupon cannot be edited back into use.
        var coupon = await dbContext.Coupons.FirstOrDefaultAsync(c => c.Id == request.CouponId, ct)
            ?? throw new NotFoundException(nameof(CouponCode), request.CouponId);
        dbContext.ExpectRowVersion(coupon, request.RowVersion);

        // The form shows a date. An unchanged date keeps the stored time, so saving only the seats does not move the expiry;
        // a new date runs to the end of that day (UTC, the day the list shows).
        var expiresAtUtc = DateOnly.FromDateTime(coupon.ExpiresAtUtc) == request.ExpiresOn
            ? coupon.ExpiresAtUtc
            : request.ExpiresOn.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc);

        coupon.ChangeLimits(expiresAtUtc, request.MaxUses, request.AssignedEmail, clock.GetUtcNow().UtcDateTime);

        // One UPDATE that requires the RowVersion and the seat count read above (CouponCodeConfiguration): a checkout that
        // took a seat in between makes it fail with DbUpdateConcurrencyException, and the checkout's own UPDATE re-reads
        // MaxUses, so a seat is never sold past the limit whichever of the two saves first.
        await dbContext.SaveChangesAsync(ct);
        return coupon.Code;
    }
}
