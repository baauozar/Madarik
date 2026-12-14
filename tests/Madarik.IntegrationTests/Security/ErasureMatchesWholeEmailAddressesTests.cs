using Madarik.Domain.Common;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Account erasure used a plain "contains" on the email, so erasing smith@corp.com also scrubbed rows that named
/// jsmith@corp.com or smith@corp.com.au. A row counts only where the whole address stands in the text.
/// </summary>
public sealed class ErasureMatchesWholeEmailAddressesTests
{
    private const string Email = "smith@corp.com";

    [Theory]
    [InlineData("Granted role to smith@corp.com")]
    [InlineData("Granted role to smith@corp.com.")]
    [InlineData("Locked account SMITH@CORP.COM, by admin")]
    [InlineData("Email=smith@corp.com")]
    [InlineData("<smith@corp.com>")]
    [InlineData("first jsmith@corp.com then smith@corp.com")]
    public void TheWholeAddress_IsAMention(string text)
        => Assert.True(EmailMention.Contains(text, Email));

    [Theory]
    [InlineData("Granted role to jsmith@corp.com")]
    [InlineData("Granted role to j.smith@corp.com")]
    [InlineData("Granted role to smith@corp.com.au")]
    [InlineData("Granted role to smith@corp.community")]
    [InlineData("Granted role to smith@corp.com-mail.net")]
    [InlineData("")]
    [InlineData(null)]
    public void AnotherAddressThatContainsIt_IsNot(string? text)
        => Assert.False(EmailMention.Contains(text, Email));
}
