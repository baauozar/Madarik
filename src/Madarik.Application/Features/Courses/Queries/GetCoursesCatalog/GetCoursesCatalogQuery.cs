using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.DTOs;
using Mediator;

namespace Madarik.Application.Features.Courses.Queries.GetCoursesCatalog
{
    public sealed record GetCoursesCatalogQuery(
    string? CategorySlug = null,
    string? SearchQuery = null,
    int Page = 1,
    int PageSize = 9,
    CatalogSort Sort = CatalogSort.Newest,
    CatalogPrice Price = CatalogPrice.Any) : IQuery<CoursesCatalogDto>;

    public sealed class GetCoursesCatalogQueryHandler(ICourseReadRepository courseReadRepository)
        : IQueryHandler<GetCoursesCatalogQuery, CoursesCatalogDto>
    {
        public async ValueTask<CoursesCatalogDto> Handle(GetCoursesCatalogQuery request, CancellationToken cancellationToken)
            => await courseReadRepository.GetCatalogPagedAsync(
                request.CategorySlug,
                request.SearchQuery,
                request.Page,
                request.PageSize,
                cancellationToken,
                request.Sort,
                request.Price);
    }

    public sealed class GetCoursesCatalogQueryValidator : AbstractValidator<GetCoursesCatalogQuery>
    {
        public GetCoursesCatalogQueryValidator()
        {
            RuleFor(x => x.CategorySlug!).MaximumLength(150);
            RuleFor(x => x.SearchQuery!).MaximumLength(Guards.MaxSearch);
            RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
            RuleFor(x => x.PageSize).InclusiveBetween(1, 60);
            RuleFor(x => x.Sort).IsInEnum();
            RuleFor(x => x.Price).IsInEnum();
        }
    }
}
