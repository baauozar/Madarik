using Madarik.Domain.Common;

namespace Madarik.WebUI.Formatting;

/// <summary>
/// Localised course length ("2 hr 30 min" / «ساعتان و30 دقيقة»). The DTOs' FormattedTotalLength is English-only,
/// so views and the catalog JSON build the text from the resx keys instead. Each part takes the Arabic counted form
/// (Duration_Hours{One,Two,Few,Many}): it used to print «8 ساعة».
/// </summary>
public static class DurationFormatter
{
    public static string Format(int totalMinutes, Func<string, object[], string> text)
    {
        var minutes = Math.Max(0, totalMinutes);
        var h = minutes / 60;
        var m = minutes % 60;
        string Part(string prefix, int count) => text(prefix + ArabicCount.Pick(count, "One", "Two", "Few", "Many"), [count]);

        if (h > 0 && m > 0) return text("Duration_HoursMinutes", [Part("Duration_Hours", h), Part("Duration_Minutes", m)]);
        if (h > 0) return Part("Duration_Hours", h);
        return Part("Duration_Minutes", m);
    }
}
