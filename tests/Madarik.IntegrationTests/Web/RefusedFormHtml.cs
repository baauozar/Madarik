using System.Text.RegularExpressions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>Reads a re-rendered (refused) form: the message in a field's error slot, and ids that must stay unique.</summary>
internal static class RefusedFormHtml
{
    public static string ErrorText(string html, string errId)
    {
        var match = Regex.Match(html, $"id=\"{Regex.Escape(errId)}\">.*?<span data-error-text>(.*?)</span>", RegexOptions.Singleline);
        Assert.True(match.Success, $"no error slot {errId}");
        return match.Groups[1].Value.Trim();
    }

    public static void AssertIdsAreUnique(string html)
    {
        var repeated = Regex.Matches(html, @"\sid=""([^""]+)""").Select(m => m.Groups[1].Value)
            .GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(repeated.Count == 0, "repeated ids: " + string.Join(", ", repeated));
    }
}
