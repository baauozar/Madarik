using System.Text.RegularExpressions;
using System.Xml.Linq;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The design rule: no text symbols and no emoji in the interface, and the toast type is set explicitly.
/// The toast type used to be guessed from a symbol at the start of the text (⚠ = warning), and the symbols showed to the user.
/// </summary>
public sealed class ToastAndTextRulesTests
{
    // Arrows, technical symbols, miscellaneous symbols, emoji and the variation selector, and the bullet • (the approved separator in the interface is ·).
    private static readonly Regex BannedSymbol = new(
        "[•←-⇿⌀-⏿☀-➿⬀-⯿️]|[\uD83C-\uD83E][\uDC00-\uDFFF]",
        RegexOptions.Compiled);

    private static string RepoRoot() => RepoPaths.Root;

    [Theory]
    [InlineData("SharedResource.en.resx")]
    [InlineData("SharedResource.ar.resx")]
    public void ResourceStrings_HaveNoSymbolsOrEmoji(string file)
    {
        var path = Path.Combine(RepoRoot(), "src", "Madarik.WebUI", "Resources", file);
        var offenders = XDocument.Load(path).Root!
            .Elements("data")
            .Select(d => (Key: (string?)d.Attribute("name"), Value: (string?)d.Element("value") ?? ""))
            .Where(e => BannedSymbol.IsMatch(e.Value))
            .Select(e => e.Key)
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("SharedResource.en.resx")]
    [InlineData("SharedResource.ar.resx")]
    public void EveryValidationTextKey_ExistsInResources(string file)
    {
        var root = RepoRoot();
        var keys = XDocument.Load(Path.Combine(root, "src", "Madarik.WebUI", "Resources", file)).Root!
            .Elements("data").Select(d => (string?)d.Attribute("name")).ToHashSet();
        var used = Directory.EnumerateFiles(Path.Combine(root, "src", "Madarik.Application"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"WithText\(""(Val_[A-Za-z]+)""").Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();

        Assert.NotEmpty(used);
        Assert.All(used, k => Assert.Contains(k, keys));
    }

    [Fact]
    public void SetNotice_StoresMessageAndExplicitType()
    {
        var tempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider());

        MadarikControllerBase.SetNotice(tempData, "Coupon not found.", ToastKind.Warning);

        Assert.Equal("Coupon not found.", tempData[MadarikControllerBase.NoticeKey]);
        Assert.Equal("warning", tempData[MadarikControllerBase.ToastTypeKey]);
    }

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
