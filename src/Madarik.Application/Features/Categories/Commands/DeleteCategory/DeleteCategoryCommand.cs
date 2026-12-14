using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Categories.Commands.DeleteCategory
{
    public sealed record DeleteCategoryCommand(Guid CategoryId) : ICommand<bool>, IInvalidatesPublicCache;

    public sealed class DeleteCategoryCommandHandler(IAppDbContext dbContext)
        : ICommandHandler<DeleteCategoryCommand, bool>
    {
        public async ValueTask<bool> Handle(DeleteCategoryCommand request, CancellationToken cancellationToken)
        {
            var category = await dbContext.Categories
                .FirstOrDefaultAsync(c => c.Id == request.CategoryId, cancellationToken);

            if (category is null) return false;

            // Courses that point to a deleted category lose their pages (404): they are moved to another category first.
            if (await dbContext.Courses.AnyAsync(c => c.CategoryId == category.Id, cancellationToken) ||
                await dbContext.BlogPosts.AnyAsync(b => b.CategoryId == category.Id, cancellationToken))
                throw new BusinessRuleException(
                    "This category still has courses or articles. Move them to another category first.",
                    "في هذا التصنيف دورات أو مقالات. انقلها إلى تصنيف آخر أولاً.");

            category.MarkDeleted();
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
    }

    public sealed class DeleteCategoryCommandValidator : AbstractValidator<DeleteCategoryCommand>
    { public DeleteCategoryCommandValidator() => RuleFor(x => x.CategoryId).Id(); }
}
