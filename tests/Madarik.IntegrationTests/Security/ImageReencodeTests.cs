using Madarik.Infrastructure.Security;
using SkiaSharp;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>Uploaded images are re-encoded: the original file bytes are not kept (EXIF, appended payload, polyglot files).</summary>
public sealed class ImageReencodeTests
{
    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void ValidImage_BecomesWebp_AndAppendedPayloadIsGone()
    {
        var marker = "<script>alert('polyglot')</script>"u8.ToArray();
        var input = Png(40, 30).Concat(marker).ToArray();

        var output = SecureFileStorageService.ReencodeAsWebp(new MemoryStream(input));

        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(output, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(output, 8, 4));
        Assert.Equal(-1, output.AsSpan().IndexOf(marker));

        using var decoded = SKBitmap.Decode(output);
        Assert.Equal((40, 30), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void BytesThatAreNotAnImage_AreRejected()
    {
        var fake = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8 }; // PNG signature only
        Assert.Throws<InvalidOperationException>(() => SecureFileStorageService.ReencodeAsWebp(new MemoryStream(fake)));
    }
}
