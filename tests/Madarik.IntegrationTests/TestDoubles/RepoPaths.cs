using System.Xml.Linq;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>Repository paths for tests that read the source (code rules, translation files).</summary>
public static class RepoPaths
{
    public static string Root { get; } = FindRoot();

    public static string Src(params string[] parts) => Path.Combine([Root, "src", .. parts]);

    public static string WebUi(params string[] parts) => Path.Combine([Root, "src", "Madarik.WebUI", .. parts]);

    /// <summary>The keys of a translation file and their values in order (a duplicate appears twice).</summary>
    public static List<(string Key, string Value)> LoadResx(string file) =>
        XDocument.Load(WebUi("Resources", file)).Root!
            .Elements("data")
            .Select(d => ((string)d.Attribute("name")!, (string?)d.Element("value") ?? ""))
            .ToList();

    private static string FindRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Madarik.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Madarik.slnx not found above the test output folder.");
    }
}
