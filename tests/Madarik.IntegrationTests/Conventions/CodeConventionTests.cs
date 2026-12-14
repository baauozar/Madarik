// Source conventions a reviewer would otherwise have to check by hand: namespaces follow folders, files are named properly,
// every validator sits next to what it validates, no stale "// Path:" headers, tests are named after behaviour.
using System.Reflection;
using System.Text.RegularExpressions;
using FluentValidation;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

public sealed partial class CodeConventionTests
{
    private static string RepoRoot() => RepoPaths.Root;

    private static readonly string[] Skipped = ["bin", "obj", "Migrations", "node_modules", "wwwroot"];

    private static IEnumerable<string> SourceFiles(string relativeDir, string pattern) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), relativeDir), pattern, SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(RepoRoot(), f).Split(Path.DirectorySeparatorChar).Any(Skipped.Contains));

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex NamespaceDeclaration();

    [Theory]
    [InlineData("src/Madarik.Domain", "Madarik.Domain")]
    [InlineData("src/Madarik.Application", "Madarik.Application")]
    [InlineData("src/Madarik.Infrastructure", "Madarik.Infrastructure")]
    [InlineData("src/Madarik.WebUI", "Madarik.WebUI")]
    [InlineData("tests/Madarik.IntegrationTests", "Madarik.IntegrationTests")]
    public void Namespaces_FollowTheFolders(string projectDir, string rootNamespace)
    {
        var projectPath = Path.Combine(RepoRoot(), projectDir);
        // A file with no namespace used to count as correct (BlogCommentConfiguration slipped through). Only these may have
        // none: global usings, and the top-level entry point (Program stays global for WebApplicationFactory<Program>).
        string[] noNamespaceAllowed = ["GlobalUsings.cs", "Program.cs"];
        var wrong = SourceFiles(projectDir, "*.cs")
            .Where(f => !noNamespaceAllowed.Contains(Path.GetFileName(f)))
            .Select(f =>
            {
                var m = NamespaceDeclaration().Match(File.ReadAllText(f));
                var folder = Path.GetRelativePath(projectPath, Path.GetDirectoryName(f)!);
                var expected = folder == "." ? rootNamespace : rootNamespace + "." + folder.Replace(Path.DirectorySeparatorChar, '.');
                return (File: Path.GetRelativePath(RepoRoot(), f), Actual: m.Success ? m.Groups[1].Value : "(no namespace)", Expected: expected);
            })
            .Where(x => x.Actual != x.Expected)
            .Select(x => $"{x.File}: {x.Actual} (expected {x.Expected})")
            .ToList();

        Assert.Empty(wrong);
    }

    [Fact]
    public void SourceFiles_HavePascalCaseNames()
    {
        var bad = SourceFiles("src", "*.cs").Concat(SourceFiles("tests", "*.cs"))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => n!.Length > 3 && (n == n.ToUpperInvariant() || char.IsLower(n[0])))
            .ToList();

        Assert.Empty(bad);
    }

    /// <summary>A validator lives in the file of the command/query it validates, or in &lt;Command&gt;Validator.cs beside it.</summary>
    [Fact]
    public void EveryValidator_SitsNextToWhatItValidates()
    {
        var root = RepoRoot();
        var appFiles = SourceFiles("src/Madarik.Application", "*.cs").ToList();
        var texts = appFiles.ToDictionary(f => f, File.ReadAllText);

        var validators = typeof(Madarik.Application.DependencyInjection).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition() == typeof(AbstractValidator<>))
            .ToList();
        Assert.NotEmpty(validators);

        var misplaced = new List<string>();
        foreach (var v in validators)
        {
            var target = v.BaseType!.GetGenericArguments()[0].Name;
            var validatorFile = texts.FirstOrDefault(kv => Regex.IsMatch(kv.Value, $@"\bclass\s+{v.Name}\b")).Key;
            var targetFile = texts.FirstOrDefault(kv => Regex.IsMatch(kv.Value, $@"\b(record|class)\s+{target}\b")).Key;
            if (validatorFile is null || targetFile is null)
                continue; // test-only or nested types
            var besideIt = Path.GetDirectoryName(validatorFile) == Path.GetDirectoryName(targetFile)
                           && Path.GetFileNameWithoutExtension(validatorFile) == v.Name;
            if (validatorFile != targetFile && !besideIt)
                misplaced.Add($"{v.Name} is in {Path.GetRelativePath(root, validatorFile)}, {target} in {Path.GetRelativePath(root, targetFile)}");
        }

        Assert.Empty(misplaced);
    }

    [Fact]
    public void NoPathHeaderComments()
    {
        var withHeader = SourceFiles("src", "*.*").Concat(SourceFiles("tests", "*.*"))
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal))
            .Where(f => File.ReadLines(f).Take(2).Any(l => Regex.IsMatch(l, @"^\s*(//|@\*)\s*Path:")))
            .Select(f => Path.GetRelativePath(RepoRoot(), f))
            .ToList();

        Assert.Empty(withHeader);
    }

    [Fact]
    public void TestClasses_AreNamedAfterBehaviour_NotReviewRounds()
    {
        var rounds = Assembly.GetExecutingAssembly().GetTypes()
            .Where(t => Regex.IsMatch(t.Name, @"Round\d+"))
            .Select(t => t.Name)
            .ToList();

        Assert.Empty(rounds);
    }
}
