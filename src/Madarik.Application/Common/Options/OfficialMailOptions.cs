namespace Madarik.Application.Common.Options;

/// <summary>
/// Settings of the official email composer. Not bound from configuration: the WebUI sets it in code from the environment,
/// so no setting can loosen it on a live deployment.
/// </summary>
public sealed class OfficialMailOptions
{
    /// <summary>
    /// Reserved test domains (.test, .invalid, example.*) are accepted as recipients. True only in Development and the test
    /// host, where the seeded and e2e accounts live on such domains and mail is written to the dev mailbox instead.
    /// </summary>
    public bool AllowReservedRecipientDomains { get; set; }
}
