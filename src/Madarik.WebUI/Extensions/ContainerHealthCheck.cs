namespace Madarik.WebUI.Extensions;

/// <summary>
/// Docker HEALTHCHECK without curl in the runtime image: <c>dotnet Madarik.WebUI.dll --healthcheck</c>
/// asks the running app for /health/live and exits 0 or 1. It sends HEALTHCHECK_HOST as the Host header because
/// host filtering (AllowedHosts) answers "Host: localhost" with 400 in Production.
/// </summary>
public static class ContainerHealthCheck
{
    public const string Flag = "--healthcheck";

    /// <summary>
    /// The Host header the check sends: HEALTHCHECK_HOST when set, else the host of App:PublicBaseUrl (appsettings or App__PublicBaseUrl; which a live
    /// deployment must set, and whose host AllowedHosts must allow), else null (the request keeps "localhost").
    /// </summary>
    public static string? HostHeader(string? healthCheckHost, string? publicBaseUrl)
    {
        if (!string.IsNullOrWhiteSpace(healthCheckHost))
            return healthCheckHost.Trim();
        return Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var uri) ? uri.IdnHost : null;
    }

    /// <summary>The same sources the app reads for App:PublicBaseUrl without user-secrets: appsettings.json, the environment's file, environment variables.</summary>
    public static IConfiguration BuildConfiguration(string basePath)
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environments.Production;
        return new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
    }

    public static string? HostHeader(IConfiguration configuration)
        => HostHeader(configuration["HEALTHCHECK_HOST"], configuration["App:PublicBaseUrl"]);

    public static async Task<int> RunAsync()
    {
        var configuration = BuildConfiguration(AppContext.BaseDirectory);
        var port = configuration["HEALTHCHECK_PORT"] ?? "8080";
        var host = HostHeader(configuration);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://localhost:{port}/health/live");
            if (!string.IsNullOrWhiteSpace(host))
                request.Headers.Host = host;
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
