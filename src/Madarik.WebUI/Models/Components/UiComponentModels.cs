using System.Globalization;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Instructors.DTOs;

namespace Madarik.WebUI.Models.Components;

public enum ButtonVariant { Primary, Secondary, Ghost, Destructive }
public enum ButtonSize { Sm, Md, Lg }
public enum BadgeVariant { Neutral, Accent, Success, Warning, Danger }

public sealed record ButtonViewModel(
    string Text,
    ButtonVariant Variant = ButtonVariant.Primary,
    ButtonSize Size = ButtonSize.Md,
    string? Href = null,
    string Type = "button",
    string? DialogOpenId = null,
    bool FullWidth = false,
    bool Disabled = false);

public sealed record BadgeViewModel(
    string Text,
    BadgeVariant Variant = BadgeVariant.Neutral);

public sealed record SectionHeaderViewModel(
    string Eyebrow,
    string Title,
    string? Subtitle = null,
    string? ActionText = null,
    string? ActionHref = null);

/// <summary>One option of a <c>&lt;form-field type="select" options="…"&gt;</c>.</summary>
public sealed record SelectFieldOption(string Value, string Text, bool Selected = false);

public sealed record AvatarViewModel(
    string Src,
    string Alt,
    string Size = "md");

public sealed record RatingViewModel(
    decimal Value,
    int? ReviewsCount = null);

public sealed record PriceViewModel(
    decimal Amount,
    string CurrencySymbol = "$",
    bool IsLarge = false);

/// <summary>
/// A bar chart for one series (Components/_TrendChart): each bar's height is a proportion of the highest value, and a table of the same values
/// for screen readers and the keyboard, so reading does not depend on color or on hovering with the mouse.
/// </summary>
public sealed record TrendChartViewModel(
    string Id,
    string Title,
    IReadOnlyList<DailyCountDto> Points)
{
    public int Total => Points.Sum(p => p.Count);
    public int Max => Points.Count == 0 ? 0 : Points.Max(p => p.Count);
    public DailyCountDto? Busiest
        => Total == 0 ? null : Points.OrderByDescending(p => p.Count).ThenByDescending(p => p.Day).First();

    /// <summary>The days that had at least one enrollment, newest first.</summary>
    public IReadOnlyList<DailyCountDto> ActiveDays => [.. Points.Where(p => p.Count > 0).OrderByDescending(p => p.Day)];

    /// <summary>
    /// Fewer active days than this and the bars would be a mostly empty strip, so the chart lists those days instead.
    /// </summary>
    public const int SparseBelowDays = 5;

    public bool IsSparse => ActiveDays.Count is > 0 and < SparseBelowDays;

    /// <summary>
    /// The top of the value axis: <see cref="Max"/> rounded up to the next 2, 4 or 10 times a power of ten (at least 2),
    /// so the gridlines carry round numbers and the middle one is always a whole count.
    /// </summary>
    public int AxisMax => NiceCeiling(Max);

    /// <summary>The label of the middle gridline: half of <see cref="AxisMax"/>, always a whole number.</summary>
    public int AxisMid => AxisMax / 2;

    /// <summary>The bar height between 0 and 1 of <see cref="AxisMax"/> (for --p in style, as in the progress bar).</summary>
    public string Scale(int count)
        => ((double)Math.Clamp(count, 0, AxisMax) / AxisMax).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Days apart of the labelled x-axis ticks.</summary>
    public const int TickEveryDays = 7;

    /// <summary>
    /// The indexes in <see cref="Points"/> that carry a date label: counted back from the last day (today) in steps of
    /// seven, so today is always dated and the weeks line up with it: 30 days give 1, 8, 15, 22 and 29.
    /// </summary>
    public IReadOnlyList<int> TickIndexes => [.. Enumerable.Range(0, Points.Count).Where(IsTick)];

    /// <inheritdoc cref="TickIndexes"/>
    public bool IsTick(int index)
    {
        var last = Points.Count - 1;
        return index >= 0 && index <= last && (last - index) % TickEveryDays == 0;
    }

    /// <summary>
    /// Every second tick counted back from today sits on a lower line, so two date labels never touch on a narrow
    /// screen (today is always on the first line).
    /// </summary>
    public bool IsAltTick(int index)
        => IsTick(index) && ((Points.Count - 1 - index) / TickEveryDays) % 2 == 1;

    /// <summary>The last point is today (the series ends on the current UTC day); its bar is drawn in ink.</summary>
    public bool IsToday(int index) => index == Points.Count - 1;

    private static int NiceCeiling(int value)
    {
        // Beyond any real day of enrolments the ladder stops at 10^9 (Scale clamps), so it never overflows an int.
        value = Math.Min(value, 1_000_000_000);
        for (var power = 1; ; power *= 10)
        {
            foreach (var step in (ReadOnlySpan<int>)[2, 4, 10])
            {
                if (step * power >= value)
                    return step * power;
            }
        }
    }
}

public sealed record EmptyStateViewModel(
    string Title,
    string? Description,
    string? ActionText = null,
    string? ActionHref = null,
    string? Art = null)
{
    /// <summary>The form inside a panel: a smaller drawing and less padding (the page-level form stays roomy).</summary>
    public bool Compact { get; init; }

    /// <summary>The description with a marked-up part (a search term in its own &lt;bdi&gt;); shown instead of Description, which is then null.</summary>
    public Microsoft.AspNetCore.Html.IHtmlContent? DescriptionHtml { get; init; }

    /// <summary>A quiet action, such as clearing a search, uses Secondary (btn--ghost) instead of the primary call to action.</summary>
    public ButtonVariant ActionVariant { get; init; } = ButtonVariant.Primary;
}

/// <summary>
/// One pagination for every list (Components/_Pagination). Query holds the current filters so they survive paging;
/// every value is URL-encoded, so a search with spaces or an ampersand keeps working.
/// </summary>
public sealed record PaginationViewModel(
    int CurrentPage,
    int TotalPages,
    string BaseUrl,
    IReadOnlyDictionary<string, string?>? Query = null)
{
    public string Link(int page)
    {
        var parts = new List<string> { $"page={page}" };
        if (Query is not null)
            parts.AddRange(Query
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
                .Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value!)}"));
        return $"{BaseUrl}?{string.Join("&", parts)}";
    }

    /// <summary>The page numbers shown: first, last, and those around the current one; 0 = a "…" gap.</summary>
    public IEnumerable<int> Window()
    {
        var last = 0;
        for (var p = 1; p <= TotalPages; p++)
        {
            if (p == 1 || p == TotalPages || Math.Abs(p - CurrentPage) <= 1)
            {
                if (last != 0 && p - last > 1) yield return 0;
                yield return p;
                last = p;
            }
        }
    }
}

public sealed record BreadcrumbItem(string Label, string? Url = null);

public sealed record ModalViewModel(
    string Id,
    string Title,
    string? Subtitle = null);




public sealed record StatCardViewModel(
    string Label,
    string Value,
    string? Subtext = null);

/// <summary>The "new course" window in the admin panel and the courses page (one copy).</summary>
public sealed record AdminNewCourseDialogViewModel(
    string DialogId,
    IReadOnlyList<CategoryHierarchyDto> Categories,
    IReadOnlyList<InstructorCardDto> Instructors);
