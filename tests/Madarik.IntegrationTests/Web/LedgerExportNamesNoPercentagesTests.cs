using System.Globalization;
using System.Net;
using System.Text;
using Madarik.Application.Features.Classroom.DTOs;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Helpers;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>both ledger CSV exports share one ASCII header that names demo shares, not a percentage.</summary>
public sealed class LedgerExportNamesNoPercentagesTests
{
    private const string ApprovedHeader =
        "Reference,CourseTitleEn,CourseTitleAr,GrossAmountUSD,DemoPlatformShareUSD,DemoInstructorShareUSD,PaidAtUtc";

    [Fact]
    public void LedgerCsv_StartsWithTheApprovedHeader_AfterTheBom()
    {
        var row = new OrderLedgerItemDto(Guid.NewGuid(), "Data", "البيانات", "A", "أ", 50m, 10m, 40m, "DEMO-1",
            new DateTime(2026, 11, 1, 9, 30, 0, DateTimeKind.Utc));

        var bytes = LedgerCsv.Build([row]);

        var bom = Encoding.UTF8.GetPreamble();
        Assert.Equal(bom, bytes.Take(bom.Length));
        var lines = Encoding.UTF8.GetString(bytes, bom.Length, bytes.Length - bom.Length)
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(ApprovedHeader, lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Equal("\"DEMO-1\",\"Data\",\"البيانات\",50.00,10.00,40.00,2026-11-01 09:30:00", lines[1]);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ar")]
    [InlineData("ar-SA")]
    public void LedgerCsv_KeepsSevenColumns_WhateverTheCulture(string culture)
    {
        var row = new OrderLedgerItemDto(Guid.NewGuid(), "Data", "البيانات", "A", "أ", 49.5m, 9.9m, 39.6m, "DEMO-2",
            new DateTime(2026, 11, 1, 9, 30, 0, DateTimeKind.Utc));
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var text = Encoding.UTF8.GetString(LedgerCsv.Build([row]));

            Assert.Contains(",49.50,9.90,39.60,2026-11-01 09:30:00", text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void LedgerCsvHeader_IsAsciiWithoutSpacesOrPercentages()
    {
        Assert.Equal(ApprovedHeader, LedgerCsv.Header);
        Assert.All(LedgerCsv.Header, c => Assert.True(c < 128 && c != ' ' && c != '%'));
        Assert.DoesNotContain("Percent", LedgerCsv.Header, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(AppRoles.Admin, "/admin/auditandfinance/export-csv")]
    [InlineData(AppRoles.Instructor, "/instructor/analytics/export-csv")]
    public async Task BothLedgerExports_SendTheSharedCsv(string role, string url)
    {
        await using var site = new SignedInSite();
        var userId = role == AppRoles.Instructor ? await site.CreateInstructorWithProfileAsync() : await site.CreateUserAsync();
        using var browser = site.Browser(userId, role);

        var response = await browser.GetAsync(url);
        var bytes = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var bom = Encoding.UTF8.GetPreamble();
        Assert.Equal(bom, bytes.Take(bom.Length));
        var text = Encoding.UTF8.GetString(bytes, bom.Length, bytes.Length - bom.Length);
        Assert.Equal(ApprovedHeader, text.Split(Environment.NewLine)[0]);
        Assert.DoesNotContain("Percent", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("%", text, StringComparison.Ordinal);
    }
}
