using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record CouponAdminItemDto(
    Guid Id,
    string Code,
    int DiscountPercentage,
    int CurrentUsesCount,
    int MaxUses,
    DateTime ExpiresAtUtc,
    bool IsActive,
    string? AssignedEmail,
    byte[] RowVersion);

public sealed record GetAdminCouponsQuery(int Take = 200) : IQuery<IReadOnlyList<CouponAdminItemDto>>;

public sealed class GetAdminCouponsQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminCouponsQuery, IReadOnlyList<CouponAdminItemDto>>
{
    public async ValueTask<IReadOnlyList<CouponAdminItemDto>> Handle(GetAdminCouponsQuery request, CancellationToken ct)
    {
        return await dbContext.Coupons
            .AsNoTracking()
            .OrderByDescending(c => c.CreatedAtUtc)
            .Take(Math.Clamp(request.Take, 1, 1000))
            .Select(c => new CouponAdminItemDto(
                c.Id,
                c.Code,
                c.DiscountPercentage,
                c.UsedCount,
                c.MaxUses,
                c.ExpiresAtUtc,
                c.IsActive,
                c.AssignedEmail,
                c.RowVersion))
            .ToListAsync(ct);
    }
}

public sealed class GetAdminCouponsQueryValidator : AbstractValidator<GetAdminCouponsQuery>
{ public GetAdminCouponsQueryValidator() => RuleFor(x => x.Take).InclusiveBetween(1, 1000); }
