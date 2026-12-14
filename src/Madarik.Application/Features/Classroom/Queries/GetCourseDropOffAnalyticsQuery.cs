using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Queries;

public sealed record GetCourseDropOffAnalyticsQuery(Guid CourseId)
    : IQuery<IReadOnlyList<LectureDropOffAnalyticsItemDto>>;

public sealed class GetCourseDropOffAnalyticsQueryHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    ICurrentUser currentUser)
    : IQueryHandler<GetCourseDropOffAnalyticsQuery, IReadOnlyList<LectureDropOffAnalyticsItemDto>>
{
    public async ValueTask<IReadOnlyList<LectureDropOffAnalyticsItemDto>> Handle(
        GetCourseDropOffAnalyticsQuery request,
        CancellationToken ct)
    {
        // Analytics of another instructor's course = NotFound (the same ownership rule as the other instructor commands; the admin is allowed).
        await classroomAccess.EnsureCourseInstructorAsync(currentUser.UserId ?? string.Empty, request.CourseId, ct);

        int totalEnrolled = await dbContext.Enrollments
            .AsNoTracking()
            .CountAsync(e => e.CourseId == request.CourseId, ct);

        var lectures = await dbContext.CourseLectures
            .AsNoTracking()
            .Include(l => l.CourseSection)
            .Where(l => l.CourseSection != null && l.CourseSection.CourseId == request.CourseId)
            .OrderBy(l => l.CourseSection!.DisplayOrder)
            .ThenBy(l => l.DisplayOrder)
            .ToListAsync(ct);

        var completionCounts = await dbContext.LectureCompletions
            .AsNoTracking()
            .Where(lc => lc.Enrollment != null && lc.Enrollment.CourseId == request.CourseId)
            .GroupBy(lc => lc.CourseLectureId)
            .Select(g => new { LectureId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.LectureId, x => x.Count, ct);

        var result = new List<LectureDropOffAnalyticsItemDto>(lectures.Count);
        foreach (var lec in lectures)
        {
            int completed = completionCounts.GetValueOrDefault(lec.Id, 0);
            double ratio = totalEnrolled > 0 ? (double)completed / totalEnrolled : 0.0;
            int rate = (int)Math.Round(ratio * 100.0);

            result.Add(new LectureDropOffAnalyticsItemDto(
                lec.Id,
                lec.CourseSection?.TitleEn ?? "",
                lec.CourseSection?.TitleAr ?? "",
                lec.TitleEn,
                lec.TitleAr,
                completed,
                totalEnrolled,
                Math.Clamp(rate, 0, 100)));
        }

        return result;
    }
}

/// <summary>
/// Null: the whole platform (admin). Any other value: that instructor's orders only; a blank id matches none.
/// The totals always cover every paid order; <paramref name="RowLimit"/> only limits the rows listed
/// (the page shows the latest 100, the CSV export takes them all up to <see cref="ExportRowLimit"/>).
/// </summary>
public sealed record GetFinancialLedgerQuery(string? InstructorUserId = null, int RowLimit = GetFinancialLedgerQuery.PageRowLimit)
    : IQuery<FinancialLedgerSummaryDto>
{
    public const int PageRowLimit = 100;
    public const int ExportRowLimit = 50_000;
}

public sealed class GetFinancialLedgerQueryHandler(IAppDbContext dbContext, TimeProvider clock)
    : IQueryHandler<GetFinancialLedgerQuery, FinancialLedgerSummaryDto>
{
    private const decimal PlatformFeeRate = 0.20m;

    public async ValueTask<FinancialLedgerSummaryDto> Handle(GetFinancialLedgerQuery request, CancellationToken ct)
    {
        var query = dbContext.Orders
            .AsNoTracking()
            .Include(o => o.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .Where(o => o.Status == OrderStatus.Paid);

        if (request.InstructorUserId is not null)
        {
            // An instructor whose id came through blank must see nothing, never the whole platform's orders.
            if (string.IsNullOrWhiteSpace(request.InstructorUserId))
                return new FinancialLedgerSummaryDto(0, 0, 0, 0, []);

            query = query.Where(o =>
                o.Course != null &&
                o.Course.InstructorProfile != null &&
                o.Course.InstructorProfile.ApplicationUserId == request.InstructorUserId);
        }

        // Totals over every paid order (they were summed from the 100 listed rows). The fee is rounded per order,
        // as on each row, so the totals equal the sum of a full export.
        var amounts = await query.Select(o => o.Amount).ToListAsync(ct);
        var feeTotal = amounts.Sum(a => Math.Round(decimal.Multiply(a, PlatformFeeRate), 2));
        var grossTotal = amounts.Sum();

        var orders = await query
            .OrderByDescending(o => o.PaidAtUtc).ThenByDescending(o => o.Id)
            .Take(Math.Clamp(request.RowLimit, 1, GetFinancialLedgerQuery.ExportRowLimit))
            .ToListAsync(ct);

        // Refund policy figures (admin refund page): one query for the progress of these orders' enrollments.
        var studentIds = orders.Select(o => o.StudentUserId).Distinct().ToList();
        var courseIds = orders.Select(o => o.CourseId).Distinct().ToList();
        var progress = (await dbContext.Enrollments
                .AsNoTracking()
                .Where(e => studentIds.Contains(e.StudentUserId) && courseIds.Contains(e.CourseId))
                .Select(e => new { e.StudentUserId, e.CourseId, e.ProgressPercentage })
                .ToListAsync(ct))
            .GroupBy(e => (e.StudentUserId, e.CourseId))
            .ToDictionary(g => g.Key, g => g.Max(e => e.ProgressPercentage));
        var nowUtc = clock.GetUtcNow().UtcDateTime;

        var items = orders.Select(o =>
        {
            var ageDays = RefundPolicy.OrderAgeDays(o.PaidAtUtc ?? o.CreatedAtUtc, nowUtc);
            var completion = progress.GetValueOrDefault((o.StudentUserId, o.CourseId));
            decimal gross = o.Amount;
            decimal fee = Math.Round(decimal.Multiply(gross, PlatformFeeRate), 2);
            decimal net = decimal.Subtract(gross, fee);
            return new OrderLedgerItemDto(
                o.Id,
                o.Course?.TitleEn ?? "Course",
                o.Course?.TitleAr ?? "دورة",
                o.Course?.InstructorProfile?.FullNameEn ?? "Instructor",
                o.Course?.InstructorProfile?.FullNameAr ?? "مدرّس",
                gross,
                fee,
                net,
                o.PaymentReference ?? "DEMO-DIRECT",
                o.PaidAtUtc ?? o.CreatedAtUtc)
            {
                OrderAgeDays = ageDays,
                CompletionPercent = completion,
                IsOutsidePolicy = RefundPolicy.IsOutsidePolicy(ageDays, completion)
            };
        }).ToList();

        return new FinancialLedgerSummaryDto(
            GrossRevenue: grossTotal,
            PlatformFeeTotal: feeTotal,
            InstructorNetPayoutTotal: grossTotal - feeTotal,
            TotalPaidOrdersCount: amounts.Count,
            RecentOrders: items);
    }
}

public sealed class GetCourseDropOffAnalyticsQueryValidator : AbstractValidator<GetCourseDropOffAnalyticsQuery>
{ public GetCourseDropOffAnalyticsQueryValidator() => RuleFor(x => x.CourseId).Id(); }

public sealed class GetFinancialLedgerQueryValidator : AbstractValidator<GetFinancialLedgerQuery>
{
    public GetFinancialLedgerQueryValidator()
    {
        RuleFor(x => x.InstructorUserId!).MaximumLength(450);
        RuleFor(x => x.RowLimit).InclusiveBetween(1, GetFinancialLedgerQuery.ExportRowLimit);
    }
}
