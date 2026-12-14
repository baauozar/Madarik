using System.Security.Cryptography;

namespace Madarik.Domain.Common;

public static class CouponCodeGenerator
{
    // Crockford base32: no I, L, O, U, so a code read aloud or typed from print is not misread
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    // MDK-XXXX-XXXX-XXXX: 12 random characters = 60 bits, not guessable by trying codes at checkout
    public static string Generate()
    {
        Span<char> raw = stackalloc char[12];
        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return $"MDK-{raw[..4]}-{raw.Slice(4, 4)}-{raw.Slice(8, 4)}";
    }
}
