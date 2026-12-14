using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// BaseEntity and AuditableEntity keep public setters for the interceptor, so nothing stopped a handler from writing
/// IsDeleted or DeletedBy itself (two curriculum deletes and the duplicate-review clean-up did). Handlers delete with
/// MarkDeleted() or Remove(); the interceptor stamps who and when, and owns the row versions.
/// </summary>
public sealed partial class HandlersLeaveAuditFieldsToTheInterceptorTests
{
    [GeneratedRegex(@"\.(IsDeleted|DeletedAtUtc|DeletedBy|CreatedAtUtc|CreatedBy|LastModifiedAtUtc|LastModifiedBy|RowVersion|EditVersion)\s*=[^=>]|[{,]\s*(IsDeleted|DeletedAtUtc|DeletedBy|CreatedAtUtc|CreatedBy|LastModifiedAtUtc|LastModifiedBy)\s*=[^=>]")]
    private static partial Regex AuditFieldAssignment();

    [Fact]
    public void ApplicationCode_NeverAssignsAuditOrSoftDeleteFields()
    {
        var sep = Path.DirectorySeparatorChar;
        var offenders = Directory.EnumerateFiles(RepoPaths.Src("Madarik.Application"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: line, Number: i + 1)))
            .Where(x => !x.Line.TrimStart().StartsWith("//", StringComparison.Ordinal) && AuditFieldAssignment().IsMatch(x.Line))
            .Select(x => $"{Path.GetRelativePath(RepoPaths.Root, x.File)}:{x.Number} {x.Line.Trim()}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheScan_KnowsEveryAuditField_TheBaseEntitiesDeclare()
    {
        // Names come from the entities, not from memory: the first version listed UpdatedAtUtc/UpdatedBy, which do not
        // exist, and missed LastModifiedAtUtc/LastModifiedBy. Id is set by constructors on purpose.
        var fields = typeof(Madarik.Domain.Common.AuditableEntity)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.SetMethod?.IsPublic == true && p.Name != nameof(Madarik.Domain.Common.BaseEntity.Id))
            .Select(p => p.Name)
            .ToList();

        Assert.NotEmpty(fields);
        Assert.All(fields, name => Assert.Matches(AuditFieldAssignment(), $"entity.{name} = value;"));
    }

    [Theory]
    [InlineData("question!.IsDeleted = true;")]
    [InlineData("extra.DeletedBy = request.StudentUserId;")]
    [InlineData("entity.RowVersion = bytes;")]
    [InlineData("course.LastModifiedBy = userId;")]
    [InlineData("new Course(...) { IsDeleted = true };")]
    [InlineData("new X { Title = t, CreatedBy = me }")]
    public void TheScan_CatchesADirectWrite(string line) => Assert.Matches(AuditFieldAssignment(), line);

    [Theory]
    [InlineData("if (x.IsDeleted == false)")]
    [InlineData(".Where(c => c.RowVersion != null)")]
    [InlineData("question!.MarkDeleted();")]
    [InlineData("new ItemDto(i.Id) { RowVersion = i.EditVersion.ToByteArray() }")]
    public void TheScan_IgnoresReadsAndComparisons(string line) => Assert.DoesNotMatch(AuditFieldAssignment(), line);
}
