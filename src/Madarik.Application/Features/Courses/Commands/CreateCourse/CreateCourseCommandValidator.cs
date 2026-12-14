using FluentValidation;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;

namespace Madarik.Application.Features.Courses.Commands.CreateCourse;

public sealed class CreateCourseCommandValidator : AbstractValidator<CreateCourseCommand>
{
    public CreateCourseCommandValidator()
    {
        RuleFor(x => x.TitleEn)
            .NotEmpty().WithText("Val_TitleEnRequired", "English course title is required.")
            .MaximumLength(180);

        RuleFor(x => x.TitleAr)
            .NotEmpty().WithText("Val_TitleArRequired", "Arabic course title is required.")
            .MaximumLength(180);

        RuleFor(x => x.DescriptionEn)
            .NotEmpty().MinimumLength(20).MaximumLength(4000);

        RuleFor(x => x.DescriptionAr)
            .NotEmpty().MinimumLength(20).MaximumLength(4000);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0m)
            .LessThanOrEqualTo(10000m);

        RuleFor(x => x.CategoryId)
            .NotEqual(Guid.Empty);

        RuleFor(x => x.FallbackThumbnailUrl!)
            .SiteRelativeImageUrl()
            .When(x => !string.IsNullOrWhiteSpace(x.FallbackThumbnailUrl));

        RuleFor(x => x.PromoVideoEmbedUrl)
            .NotEmpty()
            .Must(VideoEmbedAllowlist.IsAllowed)
            .WithText("Val_PromoVideoUrl", "Promo video URL must start with https://www.youtube-nocookie.com/embed/ or https://player.vimeo.com/video/.");

        When(x => x.ThumbnailUpload is not null, () =>
        {
            RuleFor(x => x.ThumbnailUpload!.Length)
                .GreaterThan(0)
                .LessThanOrEqualTo(5 * 1024 * 1024)
                .WithText("Val_ThumbnailSize", "Thumbnail image size must not exceed 5 MB.");
        });
    }
}
