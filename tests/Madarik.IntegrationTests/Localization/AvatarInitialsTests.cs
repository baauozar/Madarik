using System.Globalization;
using Madarik.WebUI.TagHelpers;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// A person without a photo is drawn with the first letters of the first and last names. Audit item 17: «عبدالله بن
/// محمد» drew «ع ب» from «بن»; particles, the article «ال», harakat and tatweel never give the letter, and «عبد» with
/// the word after it is one name.
/// </summary>
public sealed class AvatarInitialsTests
{
    private const string J = AvatarTagHelper.ArabicJoiner;

    private static string InitialsInEnglish(string name)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("en");
        try { return AvatarTagHelper.InitialsOf(name); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }

    [Theory]
    [InlineData("سامي الخطيب", "س" + J + "خ")]
    [InlineData("لينا الحداد", "ل" + J + "ح")]
    [InlineData("د. طارق المنصور", "ط" + J + "م")]
    [InlineData("Laila Haddad", "LH")]
    [InlineData("Reem Al-Otaibi", "RO")]
    [InlineData("Dr. Omar al-Farsi", "OF")]
    [InlineData("Omar Al-Farsi", "OF")]
    [InlineData("سارة", "س")]
    public void InitialsOf_TakeTwoLetters_WithoutTheArticleOfTheSurname(string name, string expected)
        => Assert.Equal(expected, InitialsInEnglish(name));

    [Theory]
    [InlineData("عبدالله بن محمد", "ع" + J + "م")]
    [InlineData("فاطمة بنت أحمد", "ف" + J + "أ")]
    [InlineData("خالد ابن الوليد", "خ" + J + "و")]
    [InlineData("محمد آل سعود", "م" + J + "س")]
    [InlineData("علي أبو بكر", "ع" + J + "ب")]
    [InlineData("سامي ال خطيب", "س" + J + "خ")]
    [InlineData("أحمد علي الحسن", "أ" + J + "ح")]
    [InlineData("  سامي   الخطيب  ", "س" + J + "خ")]
    [InlineData("  سارة  ", "س")]
    [InlineData("محمد بن", "م")]
    [InlineData("Ludwig van Beethoven", "LB")]
    [InlineData("Khalid ibn Walid", "KW")]
    [InlineData("Omar al Farsi", "OF")]
    [InlineData("Mohammed El-Amin", "MA")]
    [InlineData("Dr. Ahmed bin Saleh", "AS")]
    [InlineData("Ahmed Ali Hassan", "AH")]
    [InlineData("Laila \t Haddad", "LH")]
    [InlineData("Lina", "L")]
    [InlineData("Omar -", "O")]
    [InlineData("Ahmed الخطيب", "A" + J + "خ")]
    [InlineData("سامي Haddad", "س" + J + "H")]
    [InlineData("Jean-Paul Sartre", "JS")]
    [InlineData("\U0001D400da Lovelace", "\U0001D400L")]
    public void InitialsOf_SkipNameParticles_AndTakeTheLastMeaningfulName(string name, string expected)
        => Assert.Equal(expected, InitialsInEnglish(name));

    [Theory]
    [InlineData("عبد الله", "ع")]
    [InlineData("محمد عبد الله", "م" + J + "ع")]
    [InlineData("عبد الله محمد", "ع" + J + "م")]
    [InlineData("عبد الرحمن بن خالد", "ع" + J + "خ")]
    [InlineData("سامي عبد الرحمن", "س" + J + "ع")]
    public void Abd_AndTheWordAfterIt_AreOneName(string name, string expected)
        => Assert.Equal(expected, InitialsInEnglish(name));

    [Theory]
    [InlineData("عبدالله بنْ محمد", "ع" + J + "م")]
    [InlineData("خالد ابـن الوليد", "خ" + J + "و")]
    [InlineData("سامي اَلخطيب", "س" + J + "خ")]
    [InlineData("سامي الخـطيب", "س" + J + "خ")]
    [InlineData("عَبد الله", "ع")]
    [InlineData("\u0640سارة \u0640الخطيب", "س" + J + "خ")]
    public void HarakatAndTatweel_DoNotChangeTheLetters(string name, string expected)
        => Assert.Equal(expected, InitialsInEnglish(name));

    [Theory]
    [InlineData("سامي الياس", "س" + J + "ا")]
    [InlineData("سامي إلياس", "س" + J + "إ")]
    [InlineData("مريم الاء", "م" + J + "ا")]
    [InlineData("مريم آلاء", "م" + J + "آ")]
    [InlineData("سارة الهام", "س" + J + "ا")]
    [InlineData("سارة إلهام", "س" + J + "إ")]
    [InlineData("الياس خوري", "ا" + J + "خ")]
    public void NamesWhoseAlIsPartOfTheName_KeepTheirFirstLetter(string name, string expected)
        => Assert.Equal(expected, InitialsInEnglish(name));

    [Theory]
    [InlineData("\u0640سارة", "س")]
    [InlineData("\u0640", "?")]
    public void ALeadingTatweel_IsNeverTheInitial(string name, string expected)
    {
        Assert.Equal(expected, AvatarTagHelper.InitialOf(name));
        Assert.Equal(expected, InitialsInEnglish(name));
    }
}
