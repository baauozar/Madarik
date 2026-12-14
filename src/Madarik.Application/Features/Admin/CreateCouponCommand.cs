using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

// CodeToken comes from GenerateCouponCodeQuery: only a code the site generated for this admin is accepted
public sealed record CreateCouponCommand(
    string Code,
    string? CodeToken,
    int DiscountPercentage,
    int MaxUses,
    DateTime ExpiresAtUtc,
    string? AssignedEmail = null) : ICommand<Guid>;

public sealed class CreateCouponCommandValidator : AbstractValidator<CreateCouponCommand>
{
    public CreateCouponCommandValidator(TimeProvider clock, ICouponCodeSigner signer, ICurrentUser currentUser)
    {
        RuleFor(x => x.Code)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().MinimumLength(3).MaximumLength(64).Matches("^[A-Za-z0-9_-]+$")
            .Must((command, code) => signer.IsValid(code, command.CodeToken, currentUser.UserId))
            .WithText("Val_CouponCodeNotGenerated",
                "This code was not made by the site for you, or it is too old. Reload the page or generate a new code, then save again.");
        RuleFor(x => x.DiscountPercentage).InclusiveBetween(1, 100);
        RuleFor(x => x.MaxUses).InclusiveBetween(1, 100_000);
        RuleFor(x => x.ExpiresAtUtc).GreaterThan(_ => clock.GetUtcNow().UtcDateTime);
        RuleFor(x => x.AssignedEmail!).StrictEmail().When(x => !string.IsNullOrWhiteSpace(x.AssignedEmail));   // the same rule as sign-up
    }
}

public sealed class CreateCouponCommandHandler(IAppDbContext dbContext, IActivityLogger activityLogger)
    : ICommandHandler<CreateCouponCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCouponCommand request, CancellationToken ct)
    {
        var normalized = request.Code.Trim().ToUpperInvariant();

        // IgnoreQueryFilters: the unique index on Code also covers soft-deleted coupons
        var exists = await dbContext.Coupons
            .IgnoreQueryFilters()
            .AnyAsync(c => c.Code == normalized, ct);

        if (exists)
            throw DuplicateCode(normalized);

        var coupon = new CouponCode(
            normalized,
            request.DiscountPercentage,
            request.ExpiresAtUtc,
            request.AssignedEmail,
            request.MaxUses);

        await dbContext.Coupons.AddAsync(coupon, ct);

        // The user and IP are captured automatically inside IActivityLogger
        await activityLogger.StageAsync(
            "CreateCoupon",
            nameof(CouponCode),
            coupon.Id.ToString(),
            $"Created coupon {normalized} ({request.DiscountPercentage}% x {request.MaxUses}) expiring {request.ExpiresAtUtc:yyyy-MM-dd}",
            ct);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
        {
            // Two posts of the same signed code at once both passed the check above; the unique index on Code keeps one
            // and the other gets the same notice as a code that already exists. Any other failure is thrown as it is.
            if (await dbContext.Coupons.IgnoreQueryFilters().AsNoTracking().AnyAsync(c => c.Code == normalized, ct))
                throw DuplicateCode(normalized);
            throw;
        }

        return coupon.Id;
    }

    private static BusinessRuleException DuplicateCode(string code) => new(
        $"Coupon code '{code}' already exists.",
        $"كود الخصم ({code}) موجود مسبقاً.");
}
