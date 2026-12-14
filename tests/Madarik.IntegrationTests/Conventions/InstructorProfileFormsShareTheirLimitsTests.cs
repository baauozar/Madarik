using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Areas.Instructor.Models;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The admin and the instructor edit the same profile row: a value one form accepts must not be refused by the other
/// (a 145-character title or a 700-character summary saved by the admin used to lock the instructor's own form).
/// </summary>
public sealed class InstructorProfileFormsShareTheirLimitsTests
{
    [Theory]
    [InlineData("FullNameEn")]
    [InlineData("FullNameAr")]
    [InlineData("TitleEn")]
    [InlineData("TitleAr")]
    [InlineData("BioSummaryEn")]
    [InlineData("BioSummaryAr")]
    public void TheAdminsAndTheInstructorsProfileForms_AcceptTheSameLengths(string field)
    {
        Assert.Equal(Limits(typeof(AdminCreateInstructorViewModel), field), Limits(typeof(InstructorProfileEditViewModel), field));
    }

    private static (int Min, int Max) Limits(Type model, string field)
    {
        var property = model.GetProperty(field) ?? throw new InvalidOperationException($"{model.Name}.{field}");
        int min = 0, max = int.MaxValue;
        foreach (var attribute in property.GetCustomAttributes<ValidationAttribute>())
        {
            switch (attribute)
            {
                case StringLengthAttribute s: min = Math.Max(min, s.MinimumLength); max = Math.Min(max, s.MaximumLength); break;
                case MinLengthAttribute m: min = Math.Max(min, m.Length); break;
                case MaxLengthAttribute m: max = Math.Min(max, m.Length); break;
            }
        }
        return (min, max);
    }
}
