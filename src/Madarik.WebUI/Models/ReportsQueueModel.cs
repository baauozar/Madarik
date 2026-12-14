using Madarik.Application.Features.Reports;

namespace Madarik.WebUI.Models;

/// <summary>The moderation queue page shared by the admin and the instructor (the query scopes the rows itself).</summary>
public sealed record ReportsQueueModel(PagedResultDto<ReportRowDto> Page, string BasePath, bool IsAdmin);
