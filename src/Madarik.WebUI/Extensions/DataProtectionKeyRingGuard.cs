using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Extensions;

/// <summary>Thumbprint of the PFX in <c>DataProtection:CertificatePath</c> (the one that encrypts new keys).</summary>
public sealed record DataProtectionCurrentCertificate(string Thumbprint);

/// <summary>
/// A live deployment (anything but Development and the test host) refuses to start when a key row in <c>DataProtectionKeys</c> cannot be decrypted with
/// <c>DataProtection:CertificatePath</c> or <c>DataProtection:PreviousCertificates</c>. Data Protection itself only logs
/// such a key and carries on: every cookie and token it signed stops working, and the 2FA secrets, phone numbers,
/// contact messages and audit archives written under it become unreadable without anyone noticing at deploy time.
/// After a PFX rotation it also starts a new key under the new certificate, so new data stops depending on the old one.
/// </summary>
public static class DataProtectionKeyRingGuard
{
    private static readonly XNamespace XmlDsig = "http://www.w3.org/2000/09/xmldsig#";

    public static async Task EnsureDataProtectionKeysReadableAsync(this WebApplication app, CancellationToken ct = default)
    {
        if (!app.Environment.IsLiveDeployment(app.Configuration))
            return;

        var keyManager = app.Services.GetRequiredService<IKeyManager>();

        // Revoked keys can no longer unprotect anything, so a missing certificate for them does not lose data.
        var keys = keyManager.GetAllKeys().Where(k => !k.IsRevoked).ToList();
        if (keys.Count == 0)
            return;

        var unreadable = new List<(IKey Key, string Error)>();
        foreach (var key in keys)
        {
            try
            {
                _ = key.Descriptor;   // decrypts the key material with the configured certificates
            }
            catch (Exception ex)
            {
                unreadable.Add((key, ex.GetBaseException().Message));
            }
        }

        var thumbprints = await EncryptingThumbprintsAsync(app.Services, ct);

        if (unreadable.Count > 0)
        {
            var lines = unreadable.Select(u =>
                $"- key {u.Key.KeyId:D} (created {u.Key.CreationDate:u}), encrypted with certificate " +
                $"{(thumbprints.TryGetValue(u.Key.KeyId, out var thumbprint) ? thumbprint : "unknown (no certificate in the key XML)")}: {u.Error}");

            throw new InvalidOperationException(
                $"{unreadable.Count} Data Protection key(s) in DataProtectionKeys cannot be decrypted with DataProtection:CertificatePath " +
                "or DataProtection:PreviousCertificates. Add the PFX with the thumbprint below to DataProtection:PreviousCertificates " +
                "(Path + Password from secrets) and restart; see the PFX rotation runbook in the security notes." +
                Environment.NewLine + string.Join(Environment.NewLine, lines));
        }

        StartNewKeyAfterRotation(app, keyManager, keys, thumbprints);
    }

    /// <summary>
    /// The key in use was encrypted with an older certificate (rotation, or keys stored before a PFX was configured):
    /// without this it would keep protecting new cookies and data for up to 90 days. A not-yet-active key under an old
    /// certificate has protected nothing, so it is revoked rather than left to take over later.
    /// </summary>
    private static void StartNewKeyAfterRotation(
        WebApplication app, IKeyManager keyManager, List<IKey> keys, Dictionary<Guid, string> thumbprints)
    {
        var current = app.Services.GetService<DataProtectionCurrentCertificate>();
        if (current is null)
            return;   // AllowUnprotectedKeys: nothing to rotate to

        var now = (app.Services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
        bool UnderOldCertificate(IKey key) =>
            !thumbprints.TryGetValue(key.KeyId, out var thumbprint) ||
            !string.Equals(thumbprint, current.Thumbprint, StringComparison.OrdinalIgnoreCase);

        var live = keys.Where(k => k.ExpirationDate > now).ToList();
        var inUse = live.Where(k => k.ActivationDate <= now).OrderByDescending(k => k.ActivationDate).FirstOrDefault();
        if (inUse is null || !UnderOldCertificate(inUse))
            return;   // no live key (Data Protection creates one under the current certificate) or already rotated

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DataProtectionKeyRingGuard));
        foreach (var pending in live.Where(k => k.ActivationDate > now && UnderOldCertificate(k)))
        {
            keyManager.RevokeKey(pending.KeyId, "Not yet active and encrypted with a previous certificate (PFX rotation).");
            logger.LogWarning("Data Protection key {KeyId} was revoked before activation: encrypted with a previous certificate.", pending.KeyId);
        }

        var lifetime = app.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.NewKeyLifetime;
        var created = keyManager.CreateNewKey(now, now.Add(lifetime));
        logger.LogWarning(
            "Data Protection key {OldKeyId} is encrypted with a previous certificate; new key {NewKeyId} under certificate {Thumbprint} is now the default.",
            inUse.KeyId, created.KeyId, current.Thumbprint);
    }

    /// <summary>Key id to the thumbprint of the certificate embedded in its encrypted XML (EncryptedXml KeyInfo).</summary>
    private static async Task<Dictionary<Guid, string>> EncryptingThumbprintsAsync(IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().DataProtectionKeys
            .AsNoTracking()
            .OrderBy(k => k.Id)
            .Select(k => k.Xml)
            .ToListAsync(ct);

        var result = new Dictionary<Guid, string>();
        foreach (var xml in rows.OfType<string>())
        {
            // Only adds detail: a row that cannot be parsed counts as "unknown certificate", never as an error of its own.
            try
            {
                var element = XElement.Parse(xml);
                if (element.Name.LocalName != "key" || !Guid.TryParse((string?)element.Attribute("id"), out var keyId))
                    continue;
                var certificateData = element.Descendants(XmlDsig + "X509Certificate").FirstOrDefault()?.Value;
                if (string.IsNullOrWhiteSpace(certificateData))
                    continue;
                using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificateData.Trim()));
                result[keyId] = certificate.Thumbprint;
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or FormatException or CryptographicException)
            {
            }
        }

        return result;
    }
}
