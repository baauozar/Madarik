using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Home.DTOs;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Home.Queries.GetHomePage
{
    public sealed record GetHomePageQuery : IQuery<HomeCatalogDto>;

    public sealed class GetHomePageQueryHandler(
        ICourseReadRepository courseReadRepository,
        IBlogReadRepository blogReadRepository,
        IAppDbContext dbContext) : IQueryHandler<GetHomePageQuery, HomeCatalogDto>
    {
        public const int MaxTestimonials = 4;   // Views/Home/Index: one featured quote and three more

        public async ValueTask<HomeCatalogDto> Handle(GetHomePageQuery request, CancellationToken cancellationToken)
        {
            var popularCourses = await courseReadRepository.GetPopularCoursesAsync(6, cancellationToken);
            var latestPosts = await blogReadRepository.GetLatestPostsAsync(3, cancellationToken);

            var testimonials = await dbContext.Testimonials
                .AsNoTracking()
                .OrderBy(t => t.DisplayOrder).ThenBy(t => t.Id)
                .Take(MaxTestimonials)   // the page shows four, however many the admin adds
                .Select(t => new TestimonialDto(
                    t.Id,
                    t.StudentNameEn,
                    t.StudentNameAr,
                    t.QuoteEn,
                    t.QuoteAr,
                    t.AvatarUrl))
                .ToListAsync(cancellationToken);

            return new HomeCatalogDto(popularCourses, testimonials, latestPosts);
        }
    }
}
