// PFX rotation with the real production wiring (AddServerHardening, Production environment) and one shared
// key store (InMemory DataProtectionKeys), with throwaway self-signed certificates in a temp folder deleted afterwards.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

public sealed class DataProtectionCertificateRotationTests : IDisposable
{
    private const string PfxPassword = "throwaway-test-pfx";
    private const string Purpose = "Madarik.RotationTest";

    private readonly string _folder = Directory.CreateTempSubdirectory("madarik-dp-").FullName;
    private readonly InMemoryDatabaseRoot _root = new();
    private readonly string _dbName = $"DpRotation_{Guid.NewGuid():N}";

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A PFX still open on Windows: the OS temp cleanup removes it later.
        }
    }

    private X509Certificate2 NewPfx(string name)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN=Madarik DP test {name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(TestClock.Start.AddDays(-1), TestClock.Start.AddYears(1));
        File.WriteAllBytes(PathOf(name), certificate.Export(X509ContentType.Pkcs12, PfxPassword));
        return X509CertificateLoader.LoadCertificate(certificate.RawData);
    }

    private string PathOf(string name) => Path.Combine(_folder, $"{name}.pfx");

    private WebApplication Production(Dictionary<string, string?> settings, string environment = "Production")
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseKestrelCore();   // Build() needs a server; it is never started
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_dbName, _root));
        builder.AddServerHardening();
        return builder.Build();
    }

    private Dictionary<string, string?> Current(string name) => new()
    {
        ["DataProtection:CertificatePath"] = PathOf(name),
        ["DataProtection:CertificatePassword"] = PfxPassword
    };

    private static Dictionary<string, string?> WithPrevious(Dictionary<string, string?> settings, string path)
    {
        settings["DataProtection:PreviousCertificates:0:Path"] = path;
        settings["DataProtection:PreviousCertificates:0:Password"] = PfxPassword;
        return settings;
    }

    private static IDataProtector Protector(WebApplication app)
        => app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(Purpose);

    private async Task<List<string>> KeyXmlAsync()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_dbName, _root).Options);
        return await db.DataProtectionKeys.AsNoTracking().OrderBy(k => k.Id).Select(k => k.Xml!).ToListAsync();
    }

    private async Task<string> ProtectUnderAsync(string certificateName)
    {
        await using var app = Production(Current(certificateName));
        await app.EnsureDataProtectionKeysReadableAsync();
        return Protector(app).Protect("phone +966500000000");
    }

    [Fact]
    public async Task DataEncryptedUnderTheOldCertificate_IsReadableAfterRotation()
    {
        NewPfx("old");
        NewPfx("new");
        var payload = await ProtectUnderAsync("old");

        await using var rotated = Production(WithPrevious(Current("new"), PathOf("old")));
        await rotated.EnsureDataProtectionKeysReadableAsync();

        Assert.Equal("phone +966500000000", Protector(rotated).Unprotect(payload));
    }

    [Fact]
    public async Task Rotation_StartsANewKeyUnderTheNewCertificate()
    {
        var oldCertificate = NewPfx("old");
        var newCertificate = NewPfx("new");
        await ProtectUnderAsync("old");

        await using (var rotated = Production(WithPrevious(Current("new"), PathOf("old"))))
            await rotated.EnsureDataProtectionKeysReadableAsync();

        var keys = await KeyXmlAsync();
        Assert.Equal(2, keys.Count);
        Assert.Contains(Convert.ToBase64String(oldCertificate.RawData), keys[0]);
        Assert.Contains(Convert.ToBase64String(newCertificate.RawData), keys[1]);

        // A second start with the same settings changes nothing.
        await using (var again = Production(WithPrevious(Current("new"), PathOf("old"))))
            await again.EnsureDataProtectionKeysReadableAsync();
        Assert.Equal(2, (await KeyXmlAsync()).Count);
    }

    [Fact]
    public async Task Production_RefusesToStart_WhenAKeyRowCannotBeDecrypted()
    {
        var oldCertificate = NewPfx("old");
        NewPfx("new");
        await ProtectUnderAsync("old");

        await using var forgotten = Production(Current("new"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => forgotten.EnsureDataProtectionKeysReadableAsync());

        Assert.Contains(oldCertificate.Thumbprint, error.Message);
        Assert.Contains("DataProtection:PreviousCertificates", error.Message);
    }

    [Fact]
    public async Task Production_WithAllowUnprotectedKeys_StillStarts()
    {
        await using var app = Production(new() { ["DataProtection:AllowUnprotectedKeys"] = "true" });
        await app.EnsureDataProtectionKeysReadableAsync();
        var payload = Protector(app).Protect("value");

        await using var restarted = Production(new() { ["DataProtection:AllowUnprotectedKeys"] = "true" });
        await restarted.EnsureDataProtectionKeysReadableAsync();

        Assert.Equal("value", Protector(restarted).Unprotect(payload));
    }

    [Fact]
    public void Production_WithoutACertificate_RefusesToStart()
    {
        Assert.Throws<InvalidOperationException>(() => Production([]));
    }

    // A Staging copy on real data used to start with unencrypted keys: the guards checked IsProduction() only.
    [Theory]
    [InlineData("Staging")]
    [InlineData("Preview")]
    public void AnyLiveEnvironment_WithoutACertificate_RefusesToStart(string environment)
        => Assert.Throws<InvalidOperationException>(() => Production([], environment));

    [Fact]
    public void APreviousCertificateWithoutAPath_RefusesToStart()
    {
        NewPfx("new");
        var settings = Current("new");
        settings["DataProtection:PreviousCertificates:0:Password"] = PfxPassword;

        var error = Assert.Throws<InvalidOperationException>(() => Production(settings));
        Assert.Contains("PreviousCertificates:0:Path", error.Message);
    }
}
