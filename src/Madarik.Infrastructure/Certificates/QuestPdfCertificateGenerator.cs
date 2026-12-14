using System.Globalization;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Exceptions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QRCoder;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Madarik.Infrastructure.Certificates;

public sealed class QuestPdfCertificateGenerator : ICertificatePdfGenerator
{
    // The same fonts as the site ("Madarik Sans"): Geist for Latin letters and digits, and Readex Pro for Arabic (Geist has no Arabic letters,
    // so QuestPDF falls back to the second font letter by letter). Both are embedded as TTF: QuestPDF does not read web woff2 files,
    // and version 2026.9 stops generation on a font that is not available (no silent fallback to a system font).
    private static readonly string[] FontFamilies = ["Geist", "Readex Pro"];
    private static readonly string[] FontResources = ["Madarik.Fonts.Geist.ttf", "Madarik.Fonts.ReadexPro.ttf"];
    private static readonly object FontInitLock = new();
    private static bool _fontsRegistered;

    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _generationGate = new(4, 4);

    // Singleton (DependencyInjection): the counter belongs to the whole server, and the lock makes the check and the add one step,
    // so 31 simultaneous requests that all saw 29 cannot pass.
    // Each entry remembers who asked for it: a visitor (no account), an account, and whether that account owns the
    // certificate. Visitors together may use only part of the shared budget and one account only a few; an owner's own
    // download is outside the shared budget (its account's few still apply), so strangers holding codes, from many
    // networks or throwaway accounts, cannot block a learner's own certificate.
    private readonly Queue<(DateTime At, string? UserId, bool Own)> _generationTimestamps = new();
    private readonly Lock _rateLock = new();
    private const int MaxGenerationsPerMinute = 30;
    internal const int MaxVisitorGenerationsPerMinute = 20;
    internal const int MaxGenerationsPerAccountPerMinute = 5;

    // Changes with the certificate design: disk files generated with an older design are not served after it (they are generated again on request),
    // and the cleanup pass in DatabaseHousekeepingBackgroundService deletes them.
    // v6: files drawn before PersonNameBidiCleanup may still carry a name with bidi controls, so every v5 file is redrawn.
    internal const string LayoutVersion = "v6";
    private const string PdfSuffix = ".pdf";
    private const string TempSuffix = ".tmp";
    private static readonly TimeSpan AbandonedTempAge = TimeSpan.FromHours(1);

    // The light "notebook" colours.
    private const string Paper = "#F4EFE6";
    private const string Surface = "#FBF8F3";
    private const string Ink = "#222831";
    private const string Slate = "#393E46";
    private const string Muted = "#675E50";
    private const string Rule = "#E2D9CA";   // --line (light)
    private const string Accent = "#948979"; // decorative only: the margin line and the notebook rules

    // The faint notebook rules as on the site (--rule-gap: 2rem, about 24pt, and --rule = Accent at 16% opacity).
    private const float RuleGap = 24f;
    private const string RuleOpacity = ".16";

    // The "مدار" mark on a square (the same as wwwroot/img/logo-mark.svg): the brand mark, scaled to 0.8 around the centre.
    private const string OrbitMarkSvg =
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 28 28"><rect width="28" height="28" rx="6" fill="#222831"/><g transform="translate(2.8 2.8) scale(.8)"><circle cx="14" cy="14" r="11" fill="none" stroke="#DFD0B8" stroke-width="1.6"/><circle cx="14" cy="14" r="5.5" fill="none" stroke="#DFD0B8" stroke-width="1.6" opacity=".5"/><circle cx="21.8" cy="6.2" r="2.6" fill="#DFD0B8"/></g></svg>""";

    private readonly TimeProvider _clock;
    private readonly ILogger _logger;

    public QuestPdfCertificateGenerator(
        IHostEnvironment hostEnvironment,
        TimeProvider? clock = null,
        ILogger<QuestPdfCertificateGenerator>? logger = null)
    {
        _clock = clock ?? TimeProvider.System;
        _logger = logger ?? NullLogger<QuestPdfCertificateGenerator>.Instance;
        QuestPDF.Settings.License = LicenseType.Community;
        EnsureArabicFontRegistered(hostEnvironment.ContentRootPath);

        _cacheDirectory = Path.Combine(hostEnvironment.ContentRootPath, "App_Data", "certificates");
        Directory.CreateDirectory(_cacheDirectory);
    }

    private static void EnsureArabicFontRegistered(string contentRootPath)
    {
        if (_fontsRegistered)
            return;

        lock (FontInitLock)
        {
            if (_fontsRegistered)
                return;

            foreach (var resource in FontResources)
            {
                using var stream = typeof(QuestPdfCertificateGenerator).Assembly.GetManifestResourceStream(resource)
                    ?? throw new InvalidOperationException($"Embedded certificate font '{resource}' is missing.");
                FontManager.RegisterFontFromStream(stream);
            }

            _fontsRegistered = true;
        }
    }

    public async Task<byte[]> GetOrGenerateCertificatePdfAsync(
        CertificateVerificationDto data,
        Func<CancellationToken, Task<bool>> stillVerifies,
        CancellationToken ct = default,
        string? signedInUserId = null)
    {
        ArgumentNullException.ThrowIfNull(stillVerifies);
        var cachedPath = Path.Combine(_cacheDirectory, $"{SanitizeCode(data.VerificationCode)}.{LayoutVersion}{PdfSuffix}");

        // The final file only appears complete (WriteAtomicallyAsync), so its existence means it is fit to be served.
        if (await TryReadCachedAsync(cachedPath, ct) is { } cached)
        {
            return cached;
        }

        await _generationGate.WaitAsync(ct);
        try
        {
            // Someone who waited behind the generation of the same code reads the file and is not counted against the limit: the limit counts actual generations only.
            if (await TryReadCachedAsync(cachedPath, ct) is { } generated)
            {
                return generated;
            }

            EnforceGenerationRateCap(signedInUserId, ownsCertificate: signedInUserId is { Length: > 0 } && signedInUserId == data.OwnerUserId);
            ct.ThrowIfCancellationRequested();

            byte[] pdfBytes = RenderPdfBytes(data);
            await WriteAtomicallyAsync(cachedPath, (stream, token) => stream.WriteAsync(pdfBytes, token).AsTask(), ct);

            // Race with RemoveCachedPdf: a refund or account deletion may commit after the caller's check and delete the files before this file appears,
            // leaving a PDF with the learner's name on disk for a certificate that no longer exists. Asking again after the write closes that; and if
            // the second check itself fails, the periodic cleanup pass (DatabaseHousekeepingBackgroundService) deletes it because the code does not verify.
            // The request in progress takes its copy: the code was valid when it started.
            if (!await stillVerifies(CancellationToken.None))
            {
                RemoveCachedPdf(data.VerificationCode);
            }

            return pdfBytes;
        }
        finally
        {
            _generationGate.Release();
        }
    }

    /// <summary>
    /// Deletes the files of a code whose certificate was cancelled. It does not take the generation lock (deleting does not wait for a PDF being drawn), so it may run ahead of a file being written now:
    /// the generator asks again after writing and deletes it (GetOrGenerateCertificatePdfAsync), and the cleanup pass deletes whatever escapes both.
    /// </summary>
    public void RemoveCachedPdf(string verificationCode)
    {
        var code = SanitizeCode(verificationCode ?? string.Empty);
        if (code.Length == 0)
            return;

        try
        {
            // Every design version for this code (and its stuck temporary files).
            foreach (var file in Directory.EnumerateFiles(_cacheDirectory, $"{code}.*"))
                File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The cancellation itself was done in the database and the verify page does not serve the file after it; the cleanup pass retries.
            // Neither the file name nor the exception message: both carry the certificate code.
            _logger.LogWarning("Could not remove the cached PDF of a revoked certificate ({ErrorType}).", ex.GetType().Name);
        }
    }

    /// <summary>
    /// For the cleanup pass: deletes the old design files and the abandoned temporary files, and returns the codes of the current files
    /// so the caller can check which of them are still in the database.
    /// </summary>
    internal IReadOnlyList<string> PruneOldLayoutsAndListCodes()
    {
        var codes = new List<string>();
        var currentSuffix = $".{LayoutVersion}{PdfSuffix}";
        var tempCutoff = _clock.GetUtcNow().UtcDateTime - AbandonedTempAge;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
        {
            var name = Path.GetFileName(file);
            try
            {
                if (name.EndsWith(currentSuffix, StringComparison.Ordinal))
                {
                    codes.Add(name[..^currentSuffix.Length]);
                }
                else if (name.EndsWith(TempSuffix, StringComparison.Ordinal))
                {
                    // A recent temporary file may be a write in progress right now.
                    if (File.GetLastWriteTimeUtc(file) < tempCutoff)
                        File.Delete(file);
                }
                else
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Neither the file name nor the exception message: both carry the certificate code.
                _logger.LogWarning("Could not prune a cached certificate file ({ErrorType}).", ex.GetType().Name);
            }
        }

        return codes;
    }

    /// <summary>
    /// Writes to a temporary file and then moves it over the final file: an interrupted write (cancellation, full disk, process stop) does not leave
    /// an incomplete PDF that would later be served as if it were sound.
    /// </summary>
    internal static async Task WriteAtomicallyAsync(string finalPath, Func<Stream, CancellationToken, Task> write, CancellationToken ct)
    {
        var tempPath = $"{finalPath}.{Guid.NewGuid():N}{TempSuffix}";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await write(stream, ct);
                await stream.FlushAsync(ct);
            }

            File.Move(tempPath, finalPath, overwrite: true);
        }
        catch (Exception ex)
        {
            TryDelete(tempPath);
            if (ex is IOException or UnauthorizedAccessException)
                throw CacheFailure(ex);
            throw;
        }
    }

    /// <summary>The cached file, or null when there is none (also when it was removed between the check and the read).</summary>
    private static async Task<byte[]?> TryReadCachedAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            return await File.ReadAllBytesAsync(path, ct);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CacheFailure(ex);
        }
    }

    /// <summary>
    /// The I/O message names the file (…/CODE.v6.pdf) and the exception handler logs the exception, so the failure is
    /// reported by type only, without the path or the inner exception: the certificate code names a person.
    /// </summary>
    private static IOException CacheFailure(Exception ex) => new($"Certificate PDF cache I/O failed ({ex.GetType().Name}).");

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It stays as a temporary file that the cleanup pass deletes after an hour.
        }
    }

    internal void EnforceGenerationRateCap(string? signedInUserId = null, bool ownsCertificate = false)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var userId = string.IsNullOrWhiteSpace(signedInUserId) ? null : signedInUserId;
        lock (_rateLock)
        {
            while (_generationTimestamps.TryPeek(out var oldest) && (now - oldest.At).TotalSeconds > 60)
            {
                _generationTimestamps.Dequeue();
            }

            var own = ownsCertificate && userId is not null;
            var full = userId is not null && _generationTimestamps.Count(e => e.UserId == userId) >= MaxGenerationsPerAccountPerMinute;
            if (!own)
            {
                full |= _generationTimestamps.Count(e => !e.Own) >= MaxGenerationsPerMinute ||
                        (userId is null && _generationTimestamps.Count(e => e.UserId is null) >= MaxVisitorGenerationsPerMinute);
            }
            if (full)
            {
                throw new BusinessRuleException(
                    "Too many certificate downloads in a short time. Try again in a moment.",
                    "طلبات تنزيل الشهادات كثيرة في وقت قصير. حاول بعد قليل.");
            }

            _generationTimestamps.Enqueue((now, userId, own));
        }
    }

    private static byte[] RenderPdfBytes(CertificateVerificationDto data)
    {
        using var qrGenerator = new QRCodeGenerator();
        using var qrData = qrGenerator.CreateQrCode(data.VerificationUrl, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new PngByteQRCode(qrData);
        byte[] qrBytes = qrCode.GetGraphic(8);

        var issued = data.CompletedAtUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // The smallest text is 11pt (about 14.7px): nothing under 14px. Arabic has no letter spacing. Neutral wording ("تُمنح إلى", "awarded to") that does not assume the learner's gender.
        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(28);
                page.PageColor(Paper);
                page.DefaultTextStyle(x => x.FontFamily(FontFamilies).FontSize(12).FontColor(Ink));
                page.ContentFromRightToLeft();

                page.Content()
                    .Background(Surface)
                    .Border(1).BorderColor(Rule)
                    .CornerRadius(12)
                    .Layers(layers =>
                    {
                        // The background layer: notebook rules across the whole page width, behind the text.
                        layers.Layer().Svg(RuledLinesSvg);
                        layers.PrimaryLayer().Padding(36).Row(frame =>
                        {
                            // The margin line: the notebook identity on the start side of the line (the right side in Arabic).
                            frame.ConstantItem(2).Background(Accent);
                            frame.ConstantItem(28);
                            frame.RelativeItem().Column(col =>
                            {
                                col.Item().Row(head =>
                                {
                                    head.AutoItem().AlignMiddle().Width(30).Height(30).Svg(OrbitMarkSvg);
                                    head.ConstantItem(10);
                                    head.AutoItem().AlignMiddle().Text("مدارك").FontSize(22).Bold();
                                    head.ConstantItem(8);
                                    head.AutoItem().AlignMiddle().PaddingTop(4).Text("Madarik").FontSize(12).FontColor(Muted);

                                    head.RelativeItem().AlignLeft().AlignMiddle().Column(meta =>
                                    {
                                        meta.Item().AlignLeft().Text(data.VerificationCode).FontSize(12).Bold();
                                        meta.Item().AlignLeft().Text(issued).FontSize(11).FontColor(Muted);
                                    });
                                });

                                col.Item().PaddingVertical(18).LineHorizontal(1).LineColor(Rule);

                                col.Item().PaddingTop(10).AlignCenter().Text("شهادة إتمام").FontSize(15).SemiBold().FontColor(Slate);
                                col.Item().AlignCenter().Text("Certificate of Completion").FontSize(12).FontColor(Muted);

                                col.Item().PaddingTop(26).AlignCenter().Text("تُمنح هذه الشهادة إلى").FontSize(12).FontColor(Muted);
                                col.Item().AlignCenter().Text("Awarded to").FontSize(11).FontColor(Muted);
                                col.Item().PaddingTop(10).AlignCenter().Text(data.StudentNameAr).FontSize(30).Bold();
                                if (ShowsSecondName(data))
                                    col.Item().PaddingTop(2).AlignCenter().Text(data.StudentNameEn).FontSize(18).FontColor(Slate);
                                col.Item().PaddingBottom(10);

                                col.Item().AlignCenter().Text("لإتمام دورة").FontSize(12).FontColor(Muted);
                                col.Item().AlignCenter().Text("for completing the course").FontSize(11).FontColor(Muted);
                                col.Item().PaddingTop(10).AlignCenter().Text(data.CourseTitleAr).FontSize(20).Bold();
                                col.Item().PaddingTop(4).AlignCenter().Text(data.CourseTitleEn).FontSize(15).FontColor(Slate);

                                col.Item().ExtendVertical().AlignBottom().Row(footer =>
                                {
                                    footer.RelativeItem().AlignBottom().Column(meta =>
                                    {
                                        meta.Item().Text("تحقّق من الشهادة / Verify").FontSize(11).FontColor(Muted);
                                        meta.Item().ContentFromLeftToRight().AlignRight().Text(data.VerificationUrl).FontSize(11).FontColor(Slate);
                                        // Certificate_Pdf_NotAccredited: the text is fixed here because the certificate carries both languages together.
                                        meta.Item().PaddingTop(6).Text("تثبت هذه الشهادة إتمام الدورة فقط وهي غير معتمدة. صادرة عن موقع تجريبي لعرض الأعمال.").FontSize(10).FontColor(Muted);
                                        meta.Item().ContentFromLeftToRight().AlignRight().Text("Attests completion only. Not accredited. Issued by a portfolio demo.").FontSize(10).FontColor(Muted);
                                    });

                                    footer.ConstantItem(96).AlignLeft().Column(qrCol =>
                                    {
                                        qrCol.Item().Width(80).Height(80).Image(qrBytes);
                                        qrCol.Item().PaddingTop(4).Width(80).AlignCenter().Text("امسح للتحقق").FontSize(11).FontColor(Muted);
                                    });
                                });
                            });
                        });
                    });
            });
        });

        return document.GeneratePdf();
    }

    /// <summary>The English name is a second line under the Arabic one, unless the learner typed the same name in both fields.</summary>
    internal static bool ShowsSecondName(CertificateVerificationDto data) =>
        !string.IsNullOrWhiteSpace(data.StudentNameEn) &&
        !string.Equals(data.StudentNameEn.Trim(), data.StudentNameAr.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static string RuledLinesSvg(Size size)
    {
        var w = size.Width.ToString("0.##", CultureInfo.InvariantCulture);
        var h = size.Height.ToString("0.##", CultureInfo.InvariantCulture);
        var lines = new StringBuilder();
        for (var y = RuleGap; y < size.Height; y += RuleGap)
        {
            var yy = y.ToString("0.##", CultureInfo.InvariantCulture);
            lines.Append($"<line x1=\"0\" y1=\"{yy}\" x2=\"{w}\" y2=\"{yy}\"/>");
        }

        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">" +
               $"<g stroke=\"{Accent}\" stroke-opacity=\"{RuleOpacity}\" stroke-width=\"0.75\">{lines}</g></svg>";
    }

    private static string SanitizeCode(string code)
    {
        Span<char> buffer = stackalloc char[code.Length];
        int idx = 0;
        foreach (char c in code)
        {
            if (char.IsLetterOrDigit(c) || c == '-')
                buffer[idx++] = char.ToUpperInvariant(c);
        }
        return new string(buffer[..idx]);
    }
}
