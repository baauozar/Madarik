using Madarik.Application.Features.Account;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous]
[Route("culture")]
public sealed class CultureController(Mediator.ISender sender, TimeProvider clock, CultureCookie cultureCookie) : MadarikControllerBase
{
    [HttpGet("setculture")]
    [HttpPost("setculture")]
    [EnableRateLimiting("forms")]
    public async Task<IActionResult> SetCulture(
        string? culture,
        string? returnUrl = "/",
        CancellationToken ct = default)
    {
        var selectedCulture = string.Equals(culture, QueryCulture.Arabic, StringComparison.OrdinalIgnoreCase)
            ? QueryCulture.Arabic
            : QueryCulture.English;

        cultureCookie.Append(HttpContext, selectedCulture, clock.GetUtcNow());

        // A signed-in user: the language they choose is also their email language (not the language of whoever triggers the message).
        // POST only (with an antiforgery token): a GET link from another site (<img src=...>) used to change the user's email language.
        if (User.Identity?.IsAuthenticated == true && HttpMethods.IsPost(Request.Method))
            await sender.Send(new SetMyPreferredLanguageCommand(selectedCulture), ct);

        if (string.IsNullOrWhiteSpace(returnUrl) || !Url.IsLocalUrl(returnUrl))
            returnUrl = "/";

        // Raw Arabic in the address (a slug, a search word) must be percent-encoded: Kestrel refuses it in the Location header.
        return LocalRedirect(LocalUrl.Encode(InLanguage(returnUrl, selectedCulture)));
    }

    /// <summary>
    /// The page's address in the chosen language: Arabic is the bare address and English carries ?culture=en, so the
    /// address names the language and a cached page or a shared link shows it. Any culture already in the address goes,
    /// also under an encoded key (cultur%65=ar): the query is parsed, not split by hand.
    /// </summary>
    private static string InLanguage(string localUrl, string culture)
    {
        var hash = localUrl.IndexOf('#', StringComparison.Ordinal);
        var (beforeHash, fragment) = hash < 0 ? (localUrl, "") : (localUrl[..hash], localUrl[hash..]);
        var question = beforeHash.IndexOf('?', StringComparison.Ordinal);
        var (path, query) = question < 0 ? (beforeHash, "") : (beforeHash[..question], beforeHash[question..]);

        var inLanguage = QueryCulture.Replace(QueryHelpers.ParseQuery(query), culture == QueryCulture.English ? culture : null);
        return path + inLanguage.ToUriComponent() + fragment;
    }
}
