using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The article page shows the excerpt under the title in each language, so the details read carries both.</summary>
public sealed class BlogDetailsCarryTheExcerptTests
{
    [Fact]
    public async Task PostDetails_HoldTheEnglishAndArabicExcerpt()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"BlogExcerpt_{Guid.NewGuid():N}").Options);
        var category = new Category("Security", "الأمن", "security");
        db.AddRange(category, new BlogPost("Post", "مقال", "post", "A short English excerpt.", "مقتطف عربي قصير.",
            "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
        await db.SaveChangesAsync();

        var details = await new BlogReadRepository(db).GetPostBySlugAsync("post");

        Assert.Equal("A short English excerpt.", details!.ExcerptEn);
        Assert.Equal("مقتطف عربي قصير.", details.ExcerptAr);
    }
}
