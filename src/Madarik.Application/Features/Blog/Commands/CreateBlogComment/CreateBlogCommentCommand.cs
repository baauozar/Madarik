using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Blog.Commands.CreateBlogComment;

public sealed record CreateBlogCommentCommand(
    Guid BlogPostId,
    string Name,
    string Email,
    string Message,
    Guid? ParentCommentId) : ICommand<Guid>;

public sealed class CreateBlogCommentCommandValidator : AbstractValidator<CreateBlogCommentCommand>
{
    public CreateBlogCommentCommandValidator()
    {
        RuleFor(x => x.BlogPostId).NotEqual(Guid.Empty);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100).PersonName();
        RuleFor(x => x.Email).NotEmpty().EmailAddress().StrictEmail().MaximumLength(150);
        RuleFor(x => x.Message).NotEmpty().MaximumLength(2000);
    }
}

/// <summary>Returns the new comment's id, or <see cref="Guid.Empty"/> when the same comment was just saved (a repeated post).</summary>
public sealed class CreateBlogCommentCommandHandler(
    IAppDbContext dbContext,
    IRequestThrottle throttle,
    IRepeatedPostKeyHasher repeatKeys) : ICommandHandler<CreateBlogCommentCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateBlogCommentCommand request, CancellationToken cancellationToken)
    {
        // An anonymous comment on a missing post used to return 500 (FK constraint), and a reply accepted a parent from another post or a comment not yet approved (visitors cannot see it).
        if (!await dbContext.BlogPosts.AnyAsync(p => p.Id == request.BlogPostId, cancellationToken))
            throw new NotFoundException(nameof(BlogPost), request.BlogPostId);

        if (request.ParentCommentId is { } parentId &&
            !await dbContext.BlogComments.AnyAsync(c => c.Id == parentId && c.BlogPostId == request.BlogPostId && c.IsApproved, cancellationToken))
            throw new NotFoundException(nameof(BlogComment), parentId);

        var comment = new BlogComment(
            request.BlogPostId,
            request.Name,
            request.Email,
            request.Message,
            request.ParentCommentId);

        // Anonymous: the sender is the email typed in the form.
        var key = RepeatedPost.Key(repeatKeys, "comment", request.Email,
            request.BlogPostId.ToString("N"), request.ParentCommentId?.ToString("N"), request.Name, request.Message);
        var saved = await RepeatedPost.SaveOnceAsync(throttle, key, async () =>
        {
            await dbContext.BlogComments.AddAsync(comment, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        return saved ? comment.Id : Guid.Empty;
    }
}
