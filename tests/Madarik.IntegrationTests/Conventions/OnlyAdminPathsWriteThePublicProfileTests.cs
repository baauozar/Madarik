using System.Reflection;
using System.Text.RegularExpressions;
using Madarik.Domain.Entities;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Publication gate: the public instructor profile text is written only by the admin's approval of
/// a change request, the admin's own edit and the seed. Any instructor-side path that wrote it would publish text no admin
/// has read, so a new caller of <see cref="InstructorProfile.UpdateProfile"/> fails here until it is reviewed and listed.
/// </summary>
public sealed partial class OnlyAdminPathsWriteThePublicProfileTests
{
    private static readonly string[] AllowedCallers =
    [
        Path.Combine("src", "Madarik.Application", "Features", "Instructors", "ProfileChanges", "ApproveInstructorProfileChangeCommand.cs"),
        Path.Combine("src", "Madarik.Application", "Features", "Instructors", "Commands", "UpdateInstructor", "UpdateInstructorCommand.cs"),
        Path.Combine("src", "Madarik.Infrastructure", "Seeding", "DatabaseSeeder.cs"),
    ];

    [GeneratedRegex(@"\.UpdateProfile\s*\(")]
    private static partial Regex UpdateProfileCall();

    [Fact]
    public void UpdateProfile_IsCalledOnlyByTheApprovalTheAdminEditAndTheSeed()
    {
        string[] skipped = ["bin", "obj", "Migrations", "node_modules", "wwwroot"];
        var callers = Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(skipped.Contains))
            .Where(f => File.ReadAllLines(Path.Combine(RepoPaths.Root, f))
                .Any(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && UpdateProfileCall().IsMatch(line)))
            .ToList();

        Assert.Contains(AllowedCallers[0], callers);   // the scan really finds the approval
        Assert.Empty(callers.Except(AllowedCallers));
    }

    [Fact]
    public void InstructorProfile_HasNoOtherMethodThatWritesItsText()
    {
        // Update/UpdateDetails used to be aliases of UpdateProfile: an alias would pass the scan above.
        var writers = typeof(InstructorProfile)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.GetParameters().Count(p => p.ParameterType == typeof(string)) >= 8)
            .Select(m => m.Name)
            .ToList();

        Assert.Equal([nameof(InstructorProfile.UpdateProfile)], writers);
    }

    [Fact]
    public void TheScan_SeesACallAndIgnoresTheDeclaration()
    {
        Assert.Matches(UpdateProfileCall(), "profile.UpdateProfile(a, b, c, d, e, f, g, h);");
        Assert.DoesNotMatch(UpdateProfileCall(), "public void UpdateProfile(");
    }
}
