using Madarik.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using SkiaSharp;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>Uploaded files are saved in the Storage:UploadsPath folder outside the publish folder, and the public link stays /uploads/...</summary>
public sealed class UploadStorageTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "madarik-uploads-" + Guid.NewGuid().ToString("N"));

    private sealed class TempWebHostEnvironment(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
        public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration Config(string? uploadsPath) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [UploadStorage.ConfigKey] = uploadsPath })
        .Build();

    [Fact]
    public void IsInside_RefusesASiblingFolderThatSharesTheRootsName()
    {
        var root = Path.Join(_temp, "uploads");
        Assert.True(UploadStorage.IsInside(root, Path.Join(root, "avatars", "a.webp")));
        Assert.False(UploadStorage.IsInside(root, root + "-evil"));
        Assert.False(UploadStorage.IsInside(root, Path.Join(root + "-evil", "a.webp")));
    }

    [Fact]
    public void ResolveRoot_Empty_FallsBackToWwwrootUploads()
    {
        var env = new TempWebHostEnvironment(_temp);
        Assert.Equal(Path.GetFullPath(Path.Combine(_temp, "wwwroot", "uploads")), UploadStorage.ResolveRoot(Config(null), env));
    }

    [Fact]
    public void ResolveRoot_Relative_ResolvesAgainstContentRoot()
    {
        var env = new TempWebHostEnvironment(_temp);
        Assert.Equal(Path.GetFullPath(Path.Combine(_temp, "data", "uploads")), UploadStorage.ResolveRoot(Config("data/uploads"), env));
    }

    [Fact]
    public async Task SaveSecureImage_WritesUnderConfiguredRoot_AndReturnsUploadsUrl()
    {
        var root = Path.Combine(_temp, "outside-site");
        var service = new SecureFileStorageService(new TempWebHostEnvironment(_temp), Config(root));

        using var bitmap = new SKBitmap(40, 30);
        bitmap.Erase(SKColors.SteelBlue);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        using var input = new MemoryStream(data.ToArray());

        var url = await service.SaveSecureImageAsync(input, "x.png", input.Length, "../courses");

        Assert.StartsWith("/uploads/courses/", url);
        Assert.True(File.Exists(Path.Combine(root, "courses", Path.GetFileName(url))));
        Assert.False(Directory.Exists(Path.Combine(_temp, "wwwroot", "uploads")));
    }

    [Fact]
    public async Task DeleteUploadedImage_RemovesOnlyFilesThisSiteUploaded()
    {
        var root = Path.Combine(_temp, "outside-site");
        var service = new SecureFileStorageService(new TempWebHostEnvironment(_temp), Config(root));

        using var bitmap = new SKBitmap(40, 30);
        bitmap.Erase(SKColors.SteelBlue);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        using var input = new MemoryStream(data.ToArray());
        var url = await service.SaveSecureImageAsync(input, "x.png", input.Length, "courses");

        // Not from a site upload: a seed image, a path outside the folder, a name that is not a GUID. All are left alone.
        var bystander = Path.Combine(root, "courses", "keep.webp");
        await File.WriteAllBytesAsync(bystander, [1]);
        foreach (var other in new[] { "/img/courses/course-architecture.svg", "/uploads/../courses/keep.webp", "/uploads/courses/keep.webp", null })
            await service.DeleteUploadedImageAsync(other);
        Assert.True(File.Exists(bystander));

        await service.DeleteUploadedImageAsync(url);
        Assert.False(File.Exists(Path.Combine(root, "courses", Path.GetFileName(url))));
    }

    [Fact]
    public async Task SaveSecureImage_NotAnImage_IsAFriendlyBusinessRule_NotA500()
    {
        var service = new SecureFileStorageService(new TempWebHostEnvironment(_temp), Config(Path.Combine(_temp, "u")));
        using var input = new MemoryStream("this is not an image at all"u8.ToArray());

        await Assert.ThrowsAsync<Madarik.Domain.Exceptions.BusinessRuleException>(
            () => service.SaveSecureImageAsync(input, "x.png", input.Length, "courses"));
    }

    /// <summary>
    /// F22: one decode holds up to ~100 MB of native memory, and the request limit counts posts, not how many run at once.
    /// With every re-encode seat taken, another upload waits for a seat instead of decoding alongside.
    /// </summary>
    [Fact]
    public async Task AnUpload_WaitsForAReencodeSeat_WhenEverySeatIsTaken()
    {
        var service = new SecureFileStorageService(new TempWebHostEnvironment(_temp), Config(Path.Combine(_temp, "gated")));
        using var bitmap = new SKBitmap(40, 30);
        bitmap.Erase(SKColors.SteelBlue);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        using var input = new MemoryStream(data.ToArray());

        for (var i = 0; i < SecureFileStorageService.MaxParallelReencodes; i++)
            await SecureFileStorageService.ReencodeGate.WaitAsync();
        Task<string> upload;
        try
        {
            upload = service.SaveSecureImageAsync(input, "x.png", input.Length, "courses");
            await Task.Delay(300);   // a real wait: the upload must still be queued behind the taken seats
            Assert.False(upload.IsCompleted, "the upload decoded while every seat was taken");
        }
        finally
        {
            SecureFileStorageService.ReencodeGate.Release(SecureFileStorageService.MaxParallelReencodes);
        }

        Assert.StartsWith("/uploads/courses/", await upload.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }
}
