using Madarik.Domain.Common;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Every spelling the database folds to one account is one counter key (a decomposed "é" left behind by a removed ZWJ
/// got a key of its own, and its first attempt opened a new window). Every spelling that lands in one inbox is one mail
/// key; the two never mix, since two accounts can share an inbox.
/// </summary>
public sealed class EmailSpellingsShareOneKeyTests
{
    [Theory]
    [InlineData("jose\u200D\u0301@example.com")]   // a ZWJ between the letter and its accent blocked composition
    [InlineData("jos\u00E9@example.com")]
    [InlineData("JOSE\u0301@EXAMPLE.COM")]
    [InlineData("\u200Bjos\u00E9@example.com\uFEFF")]
    [InlineData("\uFF4Aos\u00E9@example.com")]
    public void SpellingsTheDatabaseFolds_AreOneSignInKey(string spelling)
        => Assert.Equal(TestEmailKeys.Instance.Hash("josé@example.com"), TestEmailKeys.Instance.Hash(spelling));

    [Theory]
    [InlineData("victim+1@gmail.com")]
    [InlineData("v.ictim@gmail.com")]
    [InlineData("Victim@googlemail.com")]
    [InlineData("vic\u200Btim@gmail.com")]
    [InlineData("\uFF56ictim@gmail.com")]
    public void SpellingsThatReachOneInbox_AreOneMailKey(string spelling)
        => Assert.Equal(TestEmailKeys.Instance.HashMailbox("victim@gmail.com"), TestEmailKeys.Instance.HashMailbox(spelling));

    [Fact]
    public void PlusTags_AreSeparateAccountsAtSignIn()
    {
        Assert.NotEqual(TestEmailKeys.Instance.Hash("sara+1@example.com"), TestEmailKeys.Instance.Hash("sara+2@example.com"));
        Assert.NotEqual(TestEmailKeys.Instance.Hash("sara@example.com"), TestEmailKeys.Instance.HashMailbox("sara@example.com"));
    }

    [Fact]
    public void DotsCount_OutsideGmail()
        => Assert.NotEqual(EmailSpelling.Mailbox("s.ara@example.com"), EmailSpelling.Mailbox("sara@example.com"));

    [Theory]
    [InlineData("sara+news@outlook.com", "sara@outlook.com")]
    [InlineData("sara+news@hotmail.com", "sara@hotmail.com")]
    [InlineData("sara+news@live.com", "sara@live.com")]
    [InlineData("sara+news@icloud.com", "sara@icloud.com")]
    [InlineData("sara+news@me.com", "sara@me.com")]
    [InlineData("sara+news@proton.me", "sara@proton.me")]
    [InlineData("sara+news@protonmail.com", "sara@protonmail.com")]
    [InlineData("sara+news@fastmail.com", "sara@fastmail.com")]
    // SEC-08: Microsoft's regional domains are the same service as outlook.com.
    [InlineData("sara+news@hotmail.co.uk", "sara@hotmail.co.uk")]
    [InlineData("sara+news@hotmail.fr", "sara@hotmail.fr")]
    [InlineData("sara+news@hotmail.de", "sara@hotmail.de")]
    [InlineData("sara+news@hotmail.it", "sara@hotmail.it")]
    [InlineData("sara+news@hotmail.es", "sara@hotmail.es")]
    [InlineData("sara+news@outlook.fr", "sara@outlook.fr")]
    [InlineData("sara+news@outlook.de", "sara@outlook.de")]
    [InlineData("sara+news@outlook.it", "sara@outlook.it")]
    [InlineData("sara+news@outlook.es", "sara@outlook.es")]
    [InlineData("SARA+news@Outlook.SA", "sara@outlook.sa")]
    [InlineData("sara+news@live.co.uk", "sara@live.co.uk")]
    [InlineData("sara+news@live.fr", "sara@live.fr")]
    [InlineData("sara+news@msn.com", "sara@msn.com")]
    public void PlusTags_FoldAtProvidersThatTreatThemAsSubAddresses(string tagged, string inbox)
        => Assert.Equal(EmailSpelling.Mailbox(inbox), EmailSpelling.Mailbox(tagged));

    /// <summary>
    /// At a company or school domain "a+b" can be another person's inbox: folding it let one person's posts use up the
    /// other's mail seat. Yahoo uses "-" for its own aliases, so "+" is literal there too.
    /// </summary>
    [Theory]
    [InlineData("a+b@corp.example", "a@corp.example")]
    [InlineData("sara+news@example.com", "sara@example.com")]
    [InlineData("sara+news@yahoo.com", "sara@yahoo.com")]
    [InlineData("sara+news@yahoo.co.uk", "sara@yahoo.co.uk")]
    [InlineData("sara+news@hotmail.example", "sara@hotmail.example")]
    public void PlusTags_StayLiteral_AtOtherDomains(string tagged, string other)
        => Assert.NotEqual(TestEmailKeys.Instance.HashMailbox(other), TestEmailKeys.Instance.HashMailbox(tagged));
}
