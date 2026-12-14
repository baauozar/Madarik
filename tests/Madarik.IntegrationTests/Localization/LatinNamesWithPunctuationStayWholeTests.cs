using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// On an Arabic page a Latin name that starts or ends with punctuation was drawn backwards («#C», «++C», «NET.»). Each
/// such run is printed in a &lt;bdi dir="ltr"&gt; (BidiText, through the bidi tag helper), checked here on the rendered course page.
/// </summary>
public sealed class LatinNamesWithPunctuationStayWholeTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task DotNet_CSharp_AndCPlusPlus_AreIsolatedLeftToRight_OnTheArabicCoursePage()
    {
        var instructorUser = await site.CreateUserAsync();
        var slug = "bidi-" + Guid.NewGuid().ToString("N")[..8];
        await site.WithDbAsync(async db =>
        {
            var category = new Category("Eng " + slug, "هندسة " + slug, "cat-" + slug);
            var profile = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", null, instructorUser);
            db.AddRange(category, profile);
            await db.SaveChangesAsync();
            db.Add(new Course("C# and C++ on .NET", "لغتا C# و C++ على منصة .NET", slug, "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, status: CourseStatus.Published));
            await db.SaveChangesAsync();
        });
        using var client = site.Visitor();

        // The English slug with ?culture=ar answers 301 to the Arabic address: follow it.
        var first = await client.GetAsync($"/courses/{slug}?culture=ar");
        var html = first.Headers.Location is { } arabic
            ? await client.GetStringAsync(arabic)
            : await first.Content.ReadAsStringAsync();

        foreach (var name in new[] { "C#", "C++", ".NET" })
            Assert.Contains($"<bdi dir=\"ltr\" class=\"latin\">{name}</bdi>", html, StringComparison.Ordinal);
    }
}
