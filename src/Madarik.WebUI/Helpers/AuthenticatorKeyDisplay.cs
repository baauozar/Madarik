using System.Text;
using System.Text.Encodings.Web;

namespace Madarik.WebUI.Helpers;

/// <summary>How a new authenticator key is shown on the security page: grouped for typing, and as a QR code.</summary>
public static class AuthenticatorKeyDisplay
{
    private const string Issuer = "Madarik Academy";

    /// <summary>"ABCDEFGH..." becomes "abcd efgh ..." (easier to type by hand).</summary>
    public static string Grouped(string key)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4)
        {
            sb.Append(key.AsSpan(i, Math.Min(4, key.Length - i)));
            if (i + 4 < key.Length) sb.Append(' ');
        }
        return sb.ToString().ToLowerInvariant();
    }

    /// <summary>The otpauth:// link of the key as a PNG data URI, drawn here (the key never goes to an outside QR service).</summary>
    public static string QrCodeDataUri(string accountName, string key)
    {
        var encoder = UrlEncoder.Default;
        var uri = $"otpauth://totp/{encoder.Encode(Issuer)}:{encoder.Encode(accountName)}?secret={key}&issuer={encoder.Encode(Issuer)}&digits=6";

        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data).GetGraphic(6);
        return "data:image/png;base64," + Convert.ToBase64String(png);
    }
}
