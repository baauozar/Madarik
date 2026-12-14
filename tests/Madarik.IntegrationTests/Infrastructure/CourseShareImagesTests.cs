using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Security;
using Madarik.Infrastructure.ShareImages;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>one 1200 × 630 share image per course and language, drawn in the background and stored under uploads.</summary>
public sealed class CourseShareImagesTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "madarik-og-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }

    private sealed class TempWebHostEnvironment(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
        public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static CourseShareCard Card(bool arabic, string title, byte[]? cover = null, bool svg = true)
        => new(arabic, title, arabic ? "أساسيات البرمجة" : "Programming basics", arabic ? "عمر بركات" : "Omar Barakat", 10, 384, 0m, cover, svg);

    private static byte[] CSharpCover() => File.ReadAllBytes(Path.Combine(RepoPaths.Root, "src", "Madarik.WebUI", "wwwroot", "img", "courses", "csharp.svg"));

    [Fact]
    public void AnArabicTitle_KeepsCSharpAsOneLeftToRightRun_AtTheEndOfTheLine()
    {
        var (_, lines) = CourseShareImageRenderer.LayoutTitle("أساسيات لغة C#", rtl: true);

        var line = Assert.Single(lines);
        var placed = ShareText.Place(line, startEdge: 1064, rtlParagraph: true, size: 60);
        var csharp = Assert.Single(placed, p => p.Word.Text == "C#");
        var language = Assert.Single(placed, p => p.Word.Text == "لغة");
        Assert.False(csharp.Word.Rtl);
        // Read right to left: «أساسيات» then «لغة» then «C#», so C# is the leftmost word ...
        Assert.True(csharp.X < language.X);
        Assert.Equal(csharp.X, placed.Min(p => p.X));
        // ... and inside it the "C" comes before the "#" (never «#C»).
        var glyphs = csharp.Word.Shaped;
        Assert.Equal(2, glyphs.Codepoints.Length);
        Assert.True(glyphs.Points[0].X < glyphs.Points[1].X);
        Assert.Equal(csharp.Word.Font.GetGlyphs("C")[0], (ushort)glyphs.Codepoints[0]);
    }

    [Fact]
    public void ArabicLetters_AreJoined_NotDrawnAsSeparateLetters()
    {
        var word = ShareText.Shape("لغة", rtl: true, SKColors.Black, ShareWeight.Medium, 60);
        var isolated = word.Font.GetGlyphs("لغة");

        // HarfBuzz picks the joined (initial / medial / final) forms, which differ from the isolated glyphs Skia maps one by one.
        Assert.NotEqual(isolated.Select(g => (uint)g).OrderBy(g => g), word.Shaped.Codepoints.OrderBy(g => g));
    }

    [Fact]
    public void ANumberJoinedToAnArabicLetter_KeepsItsDigitsInOrder()
    {
        var word = ShareText.Shape("و24", rtl: true, SKColors.Black, ShareWeight.Regular, 22);

        Assert.Equal(2, word.Pieces.Count);
        var number = word.Pieces[1];
        var two = number.Font.GetGlyphs("2")[0];
        var four = number.Font.GetGlyphs("4")[0];
        Assert.Equal([two, four], number.Shaped.Codepoints.Select(g => (ushort)g));
        Assert.True(number.Shaped.Points[0].X < number.Shaped.Points[1].X);
    }

    [Fact]
    public void ALongTitle_StepsDownTo52px_AndIsCutAtAWordWithAnEllipsis_AfterThreeLines()
    {
        const string longTitle = "Data Structures: Stacks and Queues, from Arrays to Real Problems, with Practice Sets, Worked Examples and a Final Project";

        var (size, lines) = CourseShareImageRenderer.LayoutTitle(longTitle, rtl: false);

        Assert.Equal(52, size);
        Assert.Equal(3, lines.Count);
        Assert.EndsWith(ShareText.Ellipsis, lines[^1].Words[^1].Text);
        Assert.All(lines, l => Assert.True(l.Width <= 640, $"line width {l.Width}"));
        // Cut at a word: every word shown is a whole word of the title.
        var titleWords = longTitle.Split(' ');
        Assert.All(lines.SelectMany(l => l.Words), w => Assert.Contains(w.Text.TrimEnd('…'), titleWords));
    }

    [Fact]
    public void AShortTitle_KeepsTheLargeSize()
    {
        Assert.Equal(64, CourseShareImageRenderer.LayoutTitle("ASP.NET Core MVC Fundamentals", rtl: false).Size);
        Assert.Equal(60, CourseShareImageRenderer.LayoutTitle("أساسيات لغة C#", rtl: true).Size);
    }

    [Theory]
    [InlineData(true, "أساسيات لغة C#")]
    [InlineData(false, "Data Structures: Stacks and Queues, from Arrays to Real Problems, with Practice Sets and Worked Examples")]
    [InlineData(true, "هياكل البيانات: المكدسات والطوابير من المصفوفات إلى مسائل حقيقية مع تمارين وأمثلة محلولة ومشروع نهائي كامل")]
    public void TheImage_IsA1200By630Png_UnderTheSizeBudget(bool arabic, string title)
    {
        var png = CourseShareImageRenderer.Render(Card(arabic, title, CSharpCover()));

        using var decoded = SKBitmap.Decode(png);
        Assert.Equal(1200, decoded.Width);
        Assert.Equal(630, decoded.Height);
        Assert.True(png.Length < 300 * 1024, $"{png.Length} bytes");
        // The paper colour fills the corner away from the orbit and the text.
        Assert.Equal(SKColor.Parse("#F4EFE6"), decoded.GetPixel(arabic ? 1190 : 10, 620));
    }

    [Theory]
    [InlineData(10, true, "10 دروس")]
    [InlineData(2, true, "درسان")]
    [InlineData(11, true, "11 درساً")]
    [InlineData(1, false, "1 lesson")]
    public void TheLessonsChip_UsesTheCountedForm(int lessons, bool arabic, string expected)
        => Assert.Equal(expected, CourseShareImageRenderer.Chips(Card(arabic, "T") with { LessonCount = lessons }).First());

    [Theory]
    [InlineData(84, true, "ساعة واحدة و24 دقيقة")]
    [InlineData(384, true, "6 ساعات و24 دقيقة")]
    [InlineData(84, false, "1 hr 24 min")]
    [InlineData(45, false, "45 min")]
    public void TheLengthChip_ReadsNaturally(int minutes, bool arabic, string expected)
        => Assert.Equal(expected, CourseShareImageRenderer.Length(minutes, arabic));

    [Theory]
    [InlineData("/uploads/../../secret.txt")]
    [InlineData("/img/../../appsettings.json")]
    [InlineData("https://evil.example/cover.png")]
    [InlineData("//evil.example/cover.png")]
    public void ACoverOutsideTheSiteFolders_IsNeverRead(string url)
    {
        var store = new CourseShareImageStore(new TempWebHostEnvironment(_temp), Config());
        Assert.Null(store.CoverFile(url));
    }

    [Fact]
    public void AnSvgUnderUploads_IsNeverDrawn_ThePlaceholderIs()
    {
        var env = new TempWebHostEnvironment(_temp);
        var covers = Path.Combine(env.WebRootPath, "img", "courses");
        var uploads = Path.Combine(env.WebRootPath, "uploads", "courses");
        Directory.CreateDirectory(covers);
        Directory.CreateDirectory(uploads);
        File.WriteAllBytes(Path.Combine(covers, "csharp.svg"), CSharpCover());
        File.WriteAllBytes(Path.Combine(covers, "course-placeholder-1.svg"), CSharpCover());
        File.WriteAllBytes(Path.Combine(uploads, "planted.svg"), CSharpCover());
        File.WriteAllBytes(Path.Combine(uploads, "cover.webp"), [1, 2, 3]);
        var store = new CourseShareImageStore(env, Config());
        var placeholder = Path.Combine(covers, "course-placeholder-1.svg");

        Assert.Equal((placeholder, true), store.ResolveCover("/uploads/courses/planted.svg"));
        Assert.Equal((placeholder, true), store.ResolveCover("https://evil.example/cover.svg"));
        Assert.Equal((placeholder, true), store.ResolveCover("/uploads/courses/missing.webp"));
        Assert.Equal((placeholder, true), store.ResolveCover(null));
        Assert.Equal((Path.Combine(uploads, "cover.webp"), false), store.ResolveCover("/uploads/courses/cover.webp"));
        Assert.Equal((Path.Combine(covers, "csharp.svg"), true), store.ResolveCover("/img/courses/csharp.svg"));
    }

    [Fact]
    public async Task APublishedCourse_IsDrawnOnce_InBothLanguages_AndAgainOnlyWhenItsTitleChanges()
    {
        var env = new TempWebHostEnvironment(_temp);
        Directory.CreateDirectory(Path.Combine(env.WebRootPath, "img", "courses"));
        File.WriteAllBytes(Path.Combine(env.WebRootPath, "img", "courses", "csharp.svg"), CSharpCover());
        var store = new CourseShareImageStore(env, Config());
        var databaseName = $"Og_{Guid.NewGuid():N}";
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(databaseName))
            .BuildServiceProvider();
        var worker = new CourseShareImageWorker(services.GetRequiredService<IServiceScopeFactory>(), store, NullLogger<CourseShareImageWorker>.Instance);

        Course published, draft;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category("Programming basics", "أساسيات البرمجة", "basics");
            var instructor = new InstructorProfile("Omar Barakat", "عمر بركات", "T", "ل", "B", "ن", "B", "ن", null, "instructor");
            published = new Course("C# Fundamentals", "أساسيات لغة C#", "csharp", "Valid description.", "وصف صالح للدورة.", 0m,
                "/img/courses/csharp.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, status: CourseStatus.Published);
            draft = new Course("Draft", "مسودة", "draft", "Valid description.", "وصف صالح للدورة.", 0m,
                "/img/courses/csharp.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, status: CourseStatus.Draft);
            db.AddRange(category, instructor, published, draft);
            await db.SaveChangesAsync();
        }

        Assert.Equal(2, await worker.RenderMissingAsync(default));
        Assert.Equal(0, await worker.RenderMissingAsync(default));   // drawn once

        var arabicPath = store.StoredPath(published.Id, arabic: true);
        Assert.StartsWith("/uploads/og/", arabicPath);
        Assert.NotEqual(arabicPath, store.StoredPath(published.Id, arabic: false));
        Assert.Null(store.StoredPath(draft.Id, arabic: true));
        Assert.True(File.Exists(Path.Combine(UploadStorage.ResolveRoot(Config(), env), "og", Path.GetFileName(arabicPath!))));

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var course = await db.Courses.SingleAsync(c => c.Id == published.Id);
            db.Entry(course).Property(c => c.TitleAr).CurrentValue = "أساسيات لغة C# من الصفر";
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await worker.RenderMissingAsync(default));   // only the Arabic card shows the Arabic title
        Assert.NotEqual(arabicPath, store.StoredPath(published.Id, arabic: true));
        Assert.Single(Directory.GetFiles(Path.Combine(UploadStorage.ResolveRoot(Config(), env), "og"), $"{published.Id:N}-ar-*.png"));

        // A restart reads the folder again and keeps serving what was drawn.
        Assert.Equal(store.StoredPath(published.Id, arabic: true), new CourseShareImageStore(env, Config()).StoredPath(published.Id, arabic: true));

        // Audit R12: once the course leaves the catalogue, the next pass deletes its images.
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var course = await db.Courses.SingleAsync(c => c.Id == published.Id);
            course.ChangeStatusByAdmin(CourseStatus.Archived);
            await db.SaveChangesAsync();
        }
        Assert.Equal(0, await worker.RenderMissingAsync(default));
        Assert.Null(store.StoredPath(published.Id, arabic: true));
        Assert.Null(store.StoredPath(published.Id, arabic: false));
        Assert.Empty(Directory.GetFiles(Path.Combine(UploadStorage.ResolveRoot(Config(), env), "og"), $"{published.Id:N}-*.png"));
    }

    private static IConfiguration Config() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [UploadStorage.ConfigKey] = null })
        .Build();
}
