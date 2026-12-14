using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The composer's send token: Data Protection purpose Madarik.MailSend.v1, one admin, 30 minutes by the
/// injected clock, and the hash of the previewed fields. The handler tests cover the same rules through the send.
/// </summary>
public sealed class MailSendTokensAreBoundToTheirPreviewTests
{
    private const string Hash = "1f2e3d";
    private readonly EphemeralDataProtectionProvider _keys = new();
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = TestClock.New();

    private MailSendTokenSigner Signer => new(_keys, _clock);

    [Fact]
    public void AFreshToken_IsValid_AndCarriesANonce()
    {
        var check = Signer.Check(Signer.Issue("admin-a", Hash), "admin-a", Hash);

        Assert.Equal(MailSendTokenVerdict.Valid, check.Verdict);
        Assert.NotEqual(Guid.Empty, check.Nonce);
    }

    [Fact]
    public void EveryPreview_GetsItsOwnNonce()
        => Assert.NotEqual(Signer.Check(Signer.Issue("admin-a", Hash), "admin-a", Hash).Nonce,
            Signer.Check(Signer.Issue("admin-a", Hash), "admin-a", Hash).Nonce);

    [Fact]
    public void ATokenExpiresAfter30Minutes()
    {
        var token = Signer.Issue("admin-a", Hash);
        _clock.Advance(TimeSpan.FromMinutes(30));
        Assert.True(Signer.Check(token, "admin-a", Hash).IsValid);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(MailSendTokenVerdict.Expired, Signer.Check(token, "admin-a", Hash).Verdict);
    }

    [Fact]
    public void AnotherAdmin_AChangedDraft_AndAnotherKeyRing_AreRefused()
    {
        var token = Signer.Issue("admin-a", Hash);

        Assert.Equal(MailSendTokenVerdict.OtherAdmin, Signer.Check(token, "admin-b", Hash).Verdict);
        Assert.Equal(MailSendTokenVerdict.DraftChanged, Signer.Check(token, "admin-a", "9a8b7c").Verdict);
        var foreign = new MailSendTokenSigner(new EphemeralDataProtectionProvider(), _clock).Issue("admin-a", Hash);
        Assert.Equal(MailSendTokenVerdict.Unreadable, Signer.Check(foreign, "admin-a", Hash).Verdict);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public void AMissingOrMadeUpToken_IsUnreadable(string? token)
        => Assert.Equal(MailSendTokenVerdict.Unreadable, Signer.Check(token, "admin-a", Hash).Verdict);

    [Fact]
    public void AnOverLongToken_IsRefusedBeforeItIsDecrypted()
    {
        var counting = new CountingProvider(_keys);
        var signer = new MailSendTokenSigner(counting, _clock);

        Assert.Equal(MailSendTokenVerdict.Unreadable, signer.Check(new string('a', MailSendTokenSigner.MaxTokenLength + 1), "admin-a", Hash).Verdict);
        Assert.Equal(0, counting.Unprotects);
    }

    private sealed class CountingProvider(IDataProtectionProvider inner) : IDataProtectionProvider
    {
        public int Unprotects { get; private set; }

        public IDataProtector CreateProtector(string purpose) => new Protector(this, inner.CreateProtector(purpose));

        private sealed class Protector(CountingProvider owner, IDataProtector inner) : IDataProtector
        {
            public IDataProtector CreateProtector(string purpose) => new Protector(owner, inner.CreateProtector(purpose));
            public byte[] Protect(byte[] plaintext) => inner.Protect(plaintext);
            public byte[] Unprotect(byte[] protectedData)
            {
                owner.Unprotects++;
                return inner.Unprotect(protectedData);
            }
        }
    }
}
