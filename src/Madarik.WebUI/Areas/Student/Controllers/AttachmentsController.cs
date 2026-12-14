using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Student;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Areas.Student.Controllers;

public sealed class AttachmentsController(
    Mediator.ISender sender,
    ICurrentUser currentUser,
    IConfiguration configuration,
    ILogger<AttachmentsController> logger) : StudentBaseController
{
    [HttpGet("/student/attachments/download/{attachmentId:guid}")]
    [EnableRateLimiting("segmented")]
    public async Task<IActionResult> Download(
        Guid attachmentId,
        [FromQuery] long exp,
        [FromQuery] string sig,
        [FromServices] IOptions<ClassroomOptions> classroomOptions,
        [FromServices] IOptions<AppOptions> appOptions,
        CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        // 1. The signature and its lifetime (10 minutes): an old link sends the student back to their dashboard with a message instead of an error page.
        if (!SignedResourceUrlHelper.ValidateSignedUrl(attachmentId, userId, exp, sig, configuration, new DateTimeOffset(UtcNow)))
        {
            Notify(Text("Notice_AttachmentLinkExpired"), ToastKind.Warning);
            return RedirectToAction("Index", "Dashboard", new { area = "Student" });
        }

        // 2. Access to the course classroom goes through IClassroomAccess inside the query. A student who is not enrolled sees 404, the same as for a missing attachment.
        var fileUrl = await sender.Send(new GetAttachmentForDownloadQuery(attachmentId), ct);
        if (fileUrl is null)
            return NotFound();

        // 3. The same allowed-host list used at save time: old links to a host that is no longer allowed do not redirect students.
        var ownHost = AttachmentHostPolicy.HostOf(appOptions.Value.PublicBaseUrl);
        if (!Uri.TryCreate(fileUrl, UriKind.Absolute, out var targetUri) ||
            targetUri.Scheme != Uri.UriSchemeHttps ||
            !AttachmentHostPolicy.IsAllowed(fileUrl, classroomOptions.Value.AllowedAttachmentHosts, ownHost))
        {
            logger.LogWarning("Attachment {AttachmentId} points to a host that is no longer allowed", attachmentId);
            return NotFound();
        }

        return Redirect(targetUri.ToString());
    }
}
