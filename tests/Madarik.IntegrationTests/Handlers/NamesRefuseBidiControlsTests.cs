using FluentValidation.Results;
using Madarik.Application.Features.Account;
using Madarik.Application.Features.Blog.Commands.CreateBlogComment;
using Madarik.Application.Features.Instructors.Commands.CreateInstructor;
using Madarik.Application.Features.Instructors.Commands.UpdateInstructor;
using Madarik.Application.Features.Instructors.Profile;
using Madarik.Application.Features.LeadsAndContact.Commands.CreateContactMessage;
using Madarik.Application.Features.Student;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// A name is shown inside sentences, lists and emails; a bidi override or isolate character in it (U+202A-U+202E,
/// U+2066-U+2069) or a direction mark (U+200E, U+200F, U+061C) could reverse or move the text around it. Every form that sets a person's name refuses them (SEC-04),
/// the public contact and blog comment forms included.
/// </summary>
public sealed class NamesRefuseBidiControlsTests
{
    private const string Bio = "Builds web applications and teaches them step by step.";

    private static IEnumerable<Func<string, ValidationResult>> Validators()
    {
        yield return n => new RegisterAccountCommandValidator().Validate(
            new RegisterAccountCommand("sara@example.test", "a-long-enough-password-1", n, null, null, "https://academy.test", true));
        yield return n => new RegisterAccountCommandValidator().Validate(
            new RegisterAccountCommand("sara@example.test", "a-long-enough-password-1", "Sara Ali", n, null, "https://academy.test", true));
        yield return n => new UpdateMyNameCommandValidator().Validate(new UpdateMyNameCommand(n, "سارة"));
        yield return n => new UpdateMyNameCommandValidator().Validate(new UpdateMyNameCommand("Sara", n));
        yield return n => new SaveMyInstructorProfileCommandValidator().Validate(
            new SaveMyInstructorProfileCommand(n, n, "Engineer", "مهندسة", Bio, Bio, "", "", null, null));
        yield return n => new CreateInstructorCommandValidator().Validate(
            new CreateInstructorCommand(n, n, "Engineer", "مهندسة", Bio, Bio, "", "", null));
        yield return n => new UpdateInstructorCommandValidator().Validate(
            new UpdateInstructorCommand(Guid.NewGuid(), n, n, "Engineer", "مهندسة", Bio, Bio, "", "", null, null));
        // Public forms whose name the admin reads in the inbox and the comment moderation list.
        yield return n => new CreateContactMessageCommandValidator().Validate(
            new CreateContactMessageCommand(n, "", "sara@example.test", "A question", "When does the next course start?"));
        yield return n => new CreateBlogCommentCommandValidator().Validate(
            new CreateBlogCommentCommand(Guid.NewGuid(), n, "sara@example.test", "Thank you for the article.", null));
    }

    [Theory]
    [InlineData(0x202A)]
    [InlineData(0x202B)]
    [InlineData(0x202C)]
    [InlineData(0x202D)]
    [InlineData(0x202E)]
    [InlineData(0x2066)]
    [InlineData(0x2067)]
    [InlineData(0x2068)]
    [InlineData(0x2069)]
    // SEC-17: the invisible direction marks LRM, RLM and ALM move the text around them too.
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x061C)]
    public void NamesWithBidiOverrideCharacters_AreRefused(int control)
    {
        var name = $"Sara{(char)control}Ali";

        Assert.All(Validators(), validate =>
            Assert.Contains(validate(name).Errors, e => e.ErrorCode == "Val_NameBidiControls"));
    }

    // ─── SEC-10: the title and the bios sit beside the name on the same pages, so they refuse the same characters ───

    private static readonly string Override = ((char)0x202E).ToString();   // right-to-left override

    /// <summary>The six free-text fields of an instructor profile, one at a time holding <paramref name="text"/>.</summary>
    private static IEnumerable<(string Field, string[] Values)> ProfileTexts(string text)
    {
        string[] plain = ["Engineer", "مهندسة", Bio, Bio, "Full biography.", "نبذة كاملة."];
        string[] fields = ["TitleEn", "TitleAr", "BioSummaryEn", "BioSummaryAr", "BioFullEn", "BioFullAr"];
        for (var i = 0; i < fields.Length; i++)
        {
            var values = (string[])plain.Clone();
            values[i] = values[i][..4] + text + values[i][4..];
            yield return (fields[i], values);
        }
    }

    [Fact]
    public void ProposedTitleWithBidiOverride_IsRefused()
    {
        foreach (var (field, v) in ProfileTexts(Override))
        {
            var result = new SaveMyInstructorProfileCommandValidator().Validate(
                new SaveMyInstructorProfileCommand("Sara", "سارة", v[0], v[1], v[2], v[3], v[4], v[5], null, null));
            Assert.Contains(result.Errors, e => e.PropertyName == field && e.ErrorCode == "Val_TextBidiControls");
        }
    }

    [Theory]
    [InlineData(0x200E)]   // left-to-right mark
    [InlineData(0x200F)]   // right-to-left mark
    [InlineData(0x061C)]   // Arabic letter mark
    public void ProposedTitleAndBiosWithADirectionMark_AreRefused(int mark)
    {
        foreach (var (field, v) in ProfileTexts(((char)mark).ToString()))
        {
            var proposed = new SaveMyInstructorProfileCommandValidator().Validate(
                new SaveMyInstructorProfileCommand("Sara", "سارة", v[0], v[1], v[2], v[3], v[4], v[5], null, null));
            Assert.Contains(proposed.Errors, e => e.PropertyName == field && e.ErrorCode == "Val_TextBidiControls");
            var adminEdit = new UpdateInstructorCommandValidator().Validate(
                new UpdateInstructorCommand(Guid.NewGuid(), "Sara", "سارة", v[0], v[1], v[2], v[3], v[4], v[5], null, null));
            Assert.Contains(adminEdit.Errors, e => e.PropertyName == field && e.ErrorCode == "Val_TextBidiControls");
        }
    }

    [Fact]
    public void AdminEditedTitleWithBidiOverride_IsRefused()
    {
        foreach (var (field, v) in ProfileTexts(Override))
        {
            var update = new UpdateInstructorCommandValidator().Validate(
                new UpdateInstructorCommand(Guid.NewGuid(), "Sara", "سارة", v[0], v[1], v[2], v[3], v[4], v[5], null, null));
            Assert.Contains(update.Errors, e => e.PropertyName == field && e.ErrorCode == "Val_TextBidiControls");
            var create = new CreateInstructorCommandValidator().Validate(
                new CreateInstructorCommand("Sara", "سارة", v[0], v[1], v[2], v[3], v[4], v[5], null));
            Assert.Contains(create.Errors, e => e.PropertyName == field && e.ErrorCode == "Val_TextBidiControls");
        }
    }

    [Theory]
    [InlineData(0x200C)]   // zero-width non-joiner
    [InlineData(0x200D)]   // zero-width joiner
    public void ProfileTextsWithAJoiner_PassTheRule(int joiner)
    {
        foreach (var (_, v) in ProfileTexts(((char)joiner).ToString()))
            Assert.True(new SaveMyInstructorProfileCommandValidator().Validate(
                new SaveMyInstructorProfileCommand("Sara", "سارة", v[0], v[1], v[2], v[3], v[4], v[5], null, null)).IsValid);
    }

    [Theory]
    [InlineData("Sara Ali")]
    [InlineData("سارة علي")]
    // Zero-width non-joiner and joiner are ordinary in Persian, Arabic and Indic names; only bidi controls are refused.
    [InlineData("\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645")]
    [InlineData("Sara\u200DAli")]
    public void PlainNames_PassTheRule(string name)
        => Assert.All(Validators(), validate =>
            Assert.DoesNotContain(validate(name).Errors, e => e.ErrorCode == "Val_NameBidiControls"));
}
