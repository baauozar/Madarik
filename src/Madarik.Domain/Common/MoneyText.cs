using System.Globalization;

namespace Madarik.Domain.Common;

/// <summary>Dollar amounts with Western digits in both languages (email messages and the audit log), instead of typing "$" by hand everywhere.</summary>
public static class MoneyText
{
    public static string Usd(decimal amount) => string.Create(CultureInfo.InvariantCulture, $"{amount:N2} USD");
}
