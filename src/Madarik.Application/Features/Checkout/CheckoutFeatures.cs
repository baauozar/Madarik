using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Diagnostics;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Checkout;

public static class CheckoutCouponMessages
{
    public const string InvalidEn = "The entered promo code is invalid or cannot be applied.";
    public const string InvalidAr = "كود الخصم المدخل غير صالح أو لا يمكن تطبيقه.";
}

public sealed record CheckoutPreviewDto(
    Guid CourseId,
    string CourseSlug,
    string CourseTitleEn,
    string CourseTitleAr,
    string InstructorNameEn,
    string InstructorNameAr,
    string ThumbnailUrl,
    decimal OriginalPrice,
    decimal FinalPrice,
    int DiscountPercentage,
    string? AppliedCouponCode,
    bool CouponAttempted,
    bool IsCouponValid,
    // What the student typed as it is (trimmed): a rejected code stays in the field so they can see and fix the mistake.
    string? AttemptedCouponCode = null)
{
    /// <summary>The Arabic course address (/courses/{SlugAr}); empty = the English slug serves both.</summary>
    public string? CourseSlugAr { get; init; }
}

public sealed record GetCheckoutPreviewQuery(
    Guid CourseId,
    string? CouponCode,
    string? UserEmail) : IQuery<CheckoutPreviewDto>;

public sealed class GetCheckoutPreviewQueryHandler(IAppDbContext dbContext, TimeProvider clock, ICurrentUser currentUser)
    : IQueryHandler<GetCheckoutPreviewQuery, CheckoutPreviewDto>
{
    public async ValueTask<CheckoutPreviewDto> Handle(GetCheckoutPreviewQuery request, CancellationToken ct)
    {
        // 1.3 Return 404 unless Course.Status == Published
        var course = await dbContext.Courses
            .AsNoTracking()
            .Include(c => c.InstructorProfile)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId && c.Status == CourseStatus.Published, ct);

        // The course's own instructor has no checkout page for it (the payment would be refused anyway).
        if (course is null ||
            (!currentUser.IsAdmin && CourseOwnership.IsOwnedBy(course, currentUser.UserId)))
            throw new NotFoundException(nameof(Course), request.CourseId);

        decimal finalPrice = course.Price;
        int discountPct = 0;
        string? appliedCode = null;
        bool couponAttempted = !string.IsNullOrWhiteSpace(request.CouponCode);
        bool isCouponValid = false;

        if (!string.IsNullOrWhiteSpace(request.CouponCode))
        {
            var normalized = request.CouponCode.Trim().ToUpperInvariant();
            var coupon = await dbContext.Coupons
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Code == normalized, ct);

            if (coupon is not null && coupon.CanBeRedeemedBy(request.UserEmail, clock.GetUtcNow().UtcDateTime))
            {
                discountPct = coupon.DiscountPercentage;
                finalPrice = coupon.ApplyDiscount(course.Price);
                appliedCode = coupon.Code;
                isCouponValid = true;
            }
        }

        return new CheckoutPreviewDto(
            course.Id,
            course.Slug,
            course.TitleEn,
            course.TitleAr,
            course.InstructorProfile?.FullNameEn ?? "Instructor",
            course.InstructorProfile?.FullNameAr ?? "المدرّس",
            course.ThumbnailUrl,
            course.Price,
            finalPrice,
            discountPct,
            appliedCode,
            couponAttempted,
            isCouponValid,
            couponAttempted ? request.CouponCode!.Trim() : null)
        { CourseSlugAr = course.SlugAr };
    }
}

// 1.2 No cardHolderName, cardNumber, cvv, cvc, pan, or last4 parameters
public sealed record ProcessCourseCheckoutCommand(
    string StudentUserId,
    string StudentEmail,
    Guid CourseId,
    string? CouponCode) : ICommand<Guid>, IInvalidatesPublicCache
{
    /// <summary>The course page's direct "enroll" for a free course: refused unless the course costs nothing.</summary>
    public bool FreeOnly { get; init; }
}

public sealed class ProcessCourseCheckoutCommandValidator : AbstractValidator<ProcessCourseCheckoutCommand>
{
    public ProcessCourseCheckoutCommandValidator()
    {
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.StudentEmail).NotEmpty();
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.CouponCode!).MaximumLength(64);
    }
}

// The student's name at enrollment (then the certificate and the public verification page) is read from the name registered on their account, not from the request:
// the part of the email before @ used to be passed, so it showed to the public on the certificate.
public sealed class ProcessCourseCheckoutCommandHandler(
    IAppDbContext dbContext, IUserDirectory userDirectory, TimeProvider clock, IRequestThrottle throttle, ICurrentUser currentUser)
    : ICommandHandler<ProcessCourseCheckoutCommand, Guid>
{
    /// <summary>Long enough for one checkout transaction; released as soon as it ends.</summary>
    private static readonly TimeSpan CheckoutLock = TimeSpan.FromSeconds(30);

    public static string LockKey(string studentUserId, Guid courseId) => $"checkout:{studentUserId}:{courseId:N}";

    /// <summary>
    /// Saving a course for later ends with enrolling in it: the saved row goes in the same save as the
    /// enrollment.
    /// </summary>
    private async Task ClearSavedAsync(string studentUserId, Guid courseId, CancellationToken ct)
        => dbContext.SavedCourses.RemoveRange(await dbContext.SavedCourses
            .Where(s => s.StudentUserId == studentUserId && s.CourseId == courseId)
            .ToListAsync(ct));

    private async Task<Enrollment> NewEnrollmentAsync(string studentUserId, Guid courseId, CancellationToken ct)
    {
        var (fullNameEn, fullNameAr) = await userDirectory.GetDisplayNamesAsync(studentUserId, ct);
        return new Enrollment(studentUserId, courseId, fullNameEn ?? string.Empty, fullNameAr ?? string.Empty);
    }

    public async ValueTask<Guid> Handle(ProcessCourseCheckoutCommand request, CancellationToken ct)
    {
        // 1.3 Checkout returns 404 unless Course.Status == Published
        var course = await dbContext.Courses
            .FirstOrDefaultAsync(c => c.Id == request.CourseId && c.Status == CourseStatus.Published, ct);

        // An approved instructor keeps the Student role: enrolling in their own course would inflate its student count and
        // open its review form to them. Reported as "not found", like a course the user cannot reach.
        if (course is null || await dbContext.IsOwnCourseAsync(currentUser, request.StudentUserId, request.CourseId, ct))
            throw new NotFoundException(nameof(Course), request.CourseId);

        // The price went above 0 after the page loaded, or the form was posted for a paid course: nothing is created, and
        // the web layer sends the student to this course's checkout page (ValidationExceptionFilter).
        if (request.FreeOnly && course.Price > 0m)
            throw new PaymentRequiredException(course.Id, course.Price);

        // A read-then-write path: a double click (the submit-once guard loads after first paint) must not run two checkouts
        // side by side. The unique enrollment index stays the last line; this lock keeps the second post from reaching it.
        var lockKey = LockKey(request.StudentUserId, course.Id);
        var held = await throttle.TryLockAsync(lockKey, CheckoutLock, ct);
        if (!held.Acquired)
            throw new BusinessRuleException(
                "Your enrollment is already being processed. Open your dashboard in a moment.",
                "التحاقك قيد المعالجة. افتح لوحتك بعد لحظة.");
        try
        {
            return await CheckoutAsync(request, course, ct);
        }
        finally
        {
            await throttle.ReleaseAsync(lockKey, held.Holder, CancellationToken.None);
        }
    }

    private async Task<Guid> CheckoutAsync(ProcessCourseCheckoutCommand request, Course course, CancellationToken ct)
    {
        // 1.3 If student is already enrolled, return existing enrollment BEFORE touching or burning any coupon
        var existingEnrollment = await dbContext.Enrollments
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.StudentUserId == request.StudentUserId && e.CourseId == course.Id, ct);

        if (existingEnrollment is not null)
            return existingEnrollment.Id;

        // 1.3 Check if a Paid order already exists for (StudentUserId, CourseId)
        var existingPaidOrder = await dbContext.Orders
            .AsNoTracking()
            .FirstOrDefaultAsync(
                o => o.StudentUserId == request.StudentUserId &&
                     o.CourseId == course.Id &&
                     o.Status == OrderStatus.Paid,
                ct);

        if (existingPaidOrder is not null)
        {
            return await EnsureEnrollmentCreatedAsync(request, course, ct);
        }

        var normalizedCode = string.IsNullOrWhiteSpace(request.CouponCode)
            ? null
            : request.CouponCode.Trim().ToUpperInvariant();

        CouponCode? couponSnapshot = null;
        if (normalizedCode is not null)
        {
            couponSnapshot = await dbContext.Coupons
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Code == normalizedCode, ct);

            if (couponSnapshot is null || !couponSnapshot.CanBeRedeemedBy(request.StudentEmail, clock.GetUtcNow().UtcDateTime))
                throw new BusinessRuleException(CheckoutCouponMessages.InvalidEn, CheckoutCouponMessages.InvalidAr);
        }

        // All the steps (reserve the coupon + order + enrollment + student counter) are inside one transaction
        // so the coupon is not burned or the counter increased if saving fails.
        var strategy = dbContext.Database.CreateExecutionStrategy();

        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                // ExecuteAsync re-runs the lambda after a transient failure: whatever the failed attempt left in the change
                // tracker (the order, the enrolment, anything a helper loaded) is dropped, not inserted a second time.
                dbContext.ResetTracking();

                await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);

                decimal amountToCharge = course.Price;

                if (couponSnapshot is not null)
                {
                    var nowUtc = clock.GetUtcNow().UtcDateTime;
                    var email = request.StudentEmail.Trim();

                    // Atomic reservation of the coupon seat: decided only by the number of rows affected
                    int rowsAffected = await dbContext.Coupons
                        .Where(c => c.Id == couponSnapshot.Id &&
                                    c.UsedCount < c.MaxUses &&
                                    c.IsActive &&
                                    c.ExpiresAtUtc > nowUtc &&
                                    (c.AssignedEmail == null || c.AssignedEmail == email))
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(c => c.UsedCount, c => c.UsedCount + 1)
                            .SetProperty(c => c.IsActive, c => c.UsedCount + 1 < c.MaxUses), ct);

                    if (rowsAffected == 0)
                        throw new BusinessRuleException(CheckoutCouponMessages.InvalidEn, CheckoutCouponMessages.InvalidAr);

                    amountToCharge = couponSnapshot.ApplyDiscount(course.Price);
                }

                // Order.PaymentReference always starts with "DEMO-"
                var order = new Order(
                    request.StudentUserId,
                    course.Id,
                    amountToCharge,
                    request.StudentEmail,
                    couponSnapshot?.Code);

                var paymentRef = $"DEMO-{Guid.CreateVersion7():N}"[..17].ToUpperInvariant();
                order.MarkAsPaid(paymentRef, clock.GetUtcNow().UtcDateTime);

                await dbContext.Orders.AddAsync(order, ct);

                var enrollment = await NewEnrollmentAsync(request.StudentUserId, course.Id, ct);
                await dbContext.Enrollments.AddAsync(enrollment, ct);
                await ClearSavedAsync(request.StudentUserId, course.Id, ct);

                await dbContext.SaveChangesAsync(ct);

                await dbContext.Courses
                    .Where(c => c.Id == course.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.EnrolledStudentsCount, c => c.EnrolledStudentsCount + 1), ct);

                await transaction.CommitAsync(ct);
                MadarikDiagnostics.EnrollmentsCreated.Add(1);
                return enrollment.Id;
            });
        }
        catch (DbUpdateException)
        {
            // A second concurrent request hit the unique index -> we quietly return the existing enrollment
            var concurrentEnrollment = await dbContext.Enrollments
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.StudentUserId == request.StudentUserId && e.CourseId == course.Id, ct);

            if (concurrentEnrollment is not null)
                return concurrentEnrollment.Id;

            throw;
        }
    }

    private async Task<Guid> EnsureEnrollmentCreatedAsync(
        ProcessCourseCheckoutCommand request,
        Course course,
        CancellationToken ct)
    {
        var existing = await dbContext.Enrollments
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.StudentUserId == request.StudentUserId && e.CourseId == course.Id, ct);

        if (existing is not null)
            return existing.Id;

        var enrollment = await NewEnrollmentAsync(request.StudentUserId, course.Id, ct);
        await dbContext.Enrollments.AddAsync(enrollment, ct);
        await ClearSavedAsync(request.StudentUserId, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);

        // This path (paid order exists, enrollment missing) never counted the student.
        await dbContext.Courses
            .Where(c => c.Id == course.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.EnrolledStudentsCount, c => c.EnrolledStudentsCount + 1), ct);
        return enrollment.Id;
    }
}

/// <summary>If the current user is enrolled in the course, returns the Slug so they go straight to the classroom, otherwise null.</summary>
public sealed record GetExistingEnrollmentSlugQuery(Guid CourseId) : IQuery<string?>;

public sealed class GetExistingEnrollmentSlugQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetExistingEnrollmentSlugQuery, string?>
{
    public async ValueTask<string?> Handle(GetExistingEnrollmentSlugQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        return await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.StudentUserId == userId && e.CourseId == request.CourseId && e.Course != null)
            .Select(e => e.Course!.Slug)
            .FirstOrDefaultAsync(ct);
    }
}

public sealed class GetCheckoutPreviewQueryValidator : AbstractValidator<GetCheckoutPreviewQuery>
{
    public GetCheckoutPreviewQueryValidator()
    {
        RuleFor(x => x.CourseId).Id();
        RuleFor(x => x.CouponCode!).MaximumLength(64);
    }
}

public sealed class GetExistingEnrollmentSlugQueryValidator : AbstractValidator<GetExistingEnrollmentSlugQuery>
{ public GetExistingEnrollmentSlugQueryValidator() => RuleFor(x => x.CourseId).Id(); }
