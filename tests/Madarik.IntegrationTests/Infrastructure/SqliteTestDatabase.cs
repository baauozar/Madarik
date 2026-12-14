using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Persistence.Interceptors;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// In-memory SQLite database with the real AuditAndOutboxInterceptor.
/// Unlike EF InMemory (used in NewDb()), it supports transactions, ExecuteUpdate/ExecuteDelete and unique indexes,
/// so tests reach the checkout, refund, soft delete, audit log and outbox paths.
/// </summary>
public sealed class SqliteTestDatabase : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public TimeProvider Clock { get; }

    private SqliteTestDatabase(SqliteConnection connection, DbContextOptions<AppDbContext> options, TimeProvider clock)
    {
        _connection = connection;
        _options = options;
        Clock = clock;
    }

    /// <param name="http">An HTTP request of a signed-in user, so the interceptor writes the activity log and audit fields in their name.</param>
    public static async Task<SqliteTestDatabase> CreateAsync(TimeProvider? clock = null, IHttpContextAccessor? http = null)
    {
        clock ??= TestClock.New();
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(); // the in-memory database lives as long as this connection

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .ReplaceService<IMigrationsSqlGenerator, SqliteCompatibleSqlGenerator>()
            .AddInterceptors(new AuditAndOutboxInterceptor(http ?? new HttpContextAccessor(), clock))
            .Options;

        var db = new SqliteTestDatabase(connection, options, clock);
        await using (var context = db.NewContext())
            await context.Database.EnsureCreatedAsync();
        return db;
    }

    /// <summary>A new context on the same database (to simulate a new request with no tracked entities).</summary>
    public AppDbContext NewContext() => new(_options);

    /// <summary>A context with extra interceptors (for example to simulate a competing request that saves before this one).</summary>
    public AppDbContext NewContext(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<AppDbContext>(_options).AddInterceptors(interceptors).Options);

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
}

/// <summary>
/// The model's filtered indexes are written for SQL Server; one uses N'' (Unicode literal), which SQLite rejects.
/// Test-only translation, so the production model needs no change.
/// </summary>
#pragma warning disable EF1001 // SqliteMigrationsSqlGenerator lives in an Internal namespace; acceptable for a test fixture.
internal sealed class SqliteCompatibleSqlGenerator(
    MigrationsSqlGeneratorDependencies dependencies,
    Microsoft.EntityFrameworkCore.Metadata.IRelationalAnnotationProvider annotations)
    : SqliteMigrationsSqlGenerator(dependencies, annotations)
{
    // SQL Server generates rowversion values; SQLite does not, so give RowVersion columns a random default.
    protected override void Generate(CreateTableOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        foreach (var column in operation.Columns.Where(c => c.Name == "RowVersion" && c.ClrType == typeof(byte[])))
            column.DefaultValueSql = "(randomblob(8))";
        base.Generate(operation, model, builder, terminate);
    }

    protected override void Generate(CreateIndexOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        if (operation.Filter is not null)
            operation.Filter = operation.Filter.Replace("N'", "'", StringComparison.Ordinal);
        base.Generate(operation, model, builder, terminate);
    }
}
#pragma warning restore EF1001
