using System.Globalization;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The four localized forms of a counted phrase ("{0}" holds the number; the one and two forms may leave it out), for a
/// view that prints the text for a count and also hands all four to a script (data-one, data-two, data-few, data-many)
/// that picks the same way (<see cref="ArabicPlural"/>).
/// </summary>
public sealed record CountedText(string One, string Two, string Few, string Many)
{
    /// <summary>The catalogue's course count (CoursesIndex_Count*): دورة واحدة، دورتان، 5 دورات، 11 دورة.</summary>
    public static CountedText Courses(IStringLocalizer localizer) => new(
        localizer["CoursesIndex_CountOne"],
        localizer["CoursesIndex_CountTwo"],
        localizer["CoursesIndex_CountFew"],
        localizer["CoursesIndex_CountMany"]);

    /// <summary>The four keys <paramref name="prefix"/>One, Two, Few and Many (Count_Lessons, Count_Sections, ...).</summary>
    public static CountedText Of(IStringLocalizer localizer, string prefix) => new(
        localizer[prefix + "One"], localizer[prefix + "Two"], localizer[prefix + "Few"], localizer[prefix + "Many"]);

    /// <summary>The form for this count with the number filled in.</summary>
    public string For(int count) => string.Format(CultureInfo.CurrentCulture, ArabicPlural.Pick(count, One, Two, Few, Many), count);
}
