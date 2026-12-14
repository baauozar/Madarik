using System.Text.RegularExpressions;

namespace Madarik.Domain.Common;

/// <summary>
/// The Arabic counted-noun rule in one place: a different noun form for 1, 2, 3 to 10 and 11 or more ("ساعة واحدة", "ساعتان",
/// "3 ساعات", "11 ساعة"). Above 100 the form follows the last two digits ("103 ساعات", "111 ساعة"). The "many" form of an
/// accusative noun carries tanween for 11 to 99 ("11 درساً"); 0 and whole hundreds (100, 200, 1000) take the bare noun
/// ("100 درس", "0 درس"), so for those the tanween after the number is dropped.
/// The WebUI's ArabicPlural (resx keys) and messages built in the Application layer both use it; the browser twin is
/// Scripts/plural.js, and both tests read Scripts/tests/plural-cases.json.
/// </summary>
public static partial class ArabicCount
{
    public static T Pick<T>(int count, T one, T two, T few, T many) => count switch
    {
        1 => one,
        2 => two,
        _ when Math.Abs(count % 100) is >= 3 and <= 10 => few,
        _ => many
    };

    /// <summary>The text for this count; for 0 and whole hundreds the "many" text loses its tanween («100 درس»).</summary>
    public static string Pick(int count, string one, string two, string few, string many)
        => Pick<string>(count, one, two, few, TakesTheBareNoun(count) ? WithoutTanween(many) : many);

    /// <summary>0 and whole hundreds: «0 درس», «100 درس», «1000 درس» (genitive, no tanween).</summary>
    public static bool TakesTheBareNoun(int count) => count == 0 || Math.Abs(count % 100) == 0;

    /// <summary>The noun right after the number (or after {0}) without its tanween: «{0} درساً» becomes «{0} درس».</summary>
    public static string WithoutTanween(string many) => TanweenAfterTheNumber().Replace(many, "$1");

    /// <summary>
    /// "1 hour" / "5 hours" after a preposition: "ساعة واحدة" / "ساعتين" / "5 ساعات" / "11 ساعة" (for example "بعد ساعتين"). The dual is in
    /// the genitive; a subject (for example "المدة ساعتان") needs the nominative and its own call.
    /// </summary>
    public static (string En, string Ar) HoursAfterPreposition(int count) => (
        count == 1 ? "1 hour" : $"{count} hours",
        Pick(count, "ساعة واحدة", "ساعتين", $"{count} ساعات", $"{count} ساعة"));

    [GeneratedRegex(@"((?:\{0\}|\d+)\s+[؀-ۿ]+?)(?:اً|ًا)(?=[\s،.]|$)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TanweenAfterTheNumber();
}
