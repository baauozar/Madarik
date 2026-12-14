using Madarik.Domain.Entities;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Persistence.Encryption;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// What a stolen copy of the database shows: 2FA secrets, phone numbers and contact-message bodies are ciphertext,
/// while the app reads them back as plain values. Runs on SQLite so the raw stored value can be read with SQL.
/// </summary>
public sealed class DataAtRestEncryptionTests
{
    private const string Phone = "+966512345678";
    private const string Body = "Please call me about the data science track";

    private static async Task<string> RawAsync(AppDbContext db, string sql)
        => await db.Database.SqlQueryRaw<string>(sql).SingleAsync();

    [Fact]
    public async Task PhoneAndMessage_AreStoredEncrypted_AndReadBackAsPlainText()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage("Sara", Phone, "sara@example.com", "Hi", Body));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            var storedPhone = await RawAsync(db, "SELECT \"Phone\" AS \"Value\" FROM \"ContactMessages\"");
            var storedBody = await RawAsync(db, "SELECT \"Message\" AS \"Value\" FROM \"ContactMessages\"");

            Assert.StartsWith(ProtectedPersonalData.Prefix, storedPhone);
            Assert.StartsWith(ProtectedPersonalData.Prefix, storedBody);
            Assert.DoesNotContain("512345678", storedPhone);
            Assert.DoesNotContain("data science", storedBody);

            var message = await db.ContactMessages.SingleAsync();
            Assert.Equal(Phone, message.Phone);
            Assert.Equal(Body, message.Message);
        }
    }

    /// <summary>
    /// A pending mail's body holds a password-reset link that works until the mail is sent: a copy of the database alone
    /// must not be enough to reset the password. The recipient stays readable, for erasure by exact address.
    /// </summary>
    [Fact]
    public async Task APendingMailsBody_IsStoredEncrypted_AndItsRecipientIsNot()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.OutboxMessages.Add(Madarik.Domain.Events.EmailTemplates.BuildPasswordResetEmail(
                "Sara@Example.com", "Sara", "https://madarik.example/account/reset-password?code=SECRET-RESET-TOKEN", isArabic: false));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            var storedBody = await RawAsync(db, "SELECT \"ContentJson\" AS \"Value\" FROM \"OutboxMessages\"");
            Assert.StartsWith(ProtectedPersonalData.Prefix, storedBody);
            Assert.DoesNotContain("SECRET-RESET-TOKEN", storedBody);
            Assert.Equal("sara@example.com", await RawAsync(db, "SELECT \"Recipient\" AS \"Value\" FROM \"OutboxMessages\""));

            Assert.Contains("SECRET-RESET-TOKEN", (await db.OutboxMessages.SingleAsync()).ContentJson);
        }
    }

    [Fact]
    public async Task TextThatStartsWithThePrefix_IsStillEncrypted_AndRoundTrips()
    {
        // Text typed by a visitor that starts with "pd1:" used to be stored in plain form and then fail to decrypt, so admin pages crashed with a 500 error.
        const string typed = "pd1:not-really-ciphertext";
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage("Bot", typed, "bot@example.com", "Hi", typed));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            Assert.NotEqual(typed, await RawAsync(db, "SELECT \"Message\" AS \"Value\" FROM \"ContactMessages\""));
            Assert.NotEqual(typed, await RawAsync(db, "SELECT \"Phone\" AS \"Value\" FROM \"ContactMessages\""));
            var message = await db.ContactMessages.SingleAsync();
            Assert.Equal(typed, message.Message);
            Assert.Equal(typed, message.Phone);
        }
    }

    [Fact]
    public async Task AStoredValueThatCannotBeDecrypted_IsReadAsStored_NotAnException()
    {
        // An old row stored before the fix with text starting with the prefix: it is shown as it is instead of breaking the message inbox.
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage("Bot", Phone, "bot@example.com", "Hi", Body));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("UPDATE \"ContactMessages\" SET \"Message\" = 'pd1:legacy typed text'");
        }

        await using (var db = database.NewContext())
        {
            var message = await db.ContactMessages.SingleAsync();
            Assert.Equal("pd1:legacy typed text", message.Message);
            Assert.Equal(Phone, message.Phone);
        }
    }

    private static ServiceProvider Services(SqliteTestDatabase database)
        => new ServiceCollection().AddScoped(_ => database.NewContext()).BuildServiceProvider();

    [Fact]
    public async Task LegacyPlainRows_AreReadable_AndTheStartupUpgradeEncryptsThem()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var id = Guid.NewGuid();
        await using (var db = database.NewContext())
        {
            // A row written before encryption existed.
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO \"ContactMessages\" (\"Id\", \"FullName\", \"Phone\", \"Email\", \"Subject\", \"Message\", \"IsRead\", \"IsDeleted\", \"CreatedAtUtc\") " +
                "VALUES ({0}, 'Old', {1}, 'old@example.com', 'S', {2}, 0, 0, {3})", id, Phone, Body, TestClock.NowUtc);
            Assert.Equal(Phone, (await db.ContactMessages.SingleAsync()).Phone);
        }

        await using var services = Services(database);
        var upgrade = new SensitiveDataProtectionUpgrade(services.GetRequiredService<IServiceScopeFactory>(),
            new EphemeralDataProtectionProvider(), NullLogger<SensitiveDataProtectionUpgrade>.Instance);
        await upgrade.RunAsync(default);
        await upgrade.RunAsync(default);   // idempotent: encrypted values are left alone

        await using (var db = database.NewContext())
        {
            Assert.StartsWith(ProtectedPersonalData.Prefix, await RawAsync(db, "SELECT \"Phone\" AS \"Value\" FROM \"ContactMessages\""));
            Assert.StartsWith(ProtectedPersonalData.Prefix, await RawAsync(db, "SELECT \"Message\" AS \"Value\" FROM \"ContactMessages\""));
            var message = await db.ContactMessages.SingleAsync();
            Assert.Equal(Phone, message.Phone);
            Assert.Equal(Body, message.Message);
        }
    }

    [Fact]
    public async Task AnErasedMessage_IsNotRewrittenOnEveryStart()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO \"ContactMessages\" (\"Id\", \"FullName\", \"Phone\", \"Email\", \"Subject\", \"Message\", \"IsRead\", \"IsDeleted\", \"CreatedAtUtc\") " +
                "VALUES ({0}, 'Erased', '', 'erased@example.com', 'S', '', 0, 0, {1})", Guid.NewGuid(), TestClock.NowUtc);

        await using var services = Services(database);
        await new SensitiveDataProtectionUpgrade(services.GetRequiredService<IServiceScopeFactory>(),
            new EphemeralDataProtectionProvider(), NullLogger<SensitiveDataProtectionUpgrade>.Instance).RunAsync(default);

        await using var check = database.NewContext();
        Assert.Null(await check.ContactMessages.IgnoreQueryFilters().Select(m => m.LastModifiedAtUtc).SingleAsync());
        Assert.Equal("", await RawAsync(check, "SELECT \"Phone\" AS \"Value\" FROM \"ContactMessages\""));
    }

    [Fact]
    public async Task AuthenticatorKeyAndRecoveryCodes_AreStoredEncrypted()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var provider = new EphemeralDataProtectionProvider();
        await using var db = database.NewContext();
        var user = new ApplicationUser { Id = "u1", UserName = "u1@test", Email = "u1@test" };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var store = new ProtectedUserStore(db, provider);
        await store.SetAuthenticatorKeyAsync(user, "JBSWY3DPEHPK3PXP", default);
        await store.ReplaceCodesAsync(user, ["AAAA-1111", "BBBB-2222"], default);
        await store.UpdateAsync(user, default);

        var stored = await db.UserTokens.AsNoTracking().Select(t => t.Value).ToListAsync();
        Assert.Equal(2, stored.Count);
        Assert.All(stored, v => Assert.StartsWith(ProtectedUserStore.Prefix, v));
        Assert.DoesNotContain(stored, v => v!.Contains("JBSWY3DPEHPK3PXP") || v.Contains("AAAA-1111"));

        Assert.Equal("JBSWY3DPEHPK3PXP", await store.GetAuthenticatorKeyAsync(user, default));
        Assert.Equal(2, await store.CountCodesAsync(user, default));
        Assert.True(await store.RedeemCodeAsync(user, "AAAA-1111", default));
        Assert.False(await store.RedeemCodeAsync(user, "AAAA-1111", default));
        Assert.Equal(1, await store.CountCodesAsync(user, default));
    }

    [Fact]
    public async Task LegacyPlainTokens_StillWork_AndTheStartupUpgradeEncryptsThem()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var provider = new EphemeralDataProtectionProvider();
        await using (var db = database.NewContext())
        {
            db.Users.Add(new ApplicationUser { Id = "u1", UserName = "u1@test", Email = "u1@test" });
            db.UserTokens.Add(new IdentityUserToken<string>
            { UserId = "u1", LoginProvider = "[AspNetUserStore]", Name = "AuthenticatorKey", Value = "JBSWY3DPEHPK3PXP" });
            await db.SaveChangesAsync();

            var user = await db.Users.SingleAsync();
            Assert.Equal("JBSWY3DPEHPK3PXP", await new ProtectedUserStore(db, provider).GetAuthenticatorKeyAsync(user, default));
        }

        await using var services = Services(database);
        await new SensitiveDataProtectionUpgrade(services.GetRequiredService<IServiceScopeFactory>(), provider,
            NullLogger<SensitiveDataProtectionUpgrade>.Instance).RunAsync(default);

        await using (var db = database.NewContext())
        {
            var token = await db.UserTokens.AsNoTracking().SingleAsync();
            Assert.StartsWith(ProtectedUserStore.Prefix, token.Value);
            var user = await db.Users.SingleAsync();
            Assert.Equal("JBSWY3DPEHPK3PXP", await new ProtectedUserStore(db, provider).GetAuthenticatorKeyAsync(user, default));
        }
    }
}
