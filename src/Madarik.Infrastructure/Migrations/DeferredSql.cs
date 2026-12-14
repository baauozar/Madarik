namespace Madarik.Infrastructure.Migrations;

/// <summary>
/// Raw SQL that reads or writes a column added earlier in the same migration. The idempotent script used in production
/// wraps each step in IF NOT EXISTS inside one batch, and SQL Server compiles a whole batch before it runs it, so a bare
/// statement naming the new column is refused with "Invalid column name". EXEC compiles the statement only when it runs.
/// </summary>
internal static class DeferredSql
{
    public static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');";
}
