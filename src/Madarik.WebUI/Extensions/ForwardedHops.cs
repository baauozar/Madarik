namespace Madarik.WebUI.Extensions;

/// <summary>App:ForwardLimit: how many X-Forwarded-For entries to read (one per proxy in front of the app).</summary>
public static class ForwardedHops
{
    public const string ConfigKey = "App:ForwardLimit";
    public const int Default = 2;

    /// <summary>The configured hop count, 2 when unset; 0 or less means no limit (every hop is checked against the trusted list).</summary>
    public static int? Limit(IConfiguration configuration)
    {
        var configured = configuration.GetValue<int?>(ConfigKey) ?? Default;
        return configured > 0 ? configured : null;
    }
}
