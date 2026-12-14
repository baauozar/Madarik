using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.Admin;

// 1. Managing blog posts (Create & Delete Blog Post)
public sealed record CreateBlogPostCommand(
    string TitleEn,
    string TitleAr,
    string ExcerptEn,
    string ExcerptAr,
    string ContentHtmlEn,
    string ContentHtmlAr,
    string CoverImageUrl,
    Guid CategoryId,
    string AuthorName,
    string AuthorNameAr = "") : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateBlogPostCommandHandler(IAppDbContext dbContext, IHtmlSanitizerService htmlSanitizer)
    : ICommandHandler<CreateBlogPostCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateBlogPostCommand request, CancellationToken ct)
    {
        var slug = BilingualSlugGenerator.GenerateSlug(request.TitleEn.AsSpan());
        // The unique index excludes soft-deleted rows; a duplicate link used to fail the save with a 500 error.
        if (await dbContext.BlogPosts.AnyAsync(b => b.Slug == slug, ct))
            throw new BusinessRuleException(
                "Another article already has this title's link. Change the English title.",
                "يوجد مقال آخر بنفس رابط هذا العنوان. غيّر العنوان الإنجليزي.");

        var post = new BlogPost(
            request.TitleEn, request.TitleAr, slug,
            request.ExcerptEn, request.ExcerptAr,
            htmlSanitizer.Sanitize(request.ContentHtmlEn), htmlSanitizer.Sanitize(request.ContentHtmlAr),
            request.CoverImageUrl, request.CategoryId, request.AuthorName, request.AuthorNameAr);

        await dbContext.BlogPosts.AddAsync(post, ct);
        await dbContext.SaveChangesAsync(ct);
        return post.Id;
    }
}

public sealed record DeleteBlogPostCommand(Guid BlogPostId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteBlogPostCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<DeleteBlogPostCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteBlogPostCommand request, CancellationToken ct)
    {
        var post = await dbContext.BlogPosts.FirstOrDefaultAsync(b => b.Id == request.BlogPostId, ct);
        if (post is null) return false;
        post.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// 2. Managing student testimonials (Create & Delete Testimonial)
public sealed record CreateTestimonialCommand(
    string StudentNameEn,
    string StudentNameAr,
    string QuoteEn,
    string QuoteAr,
    string? AvatarUrl,
    int DisplayOrder = 1) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateTestimonialCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<CreateTestimonialCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateTestimonialCommand request, CancellationToken ct)
    {
        var item = new Testimonial(
            request.StudentNameEn, request.StudentNameAr,
            request.QuoteEn, request.QuoteAr,
            request.AvatarUrl, request.DisplayOrder);

        await dbContext.Testimonials.AddAsync(item, ct);
        await dbContext.SaveChangesAsync(ct);
        return item.Id;
    }
}

public sealed record DeleteTestimonialCommand(Guid TestimonialId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteTestimonialCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<DeleteTestimonialCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteTestimonialCommand request, CancellationToken ct)
    {
        var item = await dbContext.Testimonials.FirstOrDefaultAsync(t => t.Id == request.TestimonialId, ct);
        if (item is null) return false;
        item.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// 3. Mark contact messages as read
public sealed record MarkContactMessageReadCommand(Guid MessageId) : ICommand<bool>;

public sealed class MarkContactMessageReadCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<MarkContactMessageReadCommand, bool>
{
    public async ValueTask<bool> Handle(MarkContactMessageReadCommand request, CancellationToken ct)
    {
        // The controller's policy is not the only check: anyone but an admin is told the message does not exist.
        Madarik.Application.Features.Admin.AdminInbox.RequireAdmin(currentUser, request.MessageId);
        var msg = await dbContext.ContactMessages.FirstOrDefaultAsync(m => m.Id == request.MessageId, ct);
        if (msg is null) return false;
        msg.MarkAsRead();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// Edit an existing post
public sealed record UpdateBlogPostCommand(
    Guid BlogPostId,
    string TitleEn,
    string TitleAr,
    string ExcerptEn,
    string ExcerptAr,
    string ContentHtmlEn,
    string ContentHtmlAr,
    string CoverImageUrl,
    Guid CategoryId,
    string AuthorName,
    string AuthorNameAr,
    byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateBlogPostCommandValidator : AbstractValidator<UpdateBlogPostCommand>
{
    public UpdateBlogPostCommandValidator()
    {
        // The same rules as creation (and column lengths); an empty cover and author = no change.
        RuleFor(x => x.BlogPostId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ExcerptEn).NotEmpty().MaximumLength(500);
        RuleFor(x => x.ExcerptAr).NotEmpty().MaximumLength(500);
        RuleFor(x => x.ContentHtmlEn).NotEmpty().MaximumLength(50000);
        RuleFor(x => x.ContentHtmlAr).NotEmpty().MaximumLength(50000);
        RuleFor(x => x.CategoryId).NotEqual(Guid.Empty);
        RuleFor(x => x.AuthorName).MaximumLength(100);
        RuleFor(x => x.AuthorNameAr).MaximumLength(100);
        When(x => !string.IsNullOrWhiteSpace(x.CoverImageUrl), () => RuleFor(x => x.CoverImageUrl).SiteRelativeImageUrl());
    }
}

public sealed class UpdateBlogPostCommandHandler(IAppDbContext dbContext, IHtmlSanitizerService htmlSanitizer)
    : ICommandHandler<UpdateBlogPostCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateBlogPostCommand request, CancellationToken ct)
    {
        var post = await dbContext.BlogPosts.FirstOrDefaultAsync(b => b.Id == request.BlogPostId, ct);
        if (post is null) return false;

        dbContext.ExpectRowVersion(post, request.RowVersion);
        post.UpdateContent(
            request.TitleEn, request.TitleAr,
            request.ExcerptEn, request.ExcerptAr,
            htmlSanitizer.Sanitize(request.ContentHtmlEn), htmlSanitizer.Sanitize(request.ContentHtmlAr),
            request.CoverImageUrl, request.CategoryId, request.AuthorName, request.AuthorNameAr);

        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// Edit a student testimonial
public sealed record UpdateTestimonialCommand(
    Guid TestimonialId,
    string StudentNameEn,
    string StudentNameAr,
    string QuoteEn,
    string QuoteAr,
    string? AvatarUrl,
    int DisplayOrder,
    byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateTestimonialCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<UpdateTestimonialCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateTestimonialCommand request, CancellationToken ct)
    {
        var item = await dbContext.Testimonials.FirstOrDefaultAsync(t => t.Id == request.TestimonialId, ct);
        if (item is null) return false;
        dbContext.ExpectRowVersion(item, request.RowVersion);

        item.Update(request.StudentNameEn, request.StudentNameAr, request.QuoteEn, request.QuoteAr, request.AvatarUrl, request.DisplayOrder);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class DeleteBlogPostCommandValidator : AbstractValidator<DeleteBlogPostCommand>
{ public DeleteBlogPostCommandValidator() => RuleFor(x => x.BlogPostId).Id(); }

public sealed class DeleteTestimonialCommandValidator : AbstractValidator<DeleteTestimonialCommand>
{ public DeleteTestimonialCommandValidator() => RuleFor(x => x.TestimonialId).Id(); }

public sealed class MarkContactMessageReadCommandValidator : AbstractValidator<MarkContactMessageReadCommand>
{ public MarkContactMessageReadCommandValidator() => RuleFor(x => x.MessageId).Id(); }

public sealed class CreateBlogPostCommandValidator : AbstractValidator<CreateBlogPostCommand>
{
    public CreateBlogPostCommandValidator()
    {
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ExcerptEn).NotEmpty().MaximumLength(500);
        RuleFor(x => x.ExcerptAr).NotEmpty().MaximumLength(500);
        RuleFor(x => x.ContentHtmlEn).NotEmpty().MaximumLength(50000);
        RuleFor(x => x.ContentHtmlAr).NotEmpty().MaximumLength(50000);
        RuleFor(x => x.CategoryId).NotEqual(Guid.Empty);
        RuleFor(x => x.AuthorName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.AuthorNameAr).MaximumLength(100);
        RuleFor(x => x.CoverImageUrl).SiteRelativeImageUrl();
    }
}

public sealed class CreateTestimonialCommandValidator : AbstractValidator<CreateTestimonialCommand>
{
    public CreateTestimonialCommandValidator()
    {
        RuleFor(x => x.StudentNameEn).NotEmpty().MaximumLength(120);
        RuleFor(x => x.StudentNameAr).NotEmpty().MaximumLength(120);
        RuleFor(x => x.QuoteEn).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.QuoteAr).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.AvatarUrl!).SiteRelativeImageUrl().When(x => !string.IsNullOrWhiteSpace(x.AvatarUrl));
        RuleFor(x => x.DisplayOrder).InclusiveBetween(0, 1000);
    }
}

public sealed class UpdateTestimonialCommandValidator : AbstractValidator<UpdateTestimonialCommand>
{
    public UpdateTestimonialCommandValidator()
    {
        RuleFor(x => x.TestimonialId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentNameEn).NotEmpty().MaximumLength(120);
        RuleFor(x => x.StudentNameAr).NotEmpty().MaximumLength(120);
        RuleFor(x => x.QuoteEn).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.QuoteAr).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.AvatarUrl!).SiteRelativeImageUrl().When(x => !string.IsNullOrWhiteSpace(x.AvatarUrl));
        RuleFor(x => x.DisplayOrder).InclusiveBetween(0, 1000);
    }
}
