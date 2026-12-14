using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>A suggested code and the token that proves the site made it for this admin (posted back with the create form).</summary>
public sealed record GeneratedCouponCode(string Code, string Token);

// Reads only: the code is a suggestion and nothing is stored until CreateCouponCommand runs
public sealed record GenerateCouponCodeQuery : IQuery<GeneratedCouponCode>;

public sealed class GenerateCouponCodeQueryHandler(IAppDbContext dbContext, ICouponCodeSigner signer, ICurrentUser currentUser)
    : IQueryHandler<GenerateCouponCodeQuery, GeneratedCouponCode>
{
    private const int MaxAttempts = 5;

    public async ValueTask<GeneratedCouponCode> Handle(GenerateCouponCodeQuery request, CancellationToken ct)
    {
        // Fail closed: a token is always bound to a signed-in admin
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("A coupon code is generated only for a signed-in user.");

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var code = CouponCodeGenerator.Generate();

            // IgnoreQueryFilters: the unique index on Code also covers soft-deleted coupons
            var taken = await dbContext.Coupons.IgnoreQueryFilters().AnyAsync(c => c.Code == code, ct);
            if (!taken)
            {
                return new GeneratedCouponCode(code, signer.Sign(code, userId));
            }
        }

        throw new BusinessRuleException(
            "Could not generate a free coupon code. Try again.",
            "تعذّر إنشاء كود خصم غير مستخدم. حاول مرة أخرى.");
    }
}
