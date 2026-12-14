using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Madarik.Application.Features.Account;
using Madarik.WebUI.Models.Account;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The sign-up form asked for the full name twice (English and Arabic) although the command already treated Arabic as
/// optional. It now asks once; the form and the command validator share one pair of bounds.
/// </summary>
public sealed class SignUpAsksForOneNameTests
{
    private static RegisterAccountCommand Command(string name)
        => new("sara@example.test", "a-long-enough-password-1", name, null, null, "https://academy.test", true);

    [Theory]
    [InlineData("س", false)]
    [InlineData("سارة", true)]
    [InlineData("Sara Ali", true)]
    public void TheCommand_TakesOneNameOfTwoTo100Characters(string name, bool valid)
        => Assert.Equal(valid, new RegisterAccountCommandValidator().Validate(Command(name)).IsValid);

    [Fact]
    public void TheCommand_RefusesANameLongerThan100()
        => Assert.False(new RegisterAccountCommandValidator().Validate(Command(new string('a', 101))).IsValid);

    [Fact]
    public void TheFormAndTheValidator_ShareTheBounds()
    {
        var length = typeof(RegisterViewModel).GetProperty(nameof(RegisterViewModel.FullName))!.GetCustomAttribute<StringLengthAttribute>()!;

        Assert.Equal(RegisterNameRules.MinLength, length.MinimumLength);
        Assert.Equal(RegisterNameRules.MaxLength, length.MaximumLength);
        Assert.Null(typeof(RegisterViewModel).GetProperty("FullNameEn"));
        Assert.Null(typeof(RegisterViewModel).GetProperty("FullNameAr"));
    }
}
