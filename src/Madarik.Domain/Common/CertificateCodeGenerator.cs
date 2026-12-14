using System.Security.Cryptography;

namespace Madarik.Domain.Common;

public static class CertificateCodeGenerator
{
    private const string CrockfordAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    // 2.1 16 random Crockford base32 characters grouped: MDK-XXXX-XXXX-XXXX-XXXX
    public static string GenerateCode()
    {
        Span<char> raw = stackalloc char[16];
        for (int i = 0; i < 16; i++)
        {
            raw[i] = CrockfordAlphabet[RandomNumberGenerator.GetInt32(CrockfordAlphabet.Length)];
        }

        return $"MDK-{raw[..4]}-{raw.Slice(4, 4)}-{raw.Slice(8, 4)}-{raw.Slice(12, 4)}";
    }
}
