using System.Globalization;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Madarik.WebUI.TagHelpers;

/// <summary>
/// Person photo with an initial-letter fallback: <c>&lt;avatar src="@url" name="@name" class="person__photo" width="72" height="72" /&gt;</c>.
/// A missing photo renders the first letter of the name (Arabic or Latin) in a tokenised circle/box instead of a
/// generic picture, so the page works in light and dark and in both languages. "No photo" is stored as null
/// (migration NullableAvatarUrls); the old default path is still treated as missing, and this is the only place in
/// the code that knows it (DefaultAvatarPath_AppearsOnlyInTheAvatarTagHelper).
/// </summary>
[HtmlTargetElement("avatar", TagStructure = TagStructure.WithoutEndTag)]
public sealed class AvatarTagHelper : TagHelper
{
    private const string LegacyDefault = "/img/avatars/default-avatar.svg";
    private const char Tatweel = '\u0640';

    // A zero-width joiner and a thin space between Arabic initials (see InitialsOf).
    internal const string ArabicJoiner = "\u200D\u2009";

    // Words that join a name without being one: «عبدالله بن محمد» is «ع م», not «ع ب»; "Ludwig van Beethoven" is "LB".
    private static readonly HashSet<string> NameParticles = new(StringComparer.OrdinalIgnoreCase)
    {
        "بن", "ابن", "إبن", "بنت", "أبو", "ابو", "أبي", "ابي", "أم", "ام", "آل", "ال",
        "bin", "ibn", "bint", "al", "el", "de", "del", "da", "dos", "van", "von", "der", "den"
    };

    // Common names whose «ال» is part of the name, not the article: «الياس» keeps its «ا». The hamza spellings
    // (إلياس, آلاء, إلهام) never match the article, so only the bare spellings are listed. Kept short on purpose:
    // a name missing here only draws its second letter, it never breaks the page.
    private static readonly HashSet<string> NamesStartingWithAl = new(StringComparer.Ordinal) { "الياس", "الاء", "الهام" };

    public string? Src { get; set; }
    public string? Name { get; set; }
    public string? Class { get; set; }
    public string? Width { get; set; }
    public string? Height { get; set; }

    /// <summary>"" (decorative, default) or the accessible name for the photo.</summary>
    public string? Alt { get; set; }

    public string? Loading { get; set; }

    public string? FetchPriority { get; set; }

    /// <summary>2 (the default) draws the first letters of the first and last names; 1 draws one.</summary>
    public int Letters { get; set; } = 2;

    /// <summary>
    /// The first letter of the first name (after a leading title) and of the last word that is not a particle such as
    /// «بن» or "van": «لينا الحداد» draws «لح», «عبدالله بن محمد» draws «عم». A single name draws one letter.
    /// «عبد» and the word after it are one name, like the joined spelling: «محمد عبد الله» draws «م ع».
    /// </summary>
    public static string InitialsOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var words = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(Bare).Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return "?";
        while (words.Count > 1 && words[0].EndsWith('.')) words.RemoveAt(0);
        for (var i = 0; i < words.Count - 1; i++)
        {
            if (words[i] != "عبد") continue;
            words[i] += words[i + 1];
            words.RemoveAt(i + 1);
        }
        var last = words.Skip(1).LastOrDefault(w => !NameParticles.Contains(w) && w.EnumerateRunes().Any(System.Text.Rune.IsLetter));
        var letters = new List<string> { InitialOf(words[0]) };
        if (last is not null) letters.Add(InitialOf(WithoutArticle(last)));
        // Latin letters sit together («RO»). Arabic ones get a joiner, so the first takes its initial form (an isolated
        // «ه» reads like «٥»), and a thin space, so it does not join the second into a word («يد», «هم»).
        var arabic = letters.Any(l => l.Any(c => c is >= '\u0600' and <= '\u06FF'));
        return string.Join(arabic ? ArabicJoiner : "", letters);
    }

    // Harakat and tatweel do not change a word: «بنْ» and «ابـن» are particles, «اَلخطيب» has the article.
    private static string Bare(string word) =>
        string.Concat(word.Where(c => c != Tatweel && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    // «سامي الخطيب» is «س خ», not «س ا»: the attached article «ال» (and "Al-"/"El-") is not the surname's letter.
    private static string WithoutArticle(string word) =>
        word.Length > 2 && word.StartsWith("ال", StringComparison.Ordinal) && !NamesStartingWithAl.Contains(word) ? word[2..]
        : word.Length > 3 && (word.StartsWith("Al-", StringComparison.OrdinalIgnoreCase) || word.StartsWith("El-", StringComparison.OrdinalIgnoreCase)) ? word[3..]
        : word;

    public static bool IsPlaceholder(string? src) =>
        string.IsNullOrWhiteSpace(src) || src.EndsWith(LegacyDefault, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The first letter of the name, after a leading title such as «د.», «م.», "Dr." or "Eng.": every doctor was drawn as «د».
    /// </summary>
    public static string InitialOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var words = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var first = 0;
        while (first < words.Length - 1 && words[first].EndsWith('.')) first++;
        foreach (var rune in string.Join(' ', words[first..]).EnumerateRunes())
        {
            // Tatweel is a letter to Unicode but only stretches the line: «ـسارة» is «س».
            if (System.Text.Rune.IsLetterOrDigit(rune) && rune.Value != Tatweel)
                return rune.ToString().ToUpper(CultureInfo.CurrentUICulture);
        }
        return "?";
    }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (IsPlaceholder(Src))
        {
            output.TagName = "span";
            output.TagMode = TagMode.StartTagAndEndTag;
            output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(Class) ? "avatar-initial" : Class.Trim() + " avatar-initial");
            if (string.IsNullOrEmpty(Alt)) output.Attributes.SetAttribute("aria-hidden", "true");
            else
            {
                output.Attributes.SetAttribute("role", "img");
                output.Attributes.SetAttribute("aria-label", Alt);
            }
            output.Content.SetContent(Letters >= 2 ? InitialsOf(Name) : InitialOf(Name));
            return;
        }

        output.TagName = "img";
        output.TagMode = TagMode.SelfClosing;
        output.Attributes.SetAttribute("src", Src);
        output.Attributes.SetAttribute("alt", Alt ?? "");
        if (!string.IsNullOrWhiteSpace(Class)) output.Attributes.SetAttribute("class", Class.Trim());
        if (Width is not null) output.Attributes.SetAttribute("width", Width);
        if (Height is not null) output.Attributes.SetAttribute("height", Height);
        if (FetchPriority is not null) output.Attributes.SetAttribute("fetchpriority", FetchPriority);
        if (Loading is not null)
        {
            output.Attributes.SetAttribute("loading", Loading);
            output.Attributes.SetAttribute("decoding", "async");
        }
        else if (FetchPriority is not null) output.Attributes.SetAttribute("decoding", "async");
    }
}
