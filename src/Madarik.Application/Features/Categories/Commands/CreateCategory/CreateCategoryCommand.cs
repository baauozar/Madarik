using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Categories.Commands.CreateCategory
{
    public sealed record CreateCategoryCommand(
     string NameEn,
     string NameAr,
     string Slug,
     Guid? ParentCategoryId = null) : ICommand<Guid>, IInvalidatesPublicCache;

    public sealed class CreateCategoryCommandHandler(IAppDbContext dbContext)
        : ICommandHandler<CreateCategoryCommand, Guid>
    {
        public async ValueTask<Guid> Handle(CreateCategoryCommand request, CancellationToken cancellationToken)
        {
            // A duplicate Slug used to reach the unique index in SQL and return a 500 error
            var slug = Category.NormalizeSlug(request.Slug);
            if (await dbContext.Categories.AnyAsync(c => c.Slug == slug, cancellationToken))
                throw new BusinessRuleException($"The slug '{slug}' is already used by another category.",
                    $"المعرّف في الرابط «{slug}» مستخدم في تصنيف آخر.");

            var category = new Category(request.NameEn.Trim(), request.NameAr.Trim(), slug, request.ParentCategoryId);
            await dbContext.Categories.AddAsync(category, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            return category.Id;
        }
    }

    public sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
    {
        public CreateCategoryCommandValidator()
        {
            RuleFor(x => x.NameEn).NotEmpty().MaximumLength(120);
            RuleFor(x => x.NameAr).NotEmpty().MaximumLength(120);
            RuleFor(x => x.Slug).CategorySlug();
        }
    }
}
