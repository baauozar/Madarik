using System.Globalization;
using System.Text;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The order ledger CSV shared by the admin and instructor exports. The header is ASCII with no percentages: the split is a
/// demo figure only, so the columns say "Demo" instead of naming a rate.
/// </summary>
public static class LedgerCsv
{
    public const string Header = "Reference,CourseTitleEn,CourseTitleAr,GrossAmountUSD,DemoPlatformShareUSD,DemoInstructorShareUSD,PaidAtUtc";

    /// <summary>UTF-8 with a BOM so Excel opens the Arabic titles correctly.</summary>
    public static byte[] Build(IEnumerable<OrderLedgerItemDto> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);

        foreach (var row in rows)
        {
            // SafeCsvCell neutralizes formulas (= + - @), not just quoting: the course title is typed by the instructor and opened in Excel.
            var refCell = SecuritySanitizer.SafeCsvCell(row.PaymentReference);
            var titleEnCell = SecuritySanitizer.SafeCsvCell(row.CourseTitleEn);
            var titleArCell = SecuritySanitizer.SafeCsvCell(row.CourseTitleAr);
            // Invariant: a culture with a comma decimal (or the Arabic one) would split an amount into two columns.
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{refCell},{titleEnCell},{titleArCell},{row.GrossAmount:F2},{row.PlatformShare:F2},{row.InstructorNetShare:F2},{row.PaidAtUtc:yyyy-MM-dd HH:mm:ss}"));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }
}
