using Madarik.Domain.Entities;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The EF model is cached for the process and its encrypted-column converters hold a Data Protection protector. The model
/// built by one host used to serve every context: once that host was disposed, saving a contact message or a phone number
/// anywhere else failed with ObjectDisposedException (the order-dependent failures of the account deletion and admin
/// paging tests).
/// </summary>
public sealed class EncryptedColumnsAcrossHostsTests
{
    private static ServiceProvider Host()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDataProtection().PersistKeysToDbContext<AppDbContext>();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase($"Host_{Guid.NewGuid():N}"));
        return services.BuildServiceProvider();
    }

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Direct_{Guid.NewGuid():N}").Options);

    private static IModel ModelOf(AppDbContext db) => db.GetService<IDesignTimeModel>().Model;

    [Fact]
    public async Task EachHost_EncryptsWithItsOwnKeys_NotWithTheFirstHostsModel()
    {
        await using var first = Host();
        await using var second = Host();
        using var firstScope = first.CreateScope();
        using var secondScope = second.CreateScope();
        await using var direct = NewDb();

        var firstModel = ModelOf(firstScope.ServiceProvider.GetRequiredService<AppDbContext>());
        Assert.NotSame(firstModel, ModelOf(secondScope.ServiceProvider.GetRequiredService<AppDbContext>()));
        Assert.NotSame(firstModel, ModelOf(direct));
    }

    /// <summary>
    /// EF's shared model cache holds a limited number of models (about 40 of these in EF Core 10). When every host's model
    /// went into it, the hosts after that got a new model for each context, and a second request's UserManager failed on
    /// the InMemory store with "property 'UserId' belongs to the type 'IdentityUserToken', but is being used with an
    /// instance of type 'IdentityUserToken'" (the intermittent 2FA reset failure, depending on how many hosts ran first).
    /// </summary>
    [Fact]
    public async Task AfterManyHosts_EveryContextOfAHost_StillGetsThatHostsOneModel()
    {
        for (var i = 0; i < 100; i++)
        {
            await using var host = Host();
            using var request = host.CreateScope();
            using var nextRequest = host.CreateScope();

            Assert.Same(
                ModelOf(request.ServiceProvider.GetRequiredService<AppDbContext>()),
                ModelOf(nextRequest.ServiceProvider.GetRequiredService<AppDbContext>()));
        }
    }

    [Fact]
    public async Task AfterAHostIsDisposed_OtherContexts_StillSaveEncryptedColumns()
    {
        await using (var host = Host())
        {
            using var scope = host.CreateScope();
            // Builds the model without encrypting anything, so that host never created a key while it was alive.
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Categories.AnyAsync();
        }

        await using var db = NewDb();
        db.ContactMessages.Add(new ContactMessage("Sara", "0500000000", "sara@example.com", "Subject", "Message body"));
        await db.SaveChangesAsync();

        Assert.Equal("Message body", (await db.ContactMessages.AsNoTracking().SingleAsync()).Message);
    }
}
