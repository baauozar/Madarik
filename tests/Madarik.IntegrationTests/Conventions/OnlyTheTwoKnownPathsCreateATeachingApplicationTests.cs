using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Approval copies an application's title and bios into the public profile, and only the two creators' validators refuse
/// hidden direction marks (R5-SEC-01). A third path that built an <c>InstructorApplication</c> would skip them, so it fails
/// here until it is reviewed and listed.
/// </summary>
public sealed partial class OnlyTheTwoKnownPathsCreateATeachingApplicationTests
{
    private static readonly string[] AllowedCreators =
    [
        Path.Combine("src", "Madarik.Application", "Features", "Account", "AccountRegistrationCommands.cs"),   // RegisterAccountCommandHandler.NewApplication
        Path.Combine("src", "Madarik.Application", "Features", "Student", "TeachingApplicationFeatures.cs"),   // ReapplyToTeachCommandHandler
    ];

    // Also the target-typed forms: `=> new(` after a method returning the entity, and `InstructorApplications.Add(new(`.
    [GeneratedRegex(@"\bnew\s+InstructorApplication\s*\(|\bInstructorApplication\s+\w+\s*\([^)]*\)\s*=>\s*new\s*\(|\bInstructorApplications\s*\.\s*Add(Async)?\s*\(\s*new\s*\(")]
    private static partial Regex Creation();

    [Fact]
    public void InstructorApplication_IsCreatedOnlyByTheSignUpAndReapplyHandlers()
    {
        string[] skipped = ["bin", "obj", "Migrations", "node_modules", "wwwroot"];
        var creators = Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(skipped.Contains))
            .Where(f => Creation().IsMatch(File.ReadAllText(Path.Combine(RepoPaths.Root, f))))
            .ToList();

        Assert.Equal(AllowedCreators.Order(StringComparer.Ordinal), creators.Order(StringComparer.Ordinal));   // the scan really finds both
    }

    [Theory]
    [InlineData("new InstructorApplication(userId, a, b, c, d, e, f)")]
    [InlineData("private static InstructorApplication NewApplication(string userId, string nameEn)\r\n        => new(\r\n            userId,")]
    [InlineData("db.InstructorApplications.Add(new(userId))")]
    public void TheScan_SeesEachWayOfBuildingOne(string code) => Assert.Matches(Creation(), code);

    [Fact]
    public void TheScan_IgnoresTheDeclarationAndTheDtos()
    {
        Assert.DoesNotMatch(Creation(), "public InstructorApplication(string applicantUserId)");
        Assert.DoesNotMatch(Creation(), "new InstructorApplicationItemDto(a.Id)");
    }
}
