using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Blog.Commands.CreateBlogComment;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>Blog comments start unapproved, and visitors do not see them or count them until the admin approves them.</summary>
public sealed class BlogCommentVisibilityTests
{
    private static async Task<(Guid PostId, Guid ApprovedId, Guid PendingId)> SeedAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        var category = new Category("Engineering", "الهندسة", "engineering");
        var post = new BlogPost("Post", "مقال", "post", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author");
        db.AddRange(category, post);
        var approved = new BlogComment(post.Id, "Reader", "r@academy.test", "Approved text", isApproved: true);
        var pending = new BlogComment(post.Id, "Spammer", "s@academy.test", "Pending text");
        db.AddRange(approved, pending);
        await db.SaveChangesAsync();
        return (post.Id, approved.Id, pending.Id);
    }

    [Fact]
    public async Task Details_HidesUnapprovedComments()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database);

        await using var context = database.NewContext();
        var details = await new BlogReadRepository(context).GetPostBySlugAsync("post");

        var comment = Assert.Single(details!.Comments);
        Assert.Equal("Approved text", comment.Message);
    }

    [Fact]
    public async Task Lists_CountOnlyApprovedComments()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedAsync(database);

        await using var context = database.NewContext();
        var repository = new BlogReadRepository(context);

        Assert.Equal(1, Assert.Single((await repository.GetPostsPageAsync(null, 1, 13)).Items).CommentsCount);
        Assert.Equal(1, Assert.Single(await repository.GetLatestPostsAsync(5)).CommentsCount);
    }

    [Fact]
    public async Task Approve_MakesTheCommentAppear()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (_, _, pendingId) = await SeedAsync(database);

        await using (var db = database.NewContext())
            Assert.True(await new ModerateBlogCommentCommandHandler(db).Handle(new ModerateBlogCommentCommand(pendingId, true), default));

        await using var context = database.NewContext();
        var details = await new BlogReadRepository(context).GetPostBySlugAsync("post");
        Assert.Equal(2, details!.Comments.Count);
    }

    [Fact]
    public async Task Reply_ToAnUnapprovedComment_IsRejected()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var (postId, approvedId, pendingId) = await SeedAsync(database);

        await using var db = database.NewContext();
        var handler = new CreateBlogCommentCommandHandler(db, UnlimitedThrottle.Instance, TestRepeatKeys.Instance);

        await Assert.ThrowsAsync<NotFoundException>(() => handler.Handle(
            new CreateBlogCommentCommand(postId, "Bot", "b@academy.test", "reply", pendingId), default).AsTask());

        var replyId = await handler.Handle(new CreateBlogCommentCommand(postId, "Reader", "r2@academy.test", "reply", approvedId), default);
        Assert.NotEqual(Guid.Empty, replyId);
    }

    [Fact]
    public async Task TheJournal_IsReadAPageAtATime()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            var category = new Category("Engineering", "الهندسة", "engineering");
            db.Add(category);
            for (var i = 0; i < 15; i++)
                db.Add(new BlogPost($"Post {i}", $"مقال {i}", $"post-{i}", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
            await db.SaveChangesAsync();
        }

        await using var context = database.NewContext();
        var repository = new BlogReadRepository(context);
        var first = await repository.GetPostsPageAsync(null, 1, 13);
        var second = await repository.GetPostsPageAsync(null, 2, 13);

        Assert.Equal((13, 2, 15, 2), (first.Items.Count, second.Items.Count, first.TotalCount, first.TotalPages));
        Assert.Empty(first.Items.Select(p => p.Id).Intersect(second.Items.Select(p => p.Id)));
    }
}
