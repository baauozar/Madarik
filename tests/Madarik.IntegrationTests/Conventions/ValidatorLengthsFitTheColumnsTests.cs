using FluentValidation;
using FluentValidation.Validators;
using Madarik.Application;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// A command that accepts more characters than its column fails at save with a 500 (SQL Server truncation),
/// which SQLite and EF InMemory never show. Each command is matched to the entity its name carries
/// (UpdateCourseSectionCommand -> CourseSection, the longest entity name in it); every MaximumLength / Length rule
/// on a property that entity also has must fit the column's max length.
/// </summary>
public sealed class ValidatorLengthsFitTheColumnsTests
{
    private static AppDbContext Model() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase($"Model_{Guid.NewGuid():N}").Options);

    private static int? MaxOf(IPropertyValidator validator) => validator switch
    {
        ILengthValidator length when length.Max > 0 => length.Max,
        _ => null
    };

    [Fact]
    public void EveryCommandMaxLength_FitsItsColumn()
    {
        using var db = Model();
        var entities = db.Model.GetEntityTypes().Where(e => !e.IsOwned()).ToList();
        var validators = typeof(DependencyInjection).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition() == typeof(AbstractValidator<>));

        var problems = new List<string>();
        var compared = 0;
        foreach (var validatorType in validators)
        {
            var command = validatorType.BaseType!.GetGenericArguments()[0];
            if (!command.Name.EndsWith("Command", StringComparison.Ordinal))
                continue; // a query saves nothing
            var entity = entities
                .Where(e => command.Name.Contains(e.ClrType.Name, StringComparison.Ordinal))
                .OrderByDescending(e => e.ClrType.Name.Length)
                .FirstOrDefault();
            if (entity is null || validatorType.GetConstructor(Type.EmptyTypes) is null)
                continue;

            var descriptor = ((IValidator)Activator.CreateInstance(validatorType)!).CreateDescriptor();
            foreach (var member in descriptor.GetMembersWithValidators())
            {
                var column = entity.FindProperty(member.Key)?.GetMaxLength();
                if (column is null or < 0)
                    continue; // unbounded (nvarchar(max), e.g. encrypted columns)
                foreach (var (validator, _) in member)
                {
                    if (MaxOf(validator) is not { } max)
                        continue;
                    compared++;
                    if (max > column)
                        problems.Add($"{command.Name}.{member.Key}: validator allows {max}, column {entity.ClrType.Name}.{member.Key} holds {column}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // A broken name match or descriptor API would compare nothing and pass.
        Assert.True(compared >= 40, $"only {compared} length rules were compared");
    }
}
