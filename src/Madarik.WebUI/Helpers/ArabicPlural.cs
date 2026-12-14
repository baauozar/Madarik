namespace Madarik.WebUI.Helpers;

/// <summary>
/// Picks the text for a counted noun. Arabic needs a different noun form for 1, 2, 3 to 10 and 11 or more (دقيقة واحدة،
/// دقيقتين، 3 دقائق، 11 دقيقة), so such a message has four resource keys; English uses the same four keys to stay in step.
/// Above 100 the form follows the last two digits (103 دورات، 111 دورة), and 0 takes the "many" form (0 دورة).
/// The browser twin is Scripts/plural.js (live catalogue count); change both together; the node test and the C# test both read Scripts/tests/plural-cases.json.
/// </summary>
public static class ArabicPlural
{
    public static T Pick<T>(int count, T one, T two, T few, T many) => Madarik.Domain.Common.ArabicCount.Pick(count, one, two, few, many);

    /// <summary>Text forms: 0 and whole hundreds drop the tanween of the "many" text (ArabicCount.Pick for strings).</summary>
    public static string Pick(int count, string one, string two, string few, string many) => Madarik.Domain.Common.ArabicCount.Pick(count, one, two, few, many);
}
