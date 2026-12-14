using Madarik.Application.Common.Behaviors;
using Madarik.Application.Features.Account;
using Mediator;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>The sanitizer used to trim spaces and remove "javascript:" from passwords before saving them, so the owner could not sign in with what they typed.</summary>
public sealed class InputSanitizationTests
{
    private static async Task<RegisterAccountCommand> RunAsync(RegisterAccountCommand command)
    {
        RegisterAccountCommand? seen = null;
        var behavior = new InputSanitizationPipelineBehavior<RegisterAccountCommand, RegisterAccountResult>();
        await behavior.Handle(command, CancellationToken.None, (msg, _) =>
        {
            seen = msg;
            return ValueTask.FromResult(new RegisterAccountResult(true, msg.Email, false, []));
        });
        return seen!;
    }

    [Fact]
    public async Task Password_IsPassedThroughUnchanged()
    {
        const string password = "  javascript:Pa55word!  ";
        var seen = await RunAsync(new RegisterAccountCommand("a@academy.test", password, "Name", null, null, "https://academy.test", true));
        Assert.Equal(password, seen.Password);
    }

    [Fact]
    public async Task OrdinaryText_IsStillCleaned()
    {
        var seen = await RunAsync(new RegisterAccountCommand("a@academy.test", "Pa55word!", "  <script>x()</script>Sara  ", null, null, "https://academy.test", true));
        Assert.Equal("Sara", seen.FullNameEn);
    }

    [Fact]
    public async Task ArabicIndicDigits_BecomeWesternDigits_ButPasswordsKeepTheirs()
    {
        var seen = await RunAsync(new RegisterAccountCommand("a@academy.test", "١٢٣Pass!", "Sara", "دورة ٣ ۴", null, "https://academy.test", true));
        Assert.Equal("دورة 3 4", seen.FullNameAr);
        Assert.Equal("١٢٣Pass!", seen.Password);
    }

    /// <summary>
    /// SEC-10: the owner's name on an activating reset sat in a nested record the sanitizer never reached, so it kept
    /// Arabic-Indic digits and script blocks that the same name typed at sign-up loses.
    /// </summary>
    [Fact]
    public async Task TheNameOnAnActivatingReset_IsCleanedLikeTheSignUpName()
    {
        const string typed = "  <script>x()</script>سارة ٣  ";
        var signUp = await RunAsync(new RegisterAccountCommand("a@academy.test", "Pa55word!", "Sara", typed, null, "https://academy.test", true));

        ResetPasswordCommand? seen = null;
        var behavior = new InputSanitizationPipelineBehavior<ResetPasswordCommand, Madarik.Application.Common.Interfaces.IdentityOperationResult>();
        await behavior.Handle(new ResetPasswordCommand("a@academy.test", "  code١  ", "١٢٣Pass!") { FullName = typed, AcceptedTerms = true },
            CancellationToken.None, (msg, _) =>
            {
                seen = msg;
                return ValueTask.FromResult(Madarik.Application.Common.Interfaces.IdentityOperationResult.Success("id"));
            });

        Assert.Equal("سارة 3", seen!.FullName);
        Assert.Equal(signUp.FullNameAr, seen.FullName);
        Assert.Equal(("  code١  ", "١٢٣Pass!"), (seen.Code, seen.NewPassword));
    }

    [Fact]
    public async Task ANoBreakSpaceInsideText_IsKept()
    {
        // The copy keeps «و» and the Latin word after it together with U+00A0; only the ends are trimmed.
        var seen = await RunAsync(new RegisterAccountCommand("a@academy.test", "Pa55word!", "Sara", "Git و\u00A0GitHub", null, "https://academy.test", true));
        Assert.Equal("Git و\u00A0GitHub", seen.FullNameAr);
    }

    // A message used only here: every name part the sanitizer must leave alone, next to one field it cleans.
    public sealed record SensitiveFieldsProbe(string Note, string Code, string ResetToken, string ClientSecret, string SigningKey) : IMessage;

    [Fact]
    public async Task CodesTokensSecretsAndKeys_AreLeftExactlyAsTyped()
    {
        const string raw = "  javascript:١٢٣  ";
        SensitiveFieldsProbe? seen = null;
        var behavior = new InputSanitizationPipelineBehavior<SensitiveFieldsProbe, bool>();
        await behavior.Handle(new SensitiveFieldsProbe(raw, raw, raw, raw, raw), CancellationToken.None, (msg, _) =>
        {
            seen = msg;
            return ValueTask.FromResult(true);
        });

        Assert.Equal("123", seen!.Note);   // the ordinary field is still cleaned
        Assert.Equal((raw, raw, raw, raw), (seen.Code, seen.ResetToken, seen.ClientSecret, seen.SigningKey));
    }
}
