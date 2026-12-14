using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Deleting an announcement, a quiz question or a note was one click while the deletes next to them asked first, and
/// granting a role (Admin one option away) was not confirmed. Role badges printed "Admin" in the Arabic UI. Two CSS rules
/// from the design rules and the RTL rules: muted text on a hovered row, and names forced left-to-right.
/// </summary>
public sealed partial class DestructiveActionsAreConfirmedTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [GeneratedRegex(@"<button\b[^>]*\btype=""submit""[^>]*>")]
    private static partial Regex SubmitButton();

    // Forms that are themselves the confirmation step: the reject form (opened from a disclosure, needs a written reason),
    // turning off 2FA (needs an app code) and deleting the account (password plus a checkbox).
    private static readonly string[] OwnConfirmation = ["Dx_ConfirmReject", "AccountSecurityIndex_TurnOff", "StudentProfileIndex_DeleteAccountButton"];

    /// <summary>An invariant over every view (and partial) in the site.</summary>
    [Fact]
    public void EveryDangerSubmit_AsksFirst()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoPaths.WebUi(), "*.cshtml", SearchOption.AllDirectories))
        {
            var html = File.ReadAllText(file);
            foreach (Match button in SubmitButton().Matches(html))
            {
                var tag = button.Value;
                var label = html.Substring(button.Index, Math.Min(200, html.Length - button.Index));
                if (tag.Contains("btn--danger", StringComparison.Ordinal) && !tag.Contains("data-confirm-submit", StringComparison.Ordinal)
                    && !OwnConfirmation.Any(key => label.Contains(key, StringComparison.Ordinal)))
                    offenders.Add($"{Path.GetRelativePath(RepoPaths.Root, file)}: {tag}");
            }
        }

        Assert.Empty(offenders);
    }

    private async Task<(string Id, string Email)> StudentAccountAsync()
    {
        var id = await site.CreateUserAsync("Omar Saleh", "عمر صالح");
        using var scope = site.Services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync(AppRoles.Student))
            Assert.True((await roles.CreateAsync(new IdentityRole(AppRoles.Student))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByIdAsync(id))!;
        Assert.True((await users.AddToRoleAsync(user, AppRoles.Student)).Succeeded);
        return (id, user.Email!);
    }

    [Fact]
    public async Task GrantingARole_AsksFirst_AndBadgesAreLocalized()
    {
        var (studentId, email) = await StudentAccountAsync();
        using var admin = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara Nasser", "سارة ناصر"), AppRoles.Admin);

        var users = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/users?q={Uri.EscapeDataString(email)}&culture=ar"));

        var grant = Regex.Match(users, $"<form[^>]*action=\"/admin/users/assign-role[?\"][^>]*>(?:(?!</form>).)*name=\"userId\" value=\"{studentId}\"(?:(?!</form>).)*</form>", RegexOptions.Singleline);
        Assert.True(grant.Success, "no grant-role form for the student");
        Assert.Matches(SubmitButton(), grant.Value);
        Assert.All(SubmitButton().Matches(grant.Value), button => Assert.Contains("data-confirm-submit", button.Value, StringComparison.Ordinal));
        // The student's role badge reads in Arabic, never the role's code name.
        Assert.Contains("<span class=\"badge badge--muted\">طالب</span>", users, StringComparison.Ordinal);
        Assert.DoesNotContain($">{AppRoles.Student}</span>", users, StringComparison.Ordinal);

        // The sessions table on the audit page labels the admin's own session the same way.
        var audit = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/auditandfinance?culture=ar"));
        Assert.Contains("<span class=\"badge badge--muted\">مدير</span>", audit, StringComparison.Ordinal);
        Assert.DoesNotContain($">{AppRoles.Admin}<", audit, StringComparison.Ordinal);
    }

    /// <summary>
    /// Checked over the whole stylesheet (every file under Styles), so a rule keeps counting wherever the CSS is split.
    /// </summary>
    [Fact]
    public void HoveredRows_ShowSecondaryTextInInk_AndNamesKeepTheirOwnDirection()
    {
        var css = string.Join("\n", Directory.EnumerateFiles(RepoPaths.WebUi("Styles"), "*.css", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllText));

        Assert.Contains(".syllabus__mod summary:hover :is(.syllabus__meta, .syllabus__n)", css, StringComparison.Ordinal);
        var whoName = Regex.Matches(css, @"\.who__name \{[^}]*\}").Select(m => m.Value).ToList();
        Assert.NotEmpty(whoName);
        Assert.All(whoName, rule => Assert.DoesNotContain("direction: ltr", rule, StringComparison.Ordinal));
        Assert.Contains(whoName, rule => rule.Contains("unicode-bidi: plaintext", StringComparison.Ordinal));
    }
}
