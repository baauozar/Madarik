using Madarik.Application.Features.Blog.DTOs;
using Madarik.Application.Features.Courses.DTOs;

namespace Madarik.Application.Features.Home.DTOs
{
    public sealed record TestimonialDto(
     Guid Id,
     string StudentNameEn,
     string StudentNameAr,
     string QuoteEn,
     string QuoteAr,
     string? AvatarUrl);

    public sealed record HomeCatalogDto(
        IReadOnlyList<CourseCardDto> PopularCourses,
        IReadOnlyList<TestimonialDto> Testimonials,
        IReadOnlyList<BlogPostSummaryDto> LatestPosts);
}
