using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Categories.Commands.CreateCategory;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The catalogue link ?category={slug} is read from and stored in the public cache only in the slug form
/// (PublicOutputCache.IsCanonicalQuery). A category saved in any other form ("Data", "a b") made its own catalogue page
/// uncacheable, so the admin's input is stored through Category.NormalizeSlug, and input with nothing left is refused.
/// </summary>
public sealed class CategorySlugsStayCacheableTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"CategorySlug_{Guid.NewGuid():N}").Options);

    private static bool CacheAccepts(string slug)
        => PublicOutputCache.IsCanonicalQuery(new DefaultHttpContext { Request = { QueryString = QueryString.Create("category", slug) } }.Request.Query);

    [Theory]
    [InlineData("  Data Engineering ", "data-engineering")]
    [InlineData("DATA_science", "data-science")]
    [InlineData("web -- dev!", "web-dev")]
    [InlineData("علوم البيانات", "علوم-البيانات")]
    [InlineData("AI 2026", "ai-2026")]
    public async Task CreateCategory_StoresTheSlugInTheFormTheCacheAccepts(string typed, string stored)
    {
        await using var db = NewDb();

        var id = await new CreateCategoryCommandHandler(db).Handle(new CreateCategoryCommand("Name", "اسم", typed), default);

        var slug = (await db.Categories.SingleAsync(c => c.Id == id)).Slug;
        Assert.Equal(stored, slug);
        Assert.True(CacheAccepts(slug));
    }

    [Fact]
    public async Task UpdateCategory_StoresTheSlugInTheFormTheCacheAccepts()
    {
        await using var db = NewDb();
        var category = new Category("One", "واحد", "one");
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        await new UpdateCategoryCommandHandler(db).Handle(new UpdateCategoryCommand(category.Id, "One", "واحد", " Cloud Ops ", RowVersion: null), default);

        Assert.Equal("cloud-ops", category.Slug);
        Assert.True(CacheAccepts(category.Slug));
    }

    [Fact]
    public async Task DuplicateCheck_ComparesTheNormalizedSlug()
    {
        await using var db = NewDb();
        db.Categories.Add(new Category("Data", "بيانات", "data-engineering"));
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<Madarik.Domain.Exceptions.BusinessRuleException>(() =>
            new CreateCategoryCommandHandler(db).Handle(new CreateCategoryCommand("Other", "آخر", "Data Engineering"), default).AsTask());
    }

    [Theory]
    [InlineData("!!!")]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData("­　")]
    public void SlugWithNoLetterOrDigit_IsRefused_OnCreateAndUpdate(string typed)
    {
        Assert.False(new CreateCategoryCommandValidator().Validate(new CreateCategoryCommand("Name", "اسم", typed)).IsValid);
        Assert.False(new UpdateCategoryCommandValidator().Validate(new UpdateCategoryCommand(Guid.NewGuid(), "Name", "اسم", typed, null)).IsValid);
        Assert.Throws<ArgumentException>(() => new Category("Name", "اسم", typed));
    }

    [Fact]
    public void SlugLongerThanTheColumn_IsRefused()
    {
        var typed = new string('a', 121);

        Assert.False(new CreateCategoryCommandValidator().Validate(new CreateCategoryCommand("Name", "اسم", typed)).IsValid);
        Assert.True(new CreateCategoryCommandValidator().Validate(new CreateCategoryCommand("Name", "اسم", new string('a', 120))).IsValid);
    }

    [Theory]
    [InlineData("Data Engineering")]
    [InlineData("علوم البيانات")]
    public void ArabicAndEnglishSlugs_AreAccepted_OnUpdate(string typed)
        => Assert.True(new UpdateCategoryCommandValidator().Validate(new UpdateCategoryCommand(Guid.NewGuid(), "Name", "اسم", typed, null)).IsValid);
}
