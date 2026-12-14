using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.Application.Features.Dashboards.Queries.GetAdminDashboard;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Controllers;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace Madarik.WebUI.Areas.Admin.Controllers;

public sealed class BlogController(
    ISender sender) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        var pendingComments = await sender.Send(new GetPendingBlogCommentsQuery(), ct);

        ViewData["PendingComments"] = pendingComments;
        var posts = await sender.Send(new GetAdminBlogPostsPageQuery(page), ct);
        var categories = await sender.Send(new GetAdminCategoriesQuery(), ct);
        return View(nameof(Index), new AdminBlogPageViewModel(posts, categories));
    }

    public const string NewPostDialog = "modalNewBlogPost";
    private const string DefaultCover = "/img/blog/journal-cover-1.svg";
    private const string DefaultAuthor = "Madarik team";

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePost(AdminBlogPostFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            // The list again with the dialog open and the article as typed, the error under its field.
            ViewData[InstructorsController.ReopenDialogKey] = NewPostDialog;
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return await Index(1, ct);
        }

        await sender.Send(new CreateBlogPostCommand(
            model.TitleEn,
            model.TitleAr,
            model.ExcerptEn,
            model.ExcerptAr,
            model.ContentHtmlEn,
            model.ContentHtmlAr,
            string.IsNullOrWhiteSpace(model.CoverImageUrl) ? DefaultCover : model.CoverImageUrl,
            model.CategoryId!.Value,
            string.IsNullOrWhiteSpace(model.AuthorName) ? DefaultAuthor : model.AuthorName,
            model.AuthorNameAr ?? ""), ct);

        Notify(Text("Ctl_AdminBlog_Published"));
        return Redirect("/admin/blog/index");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePost(Guid blogPostId, CancellationToken ct)
    {
        await sender.Send(new DeleteBlogPostCommand(blogPostId), ct);
        Notify(Text("Ctl_AdminBlog_Deleted"));
        return Redirect("/admin/blog/index");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveComment(Guid commentId, CancellationToken ct)
    {
        if (await sender.Send(new ModerateBlogCommentCommand(commentId, Approve: true), ct))
        {
            Notify(Text("Ctl_AdminBlog_CommentApproved"));
        }
        return Redirect("/admin/blog/index");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteComment(Guid commentId, CancellationToken ct)
    {
        if (await sender.Send(new ModerateBlogCommentCommand(commentId, Approve: false), ct))
        {
            Notify(Text("Ctl_AdminBlog_CommentRemoved"));
        }
        return Redirect("/admin/blog/index");
    }

    [HttpGet("/admin/blog/edit/{id:guid}")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var post = await sender.Send(new GetBlogPostForEditQuery(id), ct);
        if (post is null)
            return NotFound();

        ViewData["Categories"] = await sender.Send(new GetCategoryOptionsQuery(), ct);

        return View(post);
    }

    [HttpPost("/admin/blog/update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePost(Guid blogPostId, AdminBlogPostFormViewModel model, byte[]? rowVersion, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            // The editor again with the article as typed (and the version it was loaded with), not the list.
            ViewData["Categories"] = await sender.Send(new GetCategoryOptionsQuery(), ct);
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(nameof(Edit), new BlogPostEditDto(blogPostId, model.TitleEn, model.TitleAr, model.ExcerptEn, model.ExcerptAr,
                model.ContentHtmlEn, model.ContentHtmlAr, model.CoverImageUrl ?? "", model.AuthorName ?? "", model.CategoryId ?? Guid.Empty, rowVersion, model.AuthorNameAr ?? ""));
        }

        var ok = await sender.Send(new UpdateBlogPostCommand(
            blogPostId, model.TitleEn, model.TitleAr, model.ExcerptEn, model.ExcerptAr,
            model.ContentHtmlEn, model.ContentHtmlAr,
            string.IsNullOrWhiteSpace(model.CoverImageUrl) ? DefaultCover : model.CoverImageUrl,
            model.CategoryId!.Value,
            string.IsNullOrWhiteSpace(model.AuthorName) ? DefaultAuthor : model.AuthorName, model.AuthorNameAr ?? "", rowVersion), ct);

        Notify(ok ? Text("Ctl_AdminBlog_ArticleUpdated") : Text("Ctl_AdminBlog_ArticleNotFound"),
            ok ? ToastKind.Success : ToastKind.Warning);
        return Redirect("/admin/blog/index");
    }
}
