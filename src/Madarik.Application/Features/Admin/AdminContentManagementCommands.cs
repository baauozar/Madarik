// Simple admin commands (delete/activate/edit): unified validation (FluentValidation) and testable without a controller.
using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

// ═══════════════════════ Contact messages ═══════════════════════

public sealed record DeleteContactMessageCommand(Guid MessageId) : ICommand<bool>;

public sealed class DeleteContactMessageCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<DeleteContactMessageCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteContactMessageCommand request, CancellationToken ct)
    {
        // The controller's policy is not the only check: anyone but an admin is told the message does not exist.
        AdminInbox.RequireAdmin(currentUser, request.MessageId);
        var msg = await dbContext.ContactMessages.FirstOrDefaultAsync(m => m.Id == request.MessageId, ct);
        if (msg is null)
            return false;

        msg.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════════════════ Coupons ═══════════════════════

public sealed record ToggleCouponCommand(Guid CouponId) : ICommand<string?>;

public sealed class ToggleCouponCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<ToggleCouponCommand, string?>
{
    /// <returns>The coupon code, or null if not found.</returns>
    public async ValueTask<string?> Handle(ToggleCouponCommand request, CancellationToken ct)
    {
        var coupon = await dbContext.Coupons.FirstOrDefaultAsync(c => c.Id == request.CouponId, ct);
        if (coupon is null)
            return null;

        coupon.ToggleActive();
        await dbContext.SaveChangesAsync(ct);
        return coupon.Code;
    }
}

public sealed record DeleteCouponCommand(Guid CouponId) : ICommand<bool>;

public sealed class DeleteCouponCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<DeleteCouponCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteCouponCommand request, CancellationToken ct)
    {
        var coupon = await dbContext.Coupons.FirstOrDefaultAsync(c => c.Id == request.CouponId, ct);
        if (coupon is null)
            return false;

        coupon.Deactivate();
        coupon.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>Reschedules failed Outbox messages; returns the number of messages.</summary>
public sealed record ReplayOutboxDeadLettersCommand : ICommand<int>;

public sealed class ReplayOutboxDeadLettersCommandHandler(IAppDbContext dbContext, IActivityLogger activityLogger)
    : ICommandHandler<ReplayOutboxDeadLettersCommand, int>
{
    public async ValueTask<int> Handle(ReplayOutboxDeadLettersCommand request, CancellationToken ct)
    {
        var count = await dbContext.OutboxMessages
            .Where(o => o.IsDeadLetter || (o.ProcessedOnUtc == null && o.RetryCount > 0))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(o => o.IsDeadLetter, false)
                .SetProperty(o => o.RetryCount, 0)
                .SetProperty(o => o.Error, (string?)null), ct);

        await activityLogger.LogAsync("ReplayOutboxDeadLetters", nameof(OutboxMessage), "Batch",
            $"Re-queued {count} failed/dead-letter outbox messages", ct);
        return count;
    }
}

// ═══════════════════════ Categories ═══════════════════════

public sealed record UpdateCategoryCommand(Guid CategoryId, string NameEn, string NameAr, string Slug, byte[]? RowVersion)
    : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateCategoryCommandValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryCommandValidator()
    {
        RuleFor(x => x.CategoryId).NotEqual(Guid.Empty);
        RuleFor(x => x.NameEn).NotEmpty().MaximumLength(120);
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Slug).CategorySlug();
    }
}

public sealed class UpdateCategoryCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<UpdateCategoryCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateCategoryCommand request, CancellationToken ct)
    {
        var category = await dbContext.Categories.FirstOrDefaultAsync(c => c.Id == request.CategoryId, ct)
            ?? throw new NotFoundException(nameof(Category), request.CategoryId);
        dbContext.ExpectRowVersion(category, request.RowVersion);

        var slug = Category.NormalizeSlug(request.Slug);

        // A duplicate used to hit the unique index in the database and give a 500 error
        if (await dbContext.Categories.AnyAsync(c => c.Id != request.CategoryId && c.Slug == slug, ct))
            throw new BusinessRuleException($"The slug '{slug}' is already used by another category.",
                $"المعرّف في الرابط «{slug}» مستخدم في تصنيف آخر.");

        category.UpdateDetails(request.NameEn.Trim(), request.NameAr.Trim(), slug, category.ParentCategoryId);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════════════════ Blog comments ═══════════════════════

public sealed record ModerateBlogCommentCommand(Guid CommentId, bool Approve) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class ModerateBlogCommentCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<ModerateBlogCommentCommand, bool>
{
    public async ValueTask<bool> Handle(ModerateBlogCommentCommand request, CancellationToken ct)
    {
        var comment = await dbContext.BlogComments.FirstOrDefaultAsync(c => c.Id == request.CommentId, ct);
        if (comment is null)
            return false;

        if (request.Approve)
        {
            comment.Approve();
        }
        else
        {
            comment.MarkDeleted();
        }

        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class DeleteContactMessageCommandValidator : AbstractValidator<DeleteContactMessageCommand>
{ public DeleteContactMessageCommandValidator() => RuleFor(x => x.MessageId).Id(); }

public sealed class DeleteCouponCommandValidator : AbstractValidator<DeleteCouponCommand>
{ public DeleteCouponCommandValidator() => RuleFor(x => x.CouponId).Id(); }

public sealed class ToggleCouponCommandValidator : AbstractValidator<ToggleCouponCommand>
{ public ToggleCouponCommandValidator() => RuleFor(x => x.CouponId).Id(); }

public sealed class ModerateBlogCommentCommandValidator : AbstractValidator<ModerateBlogCommentCommand>
{ public ModerateBlogCommentCommandValidator() => RuleFor(x => x.CommentId).Id(); }
