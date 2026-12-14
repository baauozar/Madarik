namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Proves that a coupon code was made by the site's generator for this admin, recently. The token travels with the code in
/// the create form, so an unsaved code is never stored anywhere; a hand-made code has no valid token and is refused.
/// </summary>
public interface ICouponCodeSigner
{
    string Sign(string code, string userId);

    /// <summary>False for a missing, tampered, expired or another admin's token, or one made for a different code.</summary>
    bool IsValid(string code, string? token, string? userId);
}
