using FluentValidation;
using FluentValidation.Results;
using Madarik.Application;
using Madarik.Application.Common.Behaviors;
using Madarik.Application.Features.Account;
using Madarik.Application.Features.Student;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Approving a teaching application copies its title and bios into the public instructor profile, and the admin cannot see
/// hidden direction marks while reviewing. The application is only ever created through these two validators, so refusing
/// the marks here means approval can never publish one (R5-SEC-01).
/// </summary>
public sealed class TeachingApplicationRefusesBidiControlsTests
{
    private const string Plain = "Engineer";
    private static readonly string Override = $"Soft{(char)0x202E}ware";

    private static IEnumerable<(string Field, Func<string, ValidationResult> Validate)> Fields()
    {
        yield return ("TitleEn", t => SignUp(new(t, null, Plain, null)));
        yield return ("TitleAr", t => SignUp(new(Plain, t, Plain, null)));
        yield return ("BioEn", t => SignUp(new(Plain, null, t, null)));
        yield return ("BioAr", t => SignUp(new(Plain, null, Plain, t)));
        yield return ("TitleEn", t => Reapply(new(t, null, Plain, null)));
        yield return ("TitleAr", t => Reapply(new(Plain, t, Plain, null)));
        yield return ("BioEn", t => Reapply(new(Plain, null, t, null)));
        yield return ("BioAr", t => Reapply(new(Plain, null, Plain, t)));
    }

    private static ValidationResult SignUp(TeachingApplicationInput input)
        => new RegisterAccountCommandValidator().Validate(new RegisterAccountCommand(
            "sara@example.test", "a-long-enough-password-1", "Sara Ali", null, input, "https://academy.test", true));

    private static ValidationResult Reapply(TeachingApplicationInput i)
        => new ReapplyToTeachCommandValidator().Validate(new ReapplyToTeachCommand(i.TitleEn, i.TitleAr, i.BioEn, i.BioAr));

    [Theory]
    [InlineData(0x202E)]
    [InlineData(0x2067)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x061C)]
    public void TeachingApplicationTitleWithBidiOverride_IsRefused(int control)
    {
        var text = $"Soft{(char)control}ware";

        foreach (var (field, validate) in Fields())
            Assert.Contains(validate(text).Errors, e => e.ErrorCode == "Val_TextBidiControls" && e.PropertyName.EndsWith(field, StringComparison.Ordinal));
    }

    // The two commands' validators are registered by AddApplicationServices and the real validation behaviour runs them:
    // the handler (and so the save) is never reached. This is the registration and behaviour, not the full Mediator host.
    [Fact]
    public async Task SignUpWithBidiOverrideTitle_IsStoppedByTheRegisteredValidationBehaviour()
    {
        using var provider = new ServiceCollection().AddApplicationServices().BuildServiceProvider();
        var behaviour = new ValidationPipelineBehavior<RegisterAccountCommand, RegisterAccountResult>(
            provider.GetServices<IValidator<RegisterAccountCommand>>());
        var command = new RegisterAccountCommand(
            "sara@example.test", "a-long-enough-password-1", "Sara Ali", null,
            new TeachingApplicationInput(Override, null, Plain, null), "https://academy.test", true);
        var handlerRan = false;

        var thrown = await Assert.ThrowsAsync<Madarik.Application.Common.Exceptions.ValidationException>(async () => await behaviour.Handle(command, default, (_, _) =>
        {
            handlerRan = true;
            return ValueTask.FromResult(new RegisterAccountResult(true, "", true, []));
        }));

        Assert.Contains(thrown.Errors.SelectMany(e => e.Value), m => !string.IsNullOrEmpty(m));
        Assert.False(handlerRan);
    }

    [Fact]
    public async Task ReapplyWithBidiOverrideTitle_IsStoppedByTheRegisteredValidationBehaviour()
    {
        using var provider = new ServiceCollection().AddApplicationServices().BuildServiceProvider();
        var behaviour = new ValidationPipelineBehavior<ReapplyToTeachCommand, bool>(provider.GetServices<IValidator<ReapplyToTeachCommand>>());
        var handlerRan = false;

        await Assert.ThrowsAsync<Madarik.Application.Common.Exceptions.ValidationException>(async () => await behaviour.Handle(
            new ReapplyToTeachCommand(Override, null, Plain, null), default, (_, _) =>
            {
                handlerRan = true;
                return ValueTask.FromResult(true);
            }));

        Assert.False(handlerRan);
    }

    [Theory]
    [InlineData("Software engineer")]
    [InlineData("مهندسة برمجيات")]
    public void TeachingApplicationTextWithoutBidiControls_IsAccepted(string text)
        => Assert.All(Fields(), f => Assert.DoesNotContain(f.Validate(text).Errors, e => e.ErrorCode == "Val_TextBidiControls"));
}
