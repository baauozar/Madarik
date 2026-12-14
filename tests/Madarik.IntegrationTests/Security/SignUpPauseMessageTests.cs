using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// C2: when the hourly cap on unconfirmed accounts is reached, the register form says sign-up is paused and for how many
/// minutes (rounded up), with the Arabic noun form that fits the number.
/// </summary>
public sealed class SignUpPauseMessageTests
{
    [Theory]
    [InlineData(0, "many")]
    [InlineData(1, "one")]
    [InlineData(2, "two")]
    [InlineData(3, "few")]
    [InlineData(10, "few")]
    [InlineData(11, "many")]
    [InlineData(60, "many")]
    [InlineData(99, "many")]
    [InlineData(100, "many")]
    [InlineData(101, "many")]
    [InlineData(102, "many")]
    [InlineData(103, "few")]
    [InlineData(110, "few")]
    [InlineData(111, "many")]
    [InlineData(1005, "few")]
    public void ArabicPlural_PicksOneTwoFewOrManyByTheCount(int count, string expected)
        => Assert.Equal(expected, ArabicPlural.Pick(count, "one", "two", "few", "many"));

    [Theory]
    [InlineData(1, "AccountRegister_PausedOne", 1)]
    [InlineData(60, "AccountRegister_PausedOne", 1)]
    [InlineData(61, "AccountRegister_PausedTwo", 2)]
    [InlineData(120, "AccountRegister_PausedTwo", 2)]
    [InlineData(121, "AccountRegister_PausedFew", 3)]
    [InlineData(600, "AccountRegister_PausedFew", 10)]
    [InlineData(601, "AccountRegister_PausedMany", 11)]
    [InlineData(40 * 60, "AccountRegister_PausedMany", 40)]
    [InlineData(3600, "AccountRegister_PausedMany", 60)]
    public void RegistrationPaused_ShowsTheMinutesRoundedUpWithTheMatchingKey(int seconds, string key, int minutes)
        => Assert.Equal((key, minutes), RegistrationController.PausedMessageFor(seconds));

    [Theory]
    [InlineData("SharedResource.ar.resx")]
    [InlineData("SharedResource.en.resx")]
    public void RegistrationPausedKeys_ExistAndOnlyFewAndManyTakeTheNumber(string file)
    {
        var text = RepoPaths.LoadResx(file).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

        Assert.DoesNotContain("{0}", text["AccountRegister_PausedOne"], StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", text["AccountRegister_PausedTwo"], StringComparison.Ordinal);
        Assert.Contains("{0}", text["AccountRegister_PausedFew"], StringComparison.Ordinal);
        Assert.Contains("{0}", text["AccountRegister_PausedMany"], StringComparison.Ordinal);
    }
}
