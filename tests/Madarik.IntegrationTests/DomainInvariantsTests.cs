using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Xunit;

namespace Madarik.IntegrationTests;

public sealed class DomainInvariantsTests
{
    [Fact]
    public void ARefundedOrFailedOrder_CannotBecomePaidAgain()
    {
        var refunded = new Order("student", Guid.NewGuid(), 10m, "s@academy.test");
        refunded.MarkAsPaid("DEMO-1", DateTime.UnixEpoch);
        refunded.MarkFailedOrCancelled(DateTime.UnixEpoch);
        Assert.Throws<BusinessRuleException>(() => refunded.MarkAsPaid("DEMO-2", DateTime.UnixEpoch));

        var failed = new Order("student", Guid.NewGuid(), 10m, "s@academy.test");
        failed.MarkFailedOrCancelled(DateTime.UnixEpoch);
        Assert.Throws<BusinessRuleException>(() => failed.MarkAsPaid("DEMO-3", DateTime.UnixEpoch));
        Assert.Equal(OrderStatus.Failed, failed.Status);
    }

    [Fact]
    public void AProjectReview_ApprovesOrAsksForChanges()
    {
        var submission = new ProjectSubmission(Guid.NewGuid(), "student", "Sara", "https://github.com/sara/app", null);
        Assert.Throws<BusinessRuleException>(() => submission.Review(SubmissionStatus.PendingReview, "ok", DateTime.UnixEpoch));
        submission.Review(SubmissionStatus.ChangesRequested, "Add tests.", DateTime.UnixEpoch);
        Assert.Equal(SubmissionStatus.ChangesRequested, submission.Status);
    }

    [Fact]
    public void AnInstructorApplication_IsDecidedOnce()
    {
        var application = new InstructorApplication("u", "Sara", "سارة", "Engineer", "مهندسة", "Bio text", "نبذة");
        application.Approve("admin", DateTime.UnixEpoch);
        Assert.Throws<Madarik.Domain.Exceptions.BusinessRuleException>(() => application.Reject("admin", "too late", DateTime.UnixEpoch));
        Assert.Equal(InstructorApplicationStatus.Approved, application.Status);
    }

    [Fact]
    public void BaseEntity_Uses_UuidVersion7()
    {
        var category = new Category("Software Engineering", "هندسة البرمجيات", "software-engineering");
        Assert.NotEqual(Guid.Empty, category.Id);
        Assert.Equal(7, category.Id.Version);
    }

    [Theory]
    [InlineData("Enterprise .NET 10 Clean Architecture!", "enterprise-net-10-clean-architecture")]
    [InlineData("إتقان الهندسة النظيفة في دوت نت", "إتقان-الهندسة-النظيفة-في-دوت-نت")]
    public void BilingualSlugGenerator_ProducesExpectedSlug(string rawTitle, string expectedSlug)
    {
        var slug = BilingualSlugGenerator.GenerateSlug(rawTitle.AsSpan());
        Assert.Equal(expectedSlug, slug);
    }

    [Theory]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", true)]
    [InlineData("https://player.vimeo.com/video/67957799", true)]
    [InlineData("https://evil.example.com/embed/xss", false)]
    [InlineData("javascript:alert(1)", false)]
    public void VideoEmbedAllowlist_ValidatesStrictOrigins(string url, bool expected)
    {
        Assert.Equal(expected, VideoEmbedAllowlist.IsAllowed(url));
    }
}
