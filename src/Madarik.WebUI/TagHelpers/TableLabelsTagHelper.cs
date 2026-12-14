using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// Every body cell of a site table gets its column heading as a label attribute on the server, so the phone layout (the heading
/// before the value) is in the first paint and the script no longer rewrites a hundred cells after load, which cost a second
/// style recalculation. A heading that holds a screen-reader-only label (the actions column) and a cell that already has its own
/// label are left alone. Scripts/shell.js (initTables) stays as the fallback for tables built in the browser.
/// </summary>
[HtmlTargetElement("table")]
public sealed partial class TableLabelsTagHelper : TagHelper
{
    private const string Label = "data-" + "label";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var classes = output.Attributes["class"]?.Value?.ToString() ?? string.Empty;
        var content = (await output.GetChildContentAsync()).GetContent();
        // Only the site's own table component; and only a table that has headings to copy.
        if (!classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("table", StringComparer.Ordinal)
            || !content.Contains("<th", StringComparison.Ordinal))
        {
            output.Content.SetHtmlContent(new HtmlString(content));
            return;
        }

        var document = new HtmlParser().ParseDocument($"<table>{content}</table>");
        var table = document.QuerySelector("table");
        if (table is null)
        {
            output.Content.SetHtmlContent(new HtmlString(content));
            return;
        }

        var heads = table.QuerySelectorAll("thead th")
            .Select(th => th.QuerySelector("[class~=\"sr-only\"]") is not null ? string.Empty : Spaces().Replace(th.TextContent, " ").Trim())
            .ToList();
        var changed = false;
        foreach (var row in table.QuerySelectorAll("tbody tr"))
        {
            var index = 0;
            foreach (var cell in row.Children.Where(c => c.LocalName is "td" or "th"))
            {
                var span = int.TryParse(cell.GetAttribute("colspan"), out var s) && s > 1 ? s : 1;
                if (span == 1 && index < heads.Count && heads[index].Length > 0 && !cell.HasAttribute(Label))
                {
                    cell.SetAttribute(Label, heads[index]);
                    changed = true;
                }
                index += span;
            }
        }
        output.Content.SetHtmlContent(new HtmlString(changed ? table.InnerHtml : content));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
